using System.Buffers.Binary;

namespace Darkraise.Imaging.Metadata.Jxl;

// The ICC predictor of ISO/IEC 18181-1 Annex E.4: the entropy-decoded bytes hold two varints (output size, command
// size), a command stream and a data stream, which rebuild the profile from a predicted header, a compact tag table
// and typed commands. Ported from libjxl 0.11.2 (lib/jxl/icc_codec.cc UnpredictICC, icc_codec_common.cc); every
// failure there is a MalformedFileException here.
internal static class JxlIccPredictor
{
    public const int Contexts = 41;
    public const int HeaderSize = 128;

    private const int CommandTagUnknown = 1;
    private const int CommandTagTrc = 2;
    private const int CommandTagXyz = 3;
    private const int CommandTagStringFirst = 4;
    private const int CommandInsert = 1;
    private const int CommandShuffle2 = 2;
    private const int CommandShuffle4 = 3;
    private const int CommandPredict = 4;
    private const int CommandXyz = 10;
    private const int CommandTypeStartFirst = 16;
    private const int FlagBitOffset = 64;
    private const int FlagBitSize = 128;

    private static readonly uint[] TagStrings =
    [
        Tag("cprt"),
        Tag("wtpt"),
        Tag("bkpt"),
        Tag("rXYZ"),
        Tag("gXYZ"),
        Tag("bXYZ"),
        Tag("kXYZ"),
        Tag("rTRC"),
        Tag("gTRC"),
        Tag("bTRC"),
        Tag("kTRC"),
        Tag("chad"),
        Tag("desc"),
        Tag("chrm"),
        Tag("dmnd"),
        Tag("dmdd"),
        Tag("lumi"),
    ];

    private static readonly uint[] TypeStrings =
    [
        Tag("XYZ "),
        Tag("desc"),
        Tag("text"),
        Tag("mluc"),
        Tag("para"),
        Tag("curv"),
        Tag("sf32"),
        Tag("gbd "),
    ];

    private static readonly uint RxyzTag = Tag("rXYZ");
    private static readonly uint GxyzTag = Tag("gXYZ");
    private static readonly uint BxyzTag = Tag("bXYZ");
    private static readonly uint KxyzTag = Tag("kXYZ");
    private static readonly uint WtptTag = Tag("wtpt");
    private static readonly uint BkptTag = Tag("bkpt");
    private static readonly uint LumiTag = Tag("lumi");
    private static readonly uint RtrcTag = Tag("rTRC");
    private static readonly uint GtrcTag = Tag("gTRC");
    private static readonly uint BtrcTag = Tag("bTRC");

    private static readonly byte[] InitialHeaderPrediction =
    [
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        4,
        0,
        0,
        0,
        (byte)'m',
        (byte)'n',
        (byte)'t',
        (byte)'r',
        (byte)'R',
        (byte)'G',
        (byte)'B',
        (byte)' ',
        (byte)'X',
        (byte)'Y',
        (byte)'Z',
        (byte)' ',
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        (byte)'a',
        (byte)'c',
        (byte)'s',
        (byte)'p',
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        246,
        214,
        0,
        1,
        0,
        0,
        0,
        0,
        211,
        45,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
    ];

    // The entropy context of the i-th encoded byte from the two bytes before it.
    public static int Context(long i, byte b1, byte b2) => i <= 128 ? 0 : 1 + ByteKind1(b1) + ByteKind2(b2) * 8;

    // The header prediction for a profile of the given size, before ICCPredictHeader refines it.
    public static byte[] InitialHeader(uint size)
    {
        byte[] header = (byte[])InitialHeaderPrediction.Clone();
        BinaryPrimitives.WriteUInt32BigEndian(header, size);
        return header;
    }

    // Refines the header prediction once the profile's first pos bytes are known (ICCPredictHeader).
    public static void PredictHeader(ReadOnlySpan<byte> icc, byte[] header, int pos)
    {
        if (pos == 8 && icc.Length >= 8)
        {
            icc.Slice(4, 4).CopyTo(header.AsSpan(80));
        }

        if (pos == 41 && icc.Length >= 41)
        {
            if (icc[40] == 'A')
            {
                header[41] = (byte)'P';
                header[42] = (byte)'P';
                header[43] = (byte)'L';
            }

            if (icc[40] == 'M')
            {
                header[41] = (byte)'S';
                header[42] = (byte)'F';
                header[43] = (byte)'T';
            }
        }

        if (pos == 42 && icc.Length >= 42)
        {
            if (icc[40] == 'S' && icc[41] == 'G')
            {
                header[42] = (byte)'I';
                header[43] = (byte)' ';
            }

            if (icc[40] == 'S' && icc[41] == 'U')
            {
                header[42] = (byte)'N';
                header[43] = (byte)'W';
            }
        }
    }

