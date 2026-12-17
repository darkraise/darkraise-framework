// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/headers.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// What the codestream header says about metadata. ImageMetadataBitRange is the ImageMetadata bundle's bits from the
// codestream's first bit; FirstFrameOffset is the byte the first frame (or the preview frame) starts at.
internal sealed record JxlHeaderInfo(
    int Orientation,
    bool WantIcc,
    byte[]? Icc,
    long FirstFrameOffset,
    JxlBitRange ImageMetadataBitRange
);

internal readonly record struct JxlBitRange(long Start, long End);

// Where the header's parts lie, in bits from the codestream's first bit, for a writer that keeps every other bit.
// ColorEncoding is empty (at the bundle's end) when ImageMetadata is all_default; IccStreamStart follows
// CustomTransformData, where the ICC stream starts when WantIcc holds.
internal sealed record JxlHeaderLayout(
    int Orientation,
    bool WantIcc,
    bool MetadataAllDefault,
    JxlBitRange ImageMetadata,
    JxlBitRange ColorEncoding,
    long IccStreamStart
);

// Reads a JPEG XL codestream's headers (ISO/IEC 18181-1 §A and §E): the signature, SizeHeader, ImageMetadata,
// CustomTransformData and the ICC stream, and never a frame. Field order and validity follow libjxl 0.11.2
// (lib/jxl/headers.cc, image_metadata.cc, color_encoding_internal.cc, fields.cc, icc_codec.cc, decode.cc).
internal static class JxlHeader
{
    private const int ColorSpaceGray = 1;
    private const int ColorSpaceXyb = 2;
    private const int ColorSpaceUnknown = 3;
    private const int WhitePointCustom = 2;
    private const int PrimariesCustom = 2;
    private const int TransferUnknown = 2;
    private const uint GammaMul = 10_000_000;
    private const uint MaxGamma = 8192;
    private const int ExtraChannelAlpha = 0;
    private const int ExtraChannelSpotColor = 2;
    private const int ExtraChannelCfa = 5;
    private const int ExtraChannelUnknown = 15;
    private const int ExtraChannelOptional = 16;
    private const long PreambleSize = 22;
    private const long CorruptionCheckInterval = 0x10000;

    private static readonly JxlU32 Val0 = JxlU32.Val(0);
    private static readonly JxlU32 Val1 = JxlU32.Val(1);
    private static readonly JxlU32 Size0 = JxlU32.BitsOffset(9, 1);
    private static readonly JxlU32 Size1 = JxlU32.BitsOffset(13, 1);
    private static readonly JxlU32 Size2 = JxlU32.BitsOffset(18, 1);
    private static readonly JxlU32 Size3 = JxlU32.BitsOffset(30, 1);

    public static JxlHeaderInfo Read(ReadOnlySpan<byte> codestream, JxlReadLimits limits) =>
        Read(new ReadOnlyMemory<byte>(codestream.ToArray()), limits);

    public static JxlHeaderInfo Read(ReadOnlyMemory<byte> codestream, JxlReadLimits limits) =>
        Read(new JxlBitReader(codestream), limits);

    // The header of a codestream of `length` bytes, read through fetch no further than the header's end.
    public static JxlHeaderInfo Read(long length, JxlFetch fetch, JxlReadLimits limits) =>
        Read(new JxlBitReader(length, fetch), limits);

    // The headers up to the ICC stream, which is not read.
    public static JxlHeaderLayout ReadLayout(ReadOnlyMemory<byte> codestream)
    {
        var reader = new JxlBitReader(codestream);
        ReadSignature(reader);
        return ReadLayout(reader);
    }

