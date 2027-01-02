// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/headers.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// What the codestream header says. ImageMetadataBitRange is the ImageMetadata bundle's bits from the codestream's first
// bit; FirstFrameOffset is the byte the first frame (or the preview frame) starts at.
internal sealed record JxlHeaderInfo(
    int Orientation,
    bool WantIcc,
    byte[]? Icc,
    long FirstFrameOffset,
    JxlBitRange ImageMetadataBitRange,
    JxlCodecMetadata Codec
);

// libjxl's CodecMetadata: the SizeHeader, ImageMetadata and CustomTransformData.
internal sealed record JxlCodecMetadata(long Width, long Height, JxlImageMetadata Image, JxlCustomTransform Transform);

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
    private const long PreambleSize = 22;
    private const long CorruptionCheckInterval = 0x10000;

    public static JxlHeaderInfo Read(ReadOnlySpan<byte> codestream, JxlReadLimits limits) =>
        Read(new ReadOnlyMemory<byte>(codestream.ToArray()), limits);

    public static JxlHeaderInfo Read(ReadOnlyMemory<byte> codestream, JxlReadLimits limits) =>
        Read(new JxlBitReader(codestream), limits);

    // The header of a codestream of `length` bytes, read through fetch no further than the header's end.
    public static JxlHeaderInfo Read(
        long length,
        JxlFetch fetch,
        JxlReadLimits limits,
        CancellationToken cancellationToken = default
    ) => Read(new JxlBitReader(length, fetch), limits, cancellationToken);

    // The headers up to the ICC stream, which is not read.
    public static JxlHeaderLayout ReadLayout(ReadOnlyMemory<byte> codestream)
    {
        var reader = new JxlBitReader(codestream);
        ReadSignature(reader);
        return ReadLayout(reader);
    }

    private static JxlHeaderInfo Read(JxlBitReader reader, JxlReadLimits limits, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ReadSignature(reader);
        var layout = ReadLayout(reader, out var codec);
        byte[]? icc = layout.WantIcc ? ReadIccStream(reader, limits, cancellationToken) : null;
        reader.JumpToByteBoundary();
        return new JxlHeaderInfo(layout.Orientation, layout.WantIcc, icc, reader.Position >> 3, layout.ImageMetadata, codec);
    }

    private static void ReadSignature(JxlBitReader reader)
    {
        if (reader.Length < 16 || reader.ReadBits(16) != 0x0AFF)
        {
            throw new MalformedFileException("The JPEG XL codestream does not start with its signature FF 0A.");
        }
    }

    private static JxlHeaderLayout ReadLayout(JxlBitReader reader) => ReadLayout(reader, out _);

    private static JxlHeaderLayout ReadLayout(JxlBitReader reader, out JxlCodecMetadata codec)
    {
        var fields = JxlFields.Reading(reader);
        var (width, height) = JxlImageMetadata.ReadSize(fields);
        long metadataStart = reader.Position;
        var metadata = JxlImageMetadata.Read(fields, out var colorEncoding);
        var range = new JxlBitRange(metadataStart, reader.Position);
        var transform = JxlCustomTransform.Read(fields, metadata.XybEncoded);
        codec = new JxlCodecMetadata(width, height, metadata, transform);
        return new JxlHeaderLayout(
            metadata.Orientation,
            metadata.ColorEncoding.WantIcc,
            metadata.AllDefault,
            range,
            colorEncoding,
            reader.Position
        );
    }

    // The ICC stream (§E.4): its encoded size, 41-context entropy-coded bytes, then the predictor.
    private static byte[] ReadIccStream(JxlBitReader reader, JxlReadLimits limits, CancellationToken cancellationToken)
    {
        long start = reader.Position;
        ulong encodedSize = reader.ReadU64();
        if (encodedSize > (ulong)limits.MaxMetadataBytes)
        {
            throw new LimitExceededException(
                $"The JPEG XL ICC stream declares {encodedSize} bytes, more than the {limits.MaxMetadataBytes}-byte block limit."
            );
        }

        long codeBytes = 0;
        var decoder = JxlEntropyDecoder.Read(
            reader,
            JxlIccPredictor.Contexts,
            limits.MaxMetadataBytes,
            bytes =>
            {
                if (bytes > limits.MaxMetadataBytes - codeBytes)
                {
                    throw new LimitExceededException(
                        $"The JPEG XL ICC stream's histograms need {codeBytes + bytes} bytes, more than the {limits.MaxMetadataBytes}-byte block limit."
                    );
                }

                codeBytes += bytes;
            }
        );
        long size = (long)encodedSize;
        byte[] encoded = new byte[Math.Min(size, 4096)];
        for (long i = 0; i < size; i++)
        {
            if (i == encoded.Length)
            {
                Array.Resize(ref encoded, (int)Math.Min(size, (long)encoded.Length * 2));
            }

            if (i > 0 && (i & 0xFFFF) == 0)
            {
                JxlCheckpoints.Check(JxlCheckpoint.GlobalSymbols, i, cancellationToken);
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

    private static MalformedFileException Malformed(string what) => new($"The JPEG XL header {what}.");
}