    // LinearPredictICCValue: the prediction of byte i of a Predict command whose output starts at start.
    public static byte PredictValue(ReadOnlySpan<byte> data, int start, int i, int stride, int width, int order)
    {
        int pos = start + i;
        if (width == 1)
        {
            return (byte)Predict(data[pos - stride], data[pos - (stride * 2)], data[pos - (stride * 3)], order);
        }

        if (width == 2)
        {
            int p = start + (i & ~1);
            uint p1 = (uint)((data[p - stride] << 8) + data[p - stride + 1]);
            uint p2 = (uint)((data[p - (stride * 2)] << 8) + data[p - (stride * 2) + 1]);
            uint p3 = (uint)((data[p - (stride * 3)] << 8) + data[p - (stride * 3) + 1]);
            uint pred = Predict(p1, p2, p3, order) & 0xFFFF;
            return (byte)((i & 1) != 0 ? pred : pred >> 8);
        }

        int q = start + (i & ~3);
        uint predicted = Predict(
            Uint32At(data, pos, q - stride),
            Uint32At(data, pos, q - (stride * 2)),
            Uint32At(data, pos, q - (stride * 3)),
            order
        );
        return (byte)(predicted >> ((3 - (i & 3)) * 8));
    }

    // The transpose a Shuffle2, Shuffle4 or multi-byte Predict command undoes.
    public static void Shuffle(Span<byte> data, int width)
    {
        int size = data.Length;
        int height = (size + width - 1) / width;
        byte[] result = new byte[size];
        int s = 0;
        int j = 0;
        for (int i = 0; i < size; i++)
        {
            result[i] = data[j];
            j += height;
            if (j >= size)
            {
                j = ++s;
            }
        }

        result.CopyTo(data);
    }

