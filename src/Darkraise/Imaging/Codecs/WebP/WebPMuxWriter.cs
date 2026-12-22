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
    private const int AnmfChunkSize = 16;
    private const int AnimChunkSize = 6;
    private const uint IccpFlag = 0x20;
    private const uint AlphaFlag = 0x10;
    private const uint ExifFlag = 0x08;
    private const uint XmpFlag = 0x04;
    private const uint AnimationFlag = 0x02;

    // WebPAnimEncoderOptionsInit's anim_params.bgcolor (white), which WebPMuxSetAnimationParams stores as it is.
    private const uint AnimationBackground = 0xffffffff;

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

    // WebPAnimEncoderAssemble's file (WebPMuxSetCanvasSize, WebPMuxSetAnimationParams, WebPMuxAssemble of the pushed
    // frames), and, with metadata, what WebPMuxCreate, WebPMuxSetChunk of ICCP, EXIF and XMP and WebPMuxAssemble make
    // of it: RIFF, VP8X, ICCP, ANIM, one ANMF per frame (its header, then ALPH and VP8 or VP8L as WebPEncode wrote
    // them, so a VP8 chunk's size counts its padding byte), EXIF and XMP. MuxCleanup writes a single frame that
    // covers the canvas as a still, without ANMF and ANIM. written, when given, hears each ANMF frame's index once its
    // chunks are out.
    internal static void WriteAnimation(
        Stream output,
        IReadOnlyList<WebPEncodedFrame> frames,
        int canvasWidth,
        int canvasHeight,
        int loopCount,
        ImageMetadata? metadata,
        Action<int>? written = null
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(frames);
        if (frames.Count == 0)
            throw new ArgumentException("An animation needs a frame.", nameof(frames));
        ArgumentOutOfRangeException.ThrowIfNegative(loopCount);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(loopCount, ushort.MaxValue);
        if (frames.Count == 1 && frames[0].Width == canvasWidth && frames[0].Height == canvasHeight)
        {
            WebPEncodedFrame still = frames[0];
            WriteStill(output, still.Image, still.Lossless, still.Alph ?? [], canvasWidth, canvasHeight, metadata);
            return;
        }

        byte[]? icc = metadata?.IccProfile,
            exif = metadata?.Exif,
            xmp = metadata?.Xmp;
        // CreateVP8XChunk: the animation flag makes the flags non-zero, so MuxHasAlpha's frames (an ALPH chunk, or a
        // VP8L header's alpha bit) set the alpha flag too.
        uint flags =
            (icc is not null ? IccpFlag : 0)
            | (exif is not null ? ExifFlag : 0)
            | (xmp is not null ? XmpFlag : 0)
            | AnimationFlag;
        long size = RiffHeaderSize + ChunkHeaderSize + Vp8XChunkSize + DiskSize(icc) + ChunkHeaderSize + AnimChunkSize;
        foreach (WebPEncodedFrame frame in frames)
        {
            if (frame.Lossless && frame.Alph is not null)
                throw new ArgumentException(
                    "A VP8L image carries its own alpha; WebPEncode writes no ALPH for it.",
                    nameof(frames)
                );
            if (frame.X + frame.Width > canvasWidth || frame.Y + frame.Height > canvasHeight)
                throw new ArgumentException(
                    $"A {frame.Width}x{frame.Height} frame at {frame.X},{frame.Y} passes the {canvasWidth}x{canvasHeight} canvas.",
                    nameof(frames)
                );
            if (frame.Alph is not null || (frame.Lossless && Vp8LHasAlpha(frame.Image)))
                flags |= AlphaFlag;
            size += ChunkHeaderSize + FramePayloadSize(frame);
        }
        size += DiskSize(exif) + DiskSize(xmp);
        // MuxEmitRiffHeader stores the size in 32 bits.
        if (size > uint.MaxValue)
            throw new ArgumentException($"A {size}-byte WebP file does not fit a RIFF file.", nameof(frames));

        Span<byte> header = stackalloc byte[RiffHeaderSize];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[TagSize..], (uint)(size - ChunkHeaderSize));
        "WEBP"u8.CopyTo(header[8..]);
        output.Write(header);

        Span<byte> vp8x = stackalloc byte[Vp8XChunkSize];
        BinaryPrimitives.WriteUInt32LittleEndian(vp8x, flags);
        WriteUInt24(vp8x[4..], canvasWidth - 1);
        WriteUInt24(vp8x[7..], canvasHeight - 1);
        WriteChunk(output, "VP8X"u8, vp8x);
        if (icc is not null)
            WriteChunk(output, "ICCP"u8, icc);

        Span<byte> anim = stackalloc byte[AnimChunkSize];
        BinaryPrimitives.WriteUInt32LittleEndian(anim, AnimationBackground);
        BinaryPrimitives.WriteUInt16LittleEndian(anim[4..], (ushort)loopCount);
        WriteChunk(output, "ANIM"u8, anim);

        Span<byte> anmf = stackalloc byte[AnmfChunkSize];
        Span<byte> anmfHeader = stackalloc byte[ChunkHeaderSize];
        "ANMF"u8.CopyTo(anmfHeader);
        for (int index = 0; index < frames.Count; index++)
        {
            WebPEncodedFrame frame = frames[index];
            // MuxImageEmit: ChunkEmitSpecial's ANMF size spans the frame's ALPH and image chunks; CreateFrameData's
            // fields.
            WriteUInt24(anmf, frame.X / 2);
            WriteUInt24(anmf[3..], frame.Y / 2);
            WriteUInt24(anmf[6..], frame.Width - 1);
            WriteUInt24(anmf[9..], frame.Height - 1);
            WriteUInt24(anmf[12..], frame.DurationMs);
            anmf[15] = (byte)((frame.Blend ? 0 : 2) | (frame.DisposeToBackground ? 1 : 0));
            BinaryPrimitives.WriteUInt32LittleEndian(anmfHeader[TagSize..], (uint)FramePayloadSize(frame));
            output.Write(anmfHeader);
            output.Write(anmf);
            if (frame.Alph is not null)
                WriteChunk(output, "ALPH"u8, frame.Alph);
            WriteChunk(output, frame.Lossless ? "VP8L"u8 : "VP8 "u8, frame.Image, frame.Lossless ? 0 : frame.Image.Length & 1);
            written?.Invoke(index);
        }
        if (exif is not null)
            WriteChunk(output, "EXIF"u8, exif);
        if (xmp is not null)
            WriteChunk(output, "XMP "u8, xmp);
    }

    // An ANMF chunk's payload: its 16 bytes, the ALPH chunk and the image chunk, each padded.
    private static long FramePayloadSize(WebPEncodedFrame frame)
    {
        long imageChunk = frame.Image.Length + (frame.Lossless ? 0 : frame.Image.Length & 1);
        return AnmfChunkSize + DiskSize(frame.Alph) + ChunkHeaderSize + Padded(imageChunk);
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