    private static JxlHeaderInfo Read(JxlBitReader reader, JxlReadLimits limits)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ReadSignature(reader);
        var layout = ReadLayout(reader);
        byte[]? icc = layout.WantIcc ? ReadIccStream(reader, limits) : null;
        reader.JumpToByteBoundary();
        return new JxlHeaderInfo(layout.Orientation, layout.WantIcc, icc, reader.Position >> 3, layout.ImageMetadata);
    }

    private static void ReadSignature(JxlBitReader reader)
    {
        if (reader.Length < 16 || reader.ReadBits(16) != 0x0AFF)
        {
            throw new MalformedFileException("The JPEG XL codestream does not start with its signature FF 0A.");
        }
    }

    private static JxlHeaderLayout ReadLayout(JxlBitReader reader)
    {
        ReadSizeHeader(reader);

        long metadataStart = reader.Position;
        var metadata = ReadImageMetadata(reader);
        var range = new JxlBitRange(metadataStart, reader.Position);

        ReadCustomTransformData(reader, metadata.XybEncoded);
        return new JxlHeaderLayout(
            metadata.Orientation,
            metadata.WantIcc,
            range.End - range.Start == 1,
            range,
            metadata.ColorEncoding,
            reader.Position
        );
    }

    private static void ReadSizeHeader(JxlBitReader reader)
    {
        bool small = reader.ReadBool();
        if (small)
        {
            reader.ReadBits(5);
        }
        else
        {
            reader.ReadU32(Size0, Size1, Size2, Size3);
        }

        if (reader.ReadBits(3) == 0)
        {
            if (small)
            {
                reader.ReadBits(5);
            }
            else
            {
                reader.ReadU32(Size0, Size1, Size2, Size3);
            }
        }
    }

    private static void ReadPreviewHeader(JxlBitReader reader)
    {
        bool div8 = reader.ReadBool();
        ReadPreviewDimension(reader, div8);
        if (reader.ReadBits(3) == 0)
        {
            ReadPreviewDimension(reader, div8);
        }
    }

    private static void ReadPreviewDimension(JxlBitReader reader, bool div8)
    {
        if (div8)
        {
            reader.ReadU32(JxlU32.Val(16), JxlU32.Val(32), JxlU32.BitsOffset(5, 1), JxlU32.BitsOffset(9, 33));
        }
        else
        {
            reader.ReadU32(
                JxlU32.BitsOffset(6, 1),
                JxlU32.BitsOffset(8, 65),
                JxlU32.BitsOffset(10, 321),
                JxlU32.BitsOffset(12, 1345)
            );
        }
    }

    private static void ReadAnimationHeader(JxlBitReader reader)
    {
        reader.ReadU32(JxlU32.Val(100), JxlU32.Val(1000), JxlU32.BitsOffset(10, 1), JxlU32.BitsOffset(30, 1));
        reader.ReadU32(Val1, JxlU32.Val(1001), JxlU32.BitsOffset(8, 1), JxlU32.BitsOffset(10, 1));
        reader.ReadU32(Val0, JxlU32.BitsOffset(3, 0), JxlU32.BitsOffset(16, 0), JxlU32.BitsOffset(32, 0));
        reader.ReadBool();
    }

    private static (int Orientation, bool WantIcc, bool XybEncoded, JxlBitRange ColorEncoding) ReadImageMetadata(
        JxlBitReader reader
    )
    {
        if (reader.ReadBool())
        {
            return (1, false, true, new JxlBitRange(reader.Position, reader.Position));
        }

        int orientation = 1;
        bool extraFields = reader.ReadBool();
        if (extraFields)
        {
            orientation = (int)reader.ReadBits(3) + 1;
            if (reader.ReadBool())
            {
                ReadSizeHeader(reader);
            }

            if (reader.ReadBool())
            {
                ReadPreviewHeader(reader);
            }

            if (reader.ReadBool())
            {
                ReadAnimationHeader(reader);
            }
        }

        ReadBitDepth(reader);
        reader.ReadBool();
        uint extraChannels = reader.ReadU32(Val0, Val1, JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(12, 1));
        for (uint i = 0; i < extraChannels; i++)
        {
            ReadExtraChannelInfo(reader);
        }

        bool xybEncoded = reader.ReadBool();
        long colorStart = reader.Position;
        bool wantIcc = ReadColorEncoding(reader);
        var colorEncoding = new JxlBitRange(colorStart, reader.Position);
        if (extraFields)
        {
            ReadToneMapping(reader);
        }

        SkipExtensions(reader);
        return (orientation, wantIcc, xybEncoded, colorEncoding);
    }

    private static void ReadBitDepth(JxlBitReader reader)
    {
        if (!reader.ReadBool())
        {
            uint bits = reader.ReadU32(JxlU32.Val(8), JxlU32.Val(10), JxlU32.Val(12), JxlU32.BitsOffset(6, 1));
            if (bits > 31)
            {
                throw Malformed($"has {bits} bits per integer sample");
            }

            return;
        }

        uint sampleBits = reader.ReadU32(JxlU32.Val(32), JxlU32.Val(16), JxlU32.Val(24), JxlU32.BitsOffset(6, 1));
        uint exponentBits = reader.ReadBits(4) + 1;
        long mantissaBits = (long)sampleBits - exponentBits - 1;
        if (exponentBits is < 2 or > 8 || mantissaBits is < 2 or > 23)
        {
            throw Malformed($"has a floating-point sample of {sampleBits} bits with {exponentBits} exponent bits");
        }
    }

    private static void ReadExtraChannelInfo(JxlBitReader reader)
    {
        if (reader.ReadBool())
        {
            return;
        }

        uint type = ReadEnum(reader);
        if (type > ExtraChannelOptional || (type >= 7 && type <= ExtraChannelUnknown))
        {
            throw Malformed($"has an extra channel of unknown type {type}");
        }

        ReadBitDepth(reader);
        uint dimShift = reader.ReadU32(Val0, JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(3, 1));
        if (dimShift > 3)
        {
            throw Malformed($"has an extra channel dimension shift of {dimShift}");
        }

        uint nameLength = reader.ReadU32(Val0, JxlU32.BitsOffset(4, 0), JxlU32.BitsOffset(5, 16), JxlU32.BitsOffset(10, 48));
        reader.Skip((int)nameLength * 8);
        switch (type)
        {
            case ExtraChannelAlpha:
                reader.ReadBool();
                break;
            case ExtraChannelSpotColor:
                for (int i = 0; i < 4; i++)
                {
                    ReadF16(reader);
                }

                break;
            case ExtraChannelCfa:
                reader.ReadU32(Val1, JxlU32.BitsOffset(2, 0), JxlU32.BitsOffset(4, 3), JxlU32.BitsOffset(8, 19));
                break;
        }
    }

    // Returns want_icc.
    private static bool ReadColorEncoding(JxlBitReader reader)
    {
        if (reader.ReadBool())
        {
            return false;
        }

        bool wantIcc = reader.ReadBool();
        uint colorSpace = ReadEnum(reader);
        if (colorSpace > ColorSpaceUnknown)
        {
            throw Malformed($"has an unknown colour space {colorSpace}");
        }

        if (wantIcc)
        {
            return true;
        }

        if (colorSpace != ColorSpaceXyb)
        {
            uint whitePoint = ReadEnum(reader);
            if (whitePoint is not (1 or WhitePointCustom or 10 or 11))
            {
                throw Malformed($"has an unknown white point {whitePoint}");
            }

            if (whitePoint == WhitePointCustom)
            {
                ReadCustomXy(reader);
            }
        }

        if (colorSpace is not (ColorSpaceGray or ColorSpaceXyb))
        {
            uint primaries = ReadEnum(reader);
            if (primaries is not (1 or PrimariesCustom or 9 or 11))
            {
                throw Malformed($"has unknown primaries {primaries}");
            }

            if (primaries == PrimariesCustom)
            {
                ReadCustomXy(reader);
                ReadCustomXy(reader);
                ReadCustomXy(reader);
            }
        }

        bool unknownTransfer = false;
        if (colorSpace != ColorSpaceXyb)
        {
            if (reader.ReadBool())
            {
                uint gamma = reader.ReadBits(24);
                if (gamma > GammaMul || (ulong)gamma * MaxGamma < GammaMul)
                {
                    throw Malformed($"has an invalid gamma {gamma}");
                }
            }
            else
            {
                uint transfer = ReadEnum(reader);
                if (transfer is not (1 or TransferUnknown or 8 or 13 or 16 or 17 or 18))
                {
                    throw Malformed($"has an unknown transfer function {transfer}");
                }

                unknownTransfer = transfer == TransferUnknown;
            }
        }

        uint intent = ReadEnum(reader);
        if (intent > 3)
        {
            throw Malformed($"has an unknown rendering intent {intent}");
        }

        if (colorSpace == ColorSpaceUnknown || unknownTransfer)
        {
            throw Malformed("has no ICC profile and an unknown colour space or transfer function");
        }

        return false;
    }

    private static void ReadCustomXy(JxlBitReader reader)
    {
        for (int i = 0; i < 2; i++)
        {
            reader.ReadU32(
                JxlU32.BitsOffset(19, 0),
                JxlU32.BitsOffset(19, 524288),
                JxlU32.BitsOffset(20, 1048576),
                JxlU32.BitsOffset(21, 2097152)
            );
        }
    }

    private static void ReadToneMapping(JxlBitReader reader)
    {
        if (reader.ReadBool())
        {
            return;
        }

        float intensityTarget = ReadF16(reader);
        float minNits = ReadF16(reader);
        bool relativeToMaxDisplay = reader.ReadBool();
        float linearBelow = ReadF16(reader);
        if (
            intensityTarget <= 0
            || minNits < 0
            || minNits > intensityTarget
            || linearBelow < 0
            || (relativeToMaxDisplay && linearBelow > 1)
        )
        {
            throw Malformed("has invalid tone mapping");
        }
    }

    private static void ReadCustomTransformData(JxlBitReader reader, bool xybEncoded)
    {
        if (reader.ReadBool())
        {
            return;
        }

        if (xybEncoded && !reader.ReadBool())
        {
            // OpsinInverseMatrix: a 3x3 matrix, three biases and four quantization biases.
            SkipF16(reader, 16);
        }

        uint weights = reader.ReadBits(3);
        SkipF16(reader, (weights & 1) != 0 ? 15 : 0);
        SkipF16(reader, (weights & 2) != 0 ? 55 : 0);
        SkipF16(reader, (weights & 4) != 0 ? 210 : 0);
    }

    // Extensions this reader does not know: a mask, one bit count per set bit, then that many bits skipped.
    private static void SkipExtensions(JxlBitReader reader)
    {
        ulong extensions = reader.ReadU64();
        ulong total = 0;
        for (ulong remaining = extensions; remaining != 0; remaining &= remaining - 1)
        {
            ulong bits = reader.ReadU64();
            total += bits;
            if (total < bits)
            {
                throw Malformed("has extension sizes that overflow");
            }
        }

        while (total > 0)
        {
            int step = (int)Math.Min(total, int.MaxValue);
            reader.Skip(step);
            total -= (ulong)step;
        }
    }

    // The ICC stream (§E.4): its encoded size, 41-context entropy-coded bytes, then the predictor.
    private static byte[] ReadIccStream(JxlBitReader reader, JxlReadLimits limits)
    {
        long start = reader.Position;
        ulong encodedSize = reader.ReadU64();
        if (encodedSize > (ulong)limits.MaxMetadataBytes)
        {
            throw new ImageLimitExceededException(
                $"The JPEG XL ICC stream declares {encodedSize} bytes, more than the {limits.MaxMetadataBytes}-byte block limit."
            );
        }

        var decoder = JxlEntropyDecoder.Read(reader, JxlIccPredictor.Contexts, limits.MaxMetadataBytes);
        long size = (long)encodedSize;
        byte[] encoded = new byte[Math.Min(size, 4096)];
        for (long i = 0; i < size; i++)
        {
            if (i == encoded.Length)
            {
                Array.Resize(ref encoded, (int)Math.Min(size, (long)encoded.Length * 2));
            }

            if (i % CorruptionCheckInterval == 0 && i > 0 && i > (reader.Position - start) / 8.0 * 256)
            {
                throw Malformed($"decodes {i} ICC bytes from only {(reader.Position - start) / 8} bytes of stream");
            }

            byte b1 = i > 0 ? encoded[i - 1] : (byte)0;
            byte b2 = i > 1 ? encoded[i - 2] : (byte)0;
            encoded[i] = (byte)decoder.ReadHybridUint(JxlIccPredictor.Context(i, b1, b2));
            if (i == PreambleSize - 1 && size > PreambleSize)
            {
                CheckPreamble(encoded.AsSpan(0, (int)PreambleSize), encodedSize);
            }
        }

        decoder.CheckFinalState();
        byte[] icc = JxlIccPredictor.Unpredict(encoded, limits.MaxMetadataBytes);
        if (icc.Length == 0)
        {
            throw Malformed("has an empty ICC profile");
        }

        return icc;
    }

    // CheckPreamble: the two sizes fit, the commands fit, and the stream is not far longer than the profile.
    private static void CheckPreamble(ReadOnlySpan<byte> preamble, ulong encodedSize)
    {
        long pos = 0;
        ulong outputSize = JxlIccPredictor.DecodeVarInt(preamble, ref pos);
        if (outputSize > uint.MaxValue || pos >= preamble.Length)
        {
            throw Malformed("has an invalid ICC preamble");
        }

        ulong commandSize = JxlIccPredictor.DecodeVarInt(preamble, ref pos);
        if (commandSize > uint.MaxValue || (ulong)pos + commandSize > encodedSize || outputSize + 65536 < encodedSize)
        {
            throw Malformed("has an invalid ICC preamble");
        }
    }

    private static uint ReadEnum(JxlBitReader reader) =>
        reader.ReadU32(Val0, Val1, JxlU32.BitsOffset(4, 2), JxlU32.BitsOffset(6, 18));

    private static float ReadF16(JxlBitReader reader)
    {
        ushort bits = (ushort)reader.ReadBits(16);
        if (((bits >> 10) & 0x1F) == 31)
        {
            throw Malformed("has an infinite or NaN half-precision value");
        }

        return (float)BitConverter.UInt16BitsToHalf(bits);
    }

    private static void SkipF16(JxlBitReader reader, int count)
    {
        for (int i = 0; i < count; i++)
        {
            ReadF16(reader);
        }
    }

    private static MalformedFileException Malformed(string what) => new($"The JPEG XL header {what}.");
}
