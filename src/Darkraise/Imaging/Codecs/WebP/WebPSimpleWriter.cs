// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/vp8l_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Codecs.WebP;

// The file WebPEncode returns for a still without metadata: the RIFF header and the one image chunk around an
// encoder's payload, padded to an even size. The lossy form is syntax_enc.c's VP8EncWrite (PutRIFFHeader,
// PutVP8XHeader, PutAlphaChunk, PutVP8Header), whose VP8 chunk size counts the padding byte; with an ALPH payload a
// VP8X chunk carrying only the alpha flag comes first.
internal static class WebPSimpleWriter
{
    private const int RiffHeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private const int TagSize = 4;
    private const int Vp8XChunkSize = 10;
    private const uint AlphaFlag = 0x10;

    // WriteImage: RIFF, its size, WEBP, then VP8L and the payload (whose first byte is the 0x2f signature); or, lossy,
    // VP8X and ALPH when alph is non-empty, then VP8 and the payload with its padding byte counted in the chunk size.
    internal static byte[] Write(ReadOnlySpan<byte> image, bool lossless, ReadOnlySpan<byte> alph, int width, int height)
    {
        if (lossless && !alph.IsEmpty)
            throw new ArgumentException("A VP8L image carries its own alpha; WebPEncode writes no ALPH for it.", nameof(alph));
        int pad = image.Length & 1;
        long chunkSize = lossless ? image.Length : (long)image.Length + pad;
        long riffSize = TagSize + ChunkHeaderSize + (long)image.Length + pad;
        int alphPad = alph.Length & 1;
        if (!alph.IsEmpty)
            riffSize += ChunkHeaderSize + Vp8XChunkSize + ChunkHeaderSize + (long)alph.Length + alphPad;
        // vp8l_enc.c fits the RIFF size in 32 bits with its chunk header; syntax_enc.c caps it at 0xfffffffe.
        if (riffSize > (lossless ? uint.MaxValue - ChunkHeaderSize : 0xfffffffeU))
            throw new ArgumentException(
                $"A {image.Length}-byte {(lossless ? "VP8L" : "VP8")} payload does not fit a RIFF file.",
                nameof(image)
            );
        var file = new byte[ChunkHeaderSize + riffSize];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(TagSize), (uint)riffSize);
        "WEBP"u8.CopyTo(file.AsSpan(8));
        int at = RiffHeaderSize;
        if (!alph.IsEmpty)
        {
            // PutVP8XHeader
            "VP8X"u8.CopyTo(file.AsSpan(at));
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + TagSize), Vp8XChunkSize);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + ChunkHeaderSize), AlphaFlag);
            WriteUInt24(file.AsSpan(at + ChunkHeaderSize + 4), width - 1);
            WriteUInt24(file.AsSpan(at + ChunkHeaderSize + 7), height - 1);
            at += ChunkHeaderSize + Vp8XChunkSize;
            // PutAlphaChunk: the size excludes the padding byte, which stays 0.
            "ALPH"u8.CopyTo(file.AsSpan(at));
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + TagSize), (uint)alph.Length);
            alph.CopyTo(file.AsSpan(at + ChunkHeaderSize));
            at += ChunkHeaderSize + alph.Length + alphPad;
        }
        (lossless ? "VP8L"u8 : "VP8 "u8).CopyTo(file.AsSpan(at));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + TagSize), (uint)chunkSize);
        image.CopyTo(file.AsSpan(at + ChunkHeaderSize));
        return file;
    }

    private static void WriteUInt24(Span<byte> destination, int value)
    {
        destination[0] = (byte)value;
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)(value >> 16);
    }
}
