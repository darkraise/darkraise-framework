// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/mux/muxedit.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.WebP;

// The file libwebpmux assembles: WebPMuxNew, WebPMuxSetImage of WebPEncode's output, WebPMuxSetChunk of ICCP, EXIF
// and XMP, then WebPMuxAssemble (MuxCleanup, CreateVP8XChunk, and muxinternal.c's emitters). IPTC has no WebP chunk.
internal static class WebPMuxWriter
{
    private const int RiffHeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private const int TagSize = 4;
    private const int Vp8XChunkSize = 10;
    private const uint IccpFlag = 0x20;
    private const uint AlphaFlag = 0x10;
    private const uint ExifFlag = 0x08;
    private const uint XmpFlag = 0x04;

    // WebPMuxAssemble of one still: RIFF, VP8X, ICCP, then the image (ALPH, then VP8 or VP8L), EXIF and XMP; each chunk
    // padded to an even size. The image chunk holds what WebPEncode's chunk held: a VP8 payload with its padding byte
    // (VP8EncWrite counts it in the chunk size), a VP8L payload as it is. The ALPH chunk is the one WebPEncode wrote
    // beside VP8; a VP8L image carries its own alpha (MuxImageFinalize reads the header's alpha_is_used bit).
    internal static void WriteStill(
        Stream output,
        ReadOnlySpan<byte> image,
        bool lossless,
        ReadOnlySpan<byte> alph,
        int width,
        int height,
        ImageMetadata? metadata
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        if (lossless && !alph.IsEmpty)
            throw new ArgumentException("A VP8L image carries its own alpha; WebPEncode writes no ALPH for it.", nameof(alph));
        byte[]? icc = metadata?.IccProfile,
            exif = metadata?.Exif,
            xmp = metadata?.Xmp;

        // CreateVP8XChunk: the metadata flags and the alpha flag of an ALPH chunk; a file with no flag is the simple
        // format, written without VP8X. Only then does a VP8L image with alpha add the alpha flag.
        uint flags =
            (icc is not null ? IccpFlag : 0)
            | (exif is not null ? ExifFlag : 0)
            | (xmp is not null ? XmpFlag : 0)
            | (alph.IsEmpty ? 0 : AlphaFlag);
        if (flags != 0 && lossless && Vp8LHasAlpha(image))
            flags |= AlphaFlag;

        int imagePad = lossless ? 0 : image.Length & 1;
        long imageChunk = image.Length + imagePad;
        long size =
            RiffHeaderSize
            + (flags != 0 ? ChunkHeaderSize + Vp8XChunkSize : 0)
            + DiskSize(icc)
            + (alph.IsEmpty ? 0 : ChunkHeaderSize + Padded(alph.Length))
            + ChunkHeaderSize
            + Padded(imageChunk)
            + DiskSize(exif)
            + DiskSize(xmp);
        // MuxEmitRiffHeader stores the size in 32 bits.
        if (size > uint.MaxValue)
            throw new ArgumentException($"A {size}-byte WebP file does not fit a RIFF file.", nameof(metadata));

        Span<byte> header = stackalloc byte[RiffHeaderSize];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[TagSize..], (uint)(size - ChunkHeaderSize));
        "WEBP"u8.CopyTo(header[8..]);
        output.Write(header);
        if (flags != 0)
        {
            Span<byte> vp8x = stackalloc byte[Vp8XChunkSize];
            BinaryPrimitives.WriteUInt32LittleEndian(vp8x, flags);
            WriteUInt24(vp8x[4..], width - 1);
            WriteUInt24(vp8x[7..], height - 1);
            WriteChunk(output, "VP8X"u8, vp8x);
        }
        if (icc is not null)
            WriteChunk(output, "ICCP"u8, icc);
        if (!alph.IsEmpty)
            WriteChunk(output, "ALPH"u8, alph);
        WriteChunk(output, lossless ? "VP8L"u8 : "VP8 "u8, image, imagePad);
        if (exif is not null)
            WriteChunk(output, "EXIF"u8, exif);
        if (xmp is not null)
            WriteChunk(output, "XMP "u8, xmp);
    }

    // VP8LGetInfo's has_alpha: the bit after the 14-bit width and height fields that follow the 0x2f signature.
    private static bool Vp8LHasAlpha(ReadOnlySpan<byte> image) => image.Length >= 5 && (image[4] & 0x10) != 0;

    private static long DiskSize(byte[]? data) => data is null ? 0 : ChunkHeaderSize + Padded(data.Length);

    private static long Padded(long size) => size + (size & 1);

    // ChunkEmit: tag, size, data, and a zero byte when the size is odd. extra is a zero tail the size counts.
    private static void WriteChunk(Stream output, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> data, int extra = 0)
    {
        int chunkSize = data.Length + extra;
        Span<byte> header = stackalloc byte[ChunkHeaderSize];
        tag.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[TagSize..], (uint)chunkSize);
        output.Write(header);
        output.Write(data);
        int zeros = extra + (chunkSize & 1);
        if (zeros != 0)
            output.Write(stackalloc byte[zeros]);
    }

    private static void WriteUInt24(Span<byte> destination, int value)
    {
        destination[0] = (byte)value;
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)(value >> 16);
    }
}