    // UnpredictICC: rebuilds the profile from the decoded stream; outputs over maxBytes are refused.
    public static byte[] Unpredict(ReadOnlySpan<byte> enc, long maxBytes)
    {
        int size = enc.Length;
        long pos = 0;
        if (pos >= size)
        {
            throw Malformed("is empty");
        }

        ulong osize = Check32(DecodeVarInt(enc, ref pos));
        if (pos >= size)
        {
            throw Malformed("ends inside its size fields");
        }

        ulong csize = Check32(DecodeVarInt(enc, ref pos));
        if ((long)osize > maxBytes)
        {
            throw new ImageLimitExceededException(
                $"The JPEG XL ICC profile declares {osize} bytes, more than the {maxBytes}-byte block limit."
            );
        }

        long cpos = pos;
        CheckBounds(pos, csize, size);
        long commandsEnd = cpos + (long)csize;
        pos = commandsEnd;

        var result = new Output((int)osize);
        byte[] header = InitialHeader((uint)osize);
        for (int i = 0; i <= HeaderSize; i++)
        {
            if ((ulong)result.Count == osize)
            {
                if (cpos != commandsEnd)
                {
                    throw Malformed("leaves commands unused");
                }

                if (pos != size)
                {
                    throw Malformed("leaves data unused");
                }

                return result.ToArray();
            }

            if (i == HeaderSize)
            {
                break;
            }

            PredictHeader(result.Span, header, i);
            if (pos >= size)
            {
                throw Malformed("ends inside the profile header");
            }

            result.Add((byte)(enc[(int)pos++] + header[i]));
        }

        if (cpos >= commandsEnd)
        {
            throw Malformed("has no tag count");
        }

        ulong numTags = DecodeVarInt(enc, ref cpos);
        if (numTags != 0)
        {
            numTags = Check32(numTags - 1);
            result.AddUint32((uint)numTags);
            ulong previousStart = HeaderSize + (numTags * 12);
            ulong previousSize = 0;
            while (true)
            {
                if ((ulong)result.Count > osize)
                {
                    throw Malformed("grows past its declared size");
                }

                if (cpos > commandsEnd)
                {
                    throw Malformed("reads past its commands");
                }

                if (cpos == commandsEnd)
                {
                    break;
                }

                int command = enc[(int)cpos++];
                int tagCode = command & 63;
                uint tag;
                if (tagCode == 0)
                {
                    break;
                }
                else if (tagCode == CommandTagUnknown)
                {
                    CheckBounds(pos, 4, size);
                    tag = BinaryPrimitives.ReadUInt32BigEndian(enc.Slice((int)pos, 4));
                    pos += 4;
                }
                else if (tagCode == CommandTagTrc)
                {
                    tag = RtrcTag;
                }
                else if (tagCode == CommandTagXyz)
                {
                    tag = RxyzTag;
                }
                else
                {
                    if (tagCode - CommandTagStringFirst >= TagStrings.Length)
                    {
                        throw Malformed($"has an unknown tag code {tagCode}");
                    }

                    tag = TagStrings[tagCode - CommandTagStringFirst];
                }

                result.AddUint32(tag);
                ulong tagSize = previousSize;
                if (
                    tag == RxyzTag
                    || tag == GxyzTag
                    || tag == BxyzTag
                    || tag == KxyzTag
                    || tag == WtptTag
                    || tag == BkptTag
                    || tag == LumiTag
                )
                {
                    tagSize = 20;
                }

                ulong tagStart;
                if ((command & FlagBitOffset) != 0)
                {
                    if (cpos >= commandsEnd)
                    {
                        throw Malformed("ends inside a tag offset");
                    }

                    tagStart = DecodeVarInt(enc, ref cpos);
                }
                else
                {
                    tagStart = Check32(previousStart) + previousSize;
                }

                result.AddUint32((uint)Check32(tagStart));
                if ((command & FlagBitSize) != 0)
                {
                    if (cpos >= commandsEnd)
                    {
                        throw Malformed("ends inside a tag size");
                    }

                    tagSize = DecodeVarInt(enc, ref cpos);
                }

                result.AddUint32((uint)Check32(tagSize));
                previousStart = tagStart;
                previousSize = tagSize;
                if (tagCode == CommandTagTrc)
                {
                    result.AddUint32(GtrcTag);
                    result.AddUint32((uint)tagStart);
                    result.AddUint32((uint)tagSize);
                    result.AddUint32(BtrcTag);
                    result.AddUint32((uint)tagStart);
                    result.AddUint32((uint)tagSize);
                }

                if (tagCode == CommandTagXyz)
                {
                    Check32(tagStart + (tagSize * 2));
                    result.AddUint32(GxyzTag);
                    result.AddUint32((uint)(tagStart + tagSize));
                    result.AddUint32((uint)tagSize);
                    result.AddUint32(BxyzTag);
                    result.AddUint32((uint)(tagStart + (tagSize * 2)));
                    result.AddUint32((uint)tagSize);
                }
            }
        }

        while (true)
        {
            if ((ulong)result.Count > osize)
            {
                throw Malformed("grows past its declared size");
            }

            if (cpos > commandsEnd)
            {
                throw Malformed("reads past its commands");
            }

            if (cpos == commandsEnd)
            {
                break;
            }

            int command = enc[(int)cpos++];
            if (command == CommandInsert)
            {
                if (cpos >= commandsEnd)
                {
                    throw Malformed("ends inside an insert");
                }

                ulong num = DecodeVarInt(enc, ref cpos);
                CheckBounds(pos, num, size);
                result.Add(enc.Slice((int)pos, (int)num));
                pos += (long)num;
            }
            else if (command == CommandShuffle2 || command == CommandShuffle4)
            {
                if (cpos >= commandsEnd)
                {
                    throw Malformed("ends inside a shuffle");
                }

                ulong num = DecodeVarInt(enc, ref cpos);
                CheckBounds(pos, num, size);
                byte[] shuffled = enc.Slice((int)pos, (int)num).ToArray();
                Shuffle(shuffled, command == CommandShuffle2 ? 2 : 4);
                result.Add(shuffled);
                pos += (long)num;
            }
            else if (command == CommandPredict)
            {
                CheckBounds(cpos, 2, commandsEnd);
                int flags = enc[(int)cpos++];
                int width = (flags & 3) + 1;
                if (width == 3)
                {
                    throw Malformed("has a prediction of width 3");
                }

                int order = (flags & 12) >> 2;
                if (order == 3)
                {
                    throw Malformed("has a prediction of order 3");
                }

                ulong stride = (ulong)width;
                if ((flags & 16) != 0)
                {
                    if (cpos >= commandsEnd)
                    {
                        throw Malformed("ends inside a prediction stride");
                    }

                    stride = DecodeVarInt(enc, ref cpos);
                    if (stride < (ulong)width)
                    {
                        throw Malformed("has a prediction stride below its width");
                    }
                }

                if (result.Count == 0 || (ulong)((result.Count - 1) >> 2) < stride)
                {
                    throw Malformed("has a prediction stride reaching before the profile");
                }

                if (cpos >= commandsEnd)
                {
                    throw Malformed("ends inside a prediction");
                }

                ulong num = DecodeVarInt(enc, ref cpos);
                CheckBounds(pos, num, size);
                byte[] shuffled = enc.Slice((int)pos, (int)num).ToArray();
                if (width > 1)
                {
                    Shuffle(shuffled, width);
                }

                int start = result.Count;
                for (int i = 0; i < shuffled.Length; i++)
                {
                    byte predicted = PredictValue(result.Span, start, i, (int)stride, width, order);
                    result.Add((byte)(predicted + shuffled[i]));
                }

                pos += (long)num;
            }
            else if (command == CommandXyz)
            {
                result.AddUint32(TypeStrings[0]);
                result.AddUint32(0);
                CheckBounds(pos, 12, size);
                result.Add(enc.Slice((int)pos, 12));
                pos += 12;
            }
            else if (command >= CommandTypeStartFirst && command < CommandTypeStartFirst + TypeStrings.Length)
            {
                result.AddUint32(TypeStrings[command - CommandTypeStartFirst]);
                result.AddUint32(0);
            }
            else
            {
                throw Malformed($"has an unknown command {command}");
            }
        }

        if (pos != size)
        {
            throw Malformed("leaves data unused");
        }

        if ((ulong)result.Count != osize)
        {
            throw Malformed($"rebuilds {result.Count} bytes, not the declared {osize}");
        }

        return result.ToArray();
    }

