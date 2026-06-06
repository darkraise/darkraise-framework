using System;
using Darkraise.Games.SpaceRanger.Res.Compression;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

public static class PkgEntryExtractor
{
    internal const int FilePreambleSize = 4;
    internal const int ZlPreambleSize = 4;
    private const int ZlChunkHeaderSize = 8; // "ZL02" (4 bytes) + block size (4 bytes) per chunk

    /// <summary>
    /// Decompress (or copy through) the payload of a file or zl entry. Throws on folder entries.
    /// </summary>
    public static byte[] Extract(PkgArchive archive, PkgEntry entry)
    {
        if (entry.Type == PkgEntryType.Folder)
        {
            throw new InvalidOperationException("Cannot extract a folder entry; use entry.Subdirectory.");
        }

        if (entry.Size == 0)
        {
            return Array.Empty<byte>();
        }

        ReadOnlySpan<byte> raw = archive.RawBytes.AsSpan();

        return entry.Type switch
        {
            PkgEntryType.File => ExtractFile(raw, entry.Offset + FilePreambleSize, entry.Size),
            PkgEntryType.Zl => ExtractZl(raw, entry.Offset + ZlPreambleSize, entry.SizeInArc - ZlPreambleSize, entry.Size),
            _ => throw new InvalidOperationException($"Unsupported entry type {entry.Type}."),
        };
    }

    private static byte[] ExtractFile(ReadOnlySpan<byte> raw, int payloadStart, int size)
    {
        if (payloadStart < 0 || (long)payloadStart + size > raw.Length)
        {
            throw new ResFormatException("pkg", payloadStart, $"File payload extends past end of buffer (size {size}).");
        }
        return raw.Slice(payloadStart, size).ToArray();
    }

    private static byte[] ExtractZl(ReadOnlySpan<byte> raw, int payloadStart, int streamLength, int size)
    {
        if (payloadStart < 0 || (long)payloadStart + streamLength > raw.Length)
        {
            throw new ResFormatException(
                "pkg",
                payloadStart,
                $"Zl payload extends past end of buffer (streamLength {streamLength})."
            );
        }
        ReadOnlySpan<byte> compressed = raw.Slice(payloadStart, streamLength);
        return ZlibChunkStream.Decompress(compressed, expectedSize: size, chunkHeaderSize: ZlChunkHeaderSize);
    }
}
