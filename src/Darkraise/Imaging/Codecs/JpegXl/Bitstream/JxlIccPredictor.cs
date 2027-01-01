// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/icc_codec.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// The ICC predictor of ISO/IEC 18181-1 Annex E.4: the entropy-decoded bytes hold two varints (output size, command
// size), a command stream and a data stream, which rebuild the profile from a predicted header, a compact tag table
// and typed commands. Ported from libjxl 0.11.2 (lib/jxl/icc_codec.cc UnpredictICC, enc_icc_codec.cc PredictICC,
// icc_codec_common.cc); every decoding failure there is a MalformedFileException here.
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
    internal const long SizeLimit = uint.MaxValue >> 2;

    // libjxl 0.11.2 checks the two varints and the command stream within the first min(1024, encoded size) decoded
    // bytes (ICCReader::Init, CheckPreamble), so a longer command stream is refused there although the standard
    // allows it.
    private const int MaxPreambleBytes = 1024;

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
    private static readonly uint CurvType = Tag("curv");
    private static readonly uint MlucType = Tag("mluc");
    private static readonly uint GbdType = Tag("gbd ");
    private static readonly uint XyzType = Tag("XYZ ");
    private static readonly uint VcgtType = Tag("vcgt");
    private static readonly uint MabType = Tag("mAB ");
    private static readonly uint MbaType = Tag("mBA ");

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
            throw new LimitExceededException(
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

    // PredictICC: the bytes UnpredictICC turns back into the profile. A profile whose command stream libjxl would
    // refuse (MaxPreambleBytes) is written as its predicted header and one insert of the rest.
    public static byte[] Predict(ReadOnlySpan<byte> icc)
    {
        if (icc.Length > SizeLimit)
        {
            throw new ArgumentException($"An ICC profile of {icc.Length} bytes is too large to encode.", nameof(icc));
        }

        var predicted = Predict(icc, predictTags: true);
        return predicted ?? Predict(icc, predictTags: false)!;
    }

    // Unshuffle: the transpose Shuffle undoes.
    public static void Unshuffle(Span<byte> data, int width)
    {
        int size = data.Length;
        int height = (size + width - 1) / width;
        byte[] result = new byte[size];
        int s = 0;
        int j = 0;
        for (int i = 0; i < size; i++)
        {
            result[j] = data[i];
            j += height;
            if (j >= size)
            {
                j = ++s;
            }
        }

        result.CopyTo(data);
    }

    // Null when predictTags holds and the command stream passes MaxPreambleBytes.
    private static byte[]? Predict(ReadOnlySpan<byte> icc, bool predictTags)
    {
        int size = icc.Length;
        var commands = new Output(64);
        var data = new Output(size);
        byte[] header = InitialHeader((uint)size);
        for (int i = 0; i < HeaderSize && i < size; i++)
        {
            PredictHeader(icc, header, i);
            data.Add((byte)(icc[i] - header[i]));
        }

        if (size > HeaderSize)
        {
            if (predictTags)
            {
                PredictBody(icc, commands, data);
            }
            else
            {
                commands.Add(0);
                commands.Add(CommandInsert);
                EncodeVarInt((ulong)(size - HeaderSize), commands);
                data.Add(icc[HeaderSize..]);
            }
        }

        var result = new Output(data.Count + commands.Count + 10);
        EncodeVarInt((ulong)size, result);
        EncodeVarInt((ulong)commands.Count, result);
        if (result.Count + commands.Count > MaxPreambleBytes && predictTags)
        {
            return null;
        }

        result.Add(commands.Span);
        result.Add(data.Span);
        return result.ToArray();
    }

    // The tag table and the main content of PredictICC, for a profile longer than its header.
    private static void PredictBody(ReadOnlySpan<byte> icc, Output commands, Output data)
    {
        int size = icc.Length;
        var tagStarts = new List<long>();
        var tagSizes = new List<long>();
        var tagMap = new Dictionary<long, int>();

        long pos = HeaderSize;
        if (pos + 4 <= size)
        {
            ulong numTags = Uint32At(icc, size, (int)pos);
            pos += 4;
            EncodeVarInt(numTags + 1, commands);
            ulong previousStart = HeaderSize + (numTags * 12);
            ulong previousSize = 0;
            for (ulong i = 0; i < numTags; i++)
            {
                if (pos + 12 > size)
                {
                    break;
                }

                uint tag = Uint32At(icc, size, (int)pos);
                uint tagStart = Uint32At(icc, size, (int)pos + 4);
                uint tagSize = Uint32At(icc, size, (int)pos + 8);
                pos += 12;
                tagStarts.Add(tagStart);
                tagSizes.Add(tagSize);
                tagMap[tagStart] = tagStarts.Count - 1;

                int index = Array.IndexOf(TagStrings, tag);
                int tagCode = index >= 0 ? index + CommandTagStringFirst : CommandTagUnknown;
                if (tag == RtrcTag && pos + 24 < size && SameTrcEntries(icc, size, (int)pos))
                {
                    tagCode = CommandTagTrc;
                    pos += 24;
                    i += 2;
                }

                if (tag == RxyzTag && pos + 24 < size && ConsecutiveXyzEntries(icc, size, (int)pos, tagStart, tagSize))
                {
                    tagCode = CommandTagXyz;
                    pos += 24;
                    i += 2;
                }

                int command = tagCode;
                if (previousStart + previousSize != tagStart)
                {
                    command |= FlagBitOffset;
                }

                ulong predictedSize = IsXyzSized(tag) ? 20 : previousSize;
                if (predictedSize != tagSize)
                {
                    command |= FlagBitSize;
                }

                commands.Add((byte)command);
                if (tagCode == CommandTagUnknown)
                {
                    data.AddUint32(tag);
                }

                if ((command & FlagBitOffset) != 0)
                {
                    EncodeVarInt(tagStart, commands);
                }

                if ((command & FlagBitSize) != 0)
                {
                    EncodeVarInt(tagSize, commands);
                }

                previousStart = tagStart;
                previousSize = tagSize;
            }
        }

        commands.Add(0);

        uint type = 0;
        long typeStart = 0;
        long typeSize = 0;
        long clutStart = 0;
        long last0 = pos;
        var commandsAdd = new Output(16);
        var dataAdd = new Output(16);
        while (pos <= size)
        {
            long last1 = pos;
            commandsAdd.Clear();
            dataAdd.Clear();
            if (pos > typeStart + typeSize && typeSize < SizeLimit)
            {
                type = 0;
            }

            bool sane = typeSize > 8 && typeSize < SizeLimit;
            if (tagMap.TryGetValue(pos, out int tagIndex) && pos + 4 <= size)
            {
                type = Uint32At(icc, size, (int)pos);
                typeStart = tagStarts[tagIndex];
                typeSize = tagSizes[tagIndex];
                sane = typeSize > 8 && typeSize < SizeLimit;
                if (type == MlucType && sane && pos + typeSize <= size && Uint32At(icc, size, (int)pos + 4) == 0)
                {
                    int num = (int)typeSize - 8;
                    commandsAdd.Add(CommandTypeStartFirst + 3);
                    pos += 8;
                    commandsAdd.Add(CommandShuffle2);
                    EncodeVarInt((ulong)num, commandsAdd);
                    int start = dataAdd.Count;
                    dataAdd.Add(icc.Slice((int)pos, num));
                    pos += num;
                    Unshuffle(dataAdd.From(start), 2);
                }

                if (type == CurvType && sane && pos + typeSize <= size && Uint32At(icc, size, (int)pos + 4) == 0)
                {
                    long num = typeSize - 8;
                    if (num > 16 && num < 1 << 28 && pos + num <= size && pos > 0)
                    {
                        commandsAdd.Add(CommandTypeStartFirst + 5);
                        pos += 8;
                        commandsAdd.Add(CommandPredict);
                        commandsAdd.Add((1 << 2) | (2 - 1));
                        EncodeVarInt((ulong)num, commandsAdd);
                        PredictAndShuffle(icc, ref pos, (int)num, 2, 2, 1, dataAdd);
                    }
                }
            }

            if (type == MabType || type == MbaType)
            {
                uint subType = Uint32At(icc, size, (int)pos);
                if (pos + 12 < size && (subType == CurvType || subType == VcgtType) && Uint32At(icc, size, (int)pos + 4) == 0)
                {
                    uint num = unchecked(Uint32At(icc, size, (int)pos + 8) * 2);
                    if (num > 16 && num < 1 << 28 && pos + 12 + num <= size)
                    {
                        pos += 12;
                        last1 = pos;
                        commandsAdd.Add(CommandPredict);
                        commandsAdd.Add((1 << 2) | (2 - 1));
                        EncodeVarInt(num, commandsAdd);
                        PredictAndShuffle(icc, ref pos, (int)num, 2, 2, 1, dataAdd);
                    }
                }

                if (pos == typeStart + 24 && pos + 4 < size)
                {
                    // Remembered across iterations, so the check below can fire at a later position.
                    clutStart = typeStart + Uint32At(icc, size, (int)pos);
                }

                if (pos == clutStart && clutStart + 16 < size)
                {
                    int inputs = icc[(int)typeStart + 8];
                    int outputs = icc[(int)typeStart + 9];
                    int width = icc[(int)clutStart + 16];
                    ulong stride = (ulong)(width * outputs);
                    ulong num = stride;
                    for (int i = 0; i < inputs && clutStart + i < size; i++)
                    {
                        num = unchecked(num * icc[(int)clutStart + i]);
                    }

                    if (
                        (width == 1 || width == 2)
                        && num > 64
                        && num < 1 << 28
                        && (ulong)pos + num <= (ulong)size
                        && (ulong)pos > stride * 4
                    )
                    {
                        int flags = (1 << 2) | (width - 1) | (stride == (ulong)width ? 0 : 16);
                        commandsAdd.Add(CommandPredict);
                        commandsAdd.Add((byte)flags);
                        if ((flags & 16) != 0)
                        {
                            EncodeVarInt(stride, commandsAdd);
                        }

                        EncodeVarInt(num, commandsAdd);
                        PredictAndShuffle(icc, ref pos, (int)num, (int)stride, width, 1, dataAdd);
                    }
                }
            }

            if (
                commandsAdd.Count == 0
                && dataAdd.Count == 0
                && type == GbdType
                && sane
                && pos == typeStart + 8
                && pos + typeSize - 8 <= size
                && pos > 16
            )
            {
                int num = (int)typeSize - 8;
                commandsAdd.Add(CommandPredict);
                commandsAdd.Add(4 - 1);
                EncodeVarInt((ulong)num, commandsAdd);
                PredictAndShuffle(icc, ref pos, num, 4, 4, 0, dataAdd);
            }

            if (commandsAdd.Count == 0 && dataAdd.Count == 0 && pos + 20 <= size)
            {
                if (Uint32At(icc, size, (int)pos) == XyzType && Uint32At(icc, size, (int)pos + 4) == 0)
                {
                    commandsAdd.Add(CommandXyz);
                    pos += 8;
                    dataAdd.Add(icc.Slice((int)pos, 12));
                    pos += 12;
                }
            }

            if (commandsAdd.Count == 0 && dataAdd.Count == 0 && pos + 8 <= size && Uint32At(icc, size, (int)pos + 4) == 0)
            {
                int typeIndex = Array.IndexOf(TypeStrings, Uint32At(icc, size, (int)pos));
                if (typeIndex >= 0)
                {
                    commandsAdd.Add((byte)(CommandTypeStartFirst + typeIndex));
                    pos += 8;
                }
            }

            bool added = commandsAdd.Count != 0 || dataAdd.Count != 0;
            if (added || pos == size)
            {
                if (last0 < last1)
                {
                    commands.Add(CommandInsert);
                    EncodeVarInt((ulong)(last1 - last0), commands);
                    data.Add(icc[(int)last0..(int)last1]);
                }

                commands.Add(commandsAdd.Span);
                data.Add(dataAdd.Span);
                last0 = pos;
            }

            if (!added)
            {
                pos++;
            }
        }
    }

    private static bool SameTrcEntries(ReadOnlySpan<byte> icc, int size, int pos)
    {
        if (Uint32At(icc, size, pos) != GtrcTag || Uint32At(icc, size, pos + 12) != BtrcTag)
        {
            return false;
        }

        for (int k = 0; k < 8; k++)
        {
            if (icc[pos - 8 + k] != icc[pos + 4 + k] || icc[pos - 8 + k] != icc[pos + 16 + k])
            {
                return false;
            }
        }

        return true;
    }

    private static bool ConsecutiveXyzEntries(ReadOnlySpan<byte> icc, int size, int pos, uint offsetR, uint sizeR) =>
        Uint32At(icc, size, pos) == GxyzTag
        && Uint32At(icc, size, pos + 12) == BxyzTag
        && sizeR == 20
        && Uint32At(icc, size, pos + 8) == 20
        && Uint32At(icc, size, pos + 20) == 20
        && Uint32At(icc, size, pos + 4) == unchecked(offsetR + 20)
        && Uint32At(icc, size, pos + 16) == unchecked(offsetR + 40);

    private static bool IsXyzSized(uint tag) =>
        tag == RxyzTag
        || tag == GxyzTag
        || tag == BxyzTag
        || tag == KxyzTag
        || tag == WtptTag
        || tag == BkptTag
        || tag == LumiTag;

    // PredictAndShuffle: the residuals of num bytes from pos, transposed for a multi-byte width.
    private static void PredictAndShuffle(
        ReadOnlySpan<byte> icc,
        ref long pos,
        int num,
        int stride,
        int width,
        int order,
        Output data
    )
    {
        int start = data.Count;
        for (int i = 0; i < num; i++)
        {
            byte predicted = PredictValue(icc, (int)pos, i, stride, width, order);
            data.Add((byte)(icc[(int)pos + i] - predicted));
        }

        pos += num;
        if (width > 1)
        {
            Unshuffle(data.From(start), width);
        }
    }

    private static void EncodeVarInt(ulong value, Output output)
    {
        while (value > 127)
        {
            output.Add((byte)((value & 127) | 128));
            value >>= 7;
        }

        output.Add((byte)value);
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

        public Span<byte> From(int start) => _bytes.AsSpan(start, Count - start);

        public void Clear() => Count = 0;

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