    // Up to ten 7-bit groups, least significant first; the position moves past the last byte read, as in libjxl.
    public static ulong DecodeVarInt(ReadOnlySpan<byte> input, ref long pos)
    {
        int i;
        ulong value = 0;
        for (i = 0; pos + i < input.Length && i < 10; i++)
        {
            byte b = input[(int)(pos + i)];
            value |= (ulong)(b & 127) << (7 * i);
            if ((b & 128) == 0)
            {
                break;
            }
        }

        pos += i + 1;
        return value;
    }

    private static uint Tag(string keyword) =>
        ((uint)keyword[0] << 24) | ((uint)keyword[1] << 16) | ((uint)keyword[2] << 8) | keyword[3];

    private static int ByteKind1(byte b)
    {
        if (b is >= (byte)'a' and <= (byte)'z' || b is >= (byte)'A' and <= (byte)'Z')
        {
            return 0;
        }

        if (b is >= (byte)'0' and <= (byte)'9' || b == '.' || b == ',')
        {
            return 1;
        }

        return b switch
        {
            0 => 2,
            1 => 3,
            < 16 => 4,
            255 => 6,
            > 240 => 5,
            _ => 7,
        };
    }

    private static int ByteKind2(byte b)
    {
        if (b is >= (byte)'a' and <= (byte)'z' || b is >= (byte)'A' and <= (byte)'Z')
        {
            return 0;
        }

        if (b is >= (byte)'0' and <= (byte)'9' || b == '.' || b == ',')
        {
            return 1;
        }

        return b switch
        {
            < 16 => 2,
            > 240 => 3,
            _ => 4,
        };
    }

    private static uint Predict(uint p1, uint p2, uint p3, int order) =>
        order switch
        {
            0 => p1,
            1 => unchecked((2 * p1) - p2),
            2 => unchecked((3 * p1) - (3 * p2) + p3),
            _ => 0,
        };

    // DecodeUint32: zero where the four bytes would reach past size.
    private static uint Uint32At(ReadOnlySpan<byte> data, int size, int pos) =>
        pos + 4 > size ? 0 : BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos, 4));

    private static ulong Check32(ulong value) =>
        value > uint.MaxValue ? throw Malformed($"holds {value} where a 32-bit value is expected") : value;

    private static void CheckBounds(long a, ulong b, long size)
    {
        if (b > (ulong)size || (ulong)a + b > (ulong)size)
        {
            throw Malformed("reads past its end");
        }
    }

    private static MalformedFileException Malformed(string what) => new($"The JPEG XL ICC stream {what}.");

    // The rebuilt profile, grown as bytes arrive rather than at the declared size.
    private sealed class Output(int declared)
    {
        private byte[] _bytes = new byte[Math.Min(declared, 4096)];

        public int Count { get; private set; }

        public ReadOnlySpan<byte> Span => _bytes.AsSpan(0, Count);

        public void Add(byte value)
        {
            Reserve(1);
            _bytes[Count++] = value;
        }

        public void Add(ReadOnlySpan<byte> values)
        {
            Reserve(values.Length);
            values.CopyTo(_bytes.AsSpan(Count));
            Count += values.Length;
        }

        public void AddUint32(uint value)
        {
            Reserve(4);
            BinaryPrimitives.WriteUInt32BigEndian(_bytes.AsSpan(Count), value);
            Count += 4;
        }

        public byte[] ToArray() => _bytes.AsSpan(0, Count).ToArray();

        private void Reserve(int more)
        {
            if (Count + more > _bytes.Length)
            {
                Array.Resize(ref _bytes, Math.Max(Count + more, Math.Max(_bytes.Length * 2, 16)));
            }
        }
    }
}
