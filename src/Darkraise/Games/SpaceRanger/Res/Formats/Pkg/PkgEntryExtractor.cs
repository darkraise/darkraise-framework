using System;
using System.Buffers;
using Darkraise.Games.SpaceRanger.Res.Compression;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

public static class PkgEntryExtractor
{
    internal const int FilePreambleSize = 4;
    internal const int ZlPreambleSize = 4;
    private const int ZlChunkHeaderSize = 8; // "ZL02" (4 bytes) + block size (4 bytes) per chunk

    /// <summary>
    /// Decompress (or copy through) the payload of a file or zl entry. Reads only this entry's bytes
    /// from the archive source, so extracting one entry never materializes the whole archive. Throws
    /// on folder entries.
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

        IPkgByteSource source = archive.Source;

        return entry.Type switch
        {
            PkgEntryType.File => ExtractFile(source, entry.Offset + FilePreambleSize, entry.Size),
            PkgEntryType.Zl => ExtractZl(source, entry.Offset + ZlPreambleSize, entry.SizeInArc - ZlPreambleSize, entry.Size),
            _ => throw new InvalidOperationException($"Unsupported entry type {entry.Type}."),
        };
    }

    private static byte[] ExtractFile(IPkgByteSource source, int payloadStart, int size)
    {
        if (payloadStart < 0 || (long)payloadStart + size > source.Length)
        {
            throw new ResFormatException("pkg", payloadStart, $"File payload extends past end of buffer (size {size}).");
        }
        byte[] result = new byte[size];
        source.Read(payloadStart, result);
        return result;
    }

    private static byte[] ExtractZl(IPkgByteSource source, int payloadStart, int streamLength, int size)
    {
        if (payloadStart < 0 || streamLength < 0 || (long)payloadStart + streamLength > source.Length)
        {
            throw new ResFormatException(
                "pkg",
                payloadStart,
                $"Zl payload extends past end of buffer (streamLength {streamLength})."
            );
        }
        byte[] rented = ArrayPool<byte>.Shared.Rent(streamLength == 0 ? 1 : streamLength);
        try
        {
            Span<byte> compressed = rented.AsSpan(0, streamLength);
            source.Read(payloadStart, compressed);
            return ZlibChunkStream.Decompress(compressed, expectedSize: size, chunkHeaderSize: ZlChunkHeaderSize);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }
}
