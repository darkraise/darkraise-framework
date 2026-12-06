// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/vp8l_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.WebP;

// The file WebPEncode returns for a still without metadata: the RIFF header and the one image chunk around an
// encoder's payload, padded to an even size.
internal static class WebPSimpleWriter
{
    private const int RiffHeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private const int TagSize = 4;

    // WriteImage: RIFF, its size, WEBP, then VP8L and the payload (whose first byte is the 0x2f signature).
    internal static byte[] Write(ReadOnlySpan<byte> image, bool lossless, ReadOnlySpan<byte> alph, int width, int height)
    {
        if (!lossless || !alph.IsEmpty)
            throw new NotSupportedException($"The lossy {width}x{height} WebP container lands in Tasks 25 and 26.");
        int pad = image.Length & 1;
        long riffSize = TagSize + ChunkHeaderSize + (long)image.Length + pad;
        if (riffSize > uint.MaxValue - ChunkHeaderSize)
            throw new ArgumentException($"A {image.Length}-byte VP8L payload does not fit a RIFF file.", nameof(image));
        var file = new byte[ChunkHeaderSize + riffSize];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(TagSize), (uint)riffSize);
        "WEBP"u8.CopyTo(file.AsSpan(8));
        "VP8L"u8.CopyTo(file.AsSpan(RiffHeaderSize));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(RiffHeaderSize + TagSize), (uint)image.Length);
        image.CopyTo(file.AsSpan(RiffHeaderSize + ChunkHeaderSize));
        return file;
    }
}
