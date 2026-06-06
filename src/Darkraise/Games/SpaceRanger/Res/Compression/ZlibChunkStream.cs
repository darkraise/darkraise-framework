using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Compression;

/// <summary>
/// Reads and writes chunked zlib-compressed streams used by PKG TYPE_ZL entries. Each chunk is
/// preceded by a 4-byte little-endian length, then that many bytes of RFC 1950 zlib data,
/// decompressing to &lt;= 65536 bytes. Reading stops when cumulative output reaches the expected size.
/// </summary>
public static class ZlibChunkStream
{
    public const int DefaultChunkSize = 0x8000;

    private static readonly byte[] s_zl02Magic = Encoding.ASCII.GetBytes("ZL02");

    /// <summary>
    /// Compresses the input into a chunked zlib stream compatible with PKG TYPE_ZL payloads.
    /// Each emitted chunk is: [4-byte packSize][4-byte "ZL02"][4-byte uncompressed chunk size][zlib data].
    /// </summary>
    public static byte[] Compress(ReadOnlySpan<byte> input, int chunkSize = DefaultChunkSize)
    {
        if (chunkSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSize), "Chunk size must be positive.");
        }

        if (input.IsEmpty)
        {
            return Array.Empty<byte>();
        }

        using var output = new MemoryStream();
        byte[] u32Buf = new byte[4];

        int offset = 0;
        while (offset < input.Length)
        {
            int sliceLen = Math.Min(chunkSize, input.Length - offset);
            ReadOnlySpan<byte> slice = input.Slice(offset, sliceLen);

            byte[] deflated;
            using (var ms = new MemoryStream())
            {
                using (var zl = new ZLibStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                {
                    zl.Write(slice);
                }
                deflated = ms.ToArray();
            }

            // packSize = chunkHeader (8 bytes) + deflated bytes length
            uint packSize = (uint)(8 + deflated.Length);

            BinaryPrimitives.WriteUInt32LittleEndian(u32Buf, packSize);
            output.Write(u32Buf);
            output.Write(s_zl02Magic);

            BinaryPrimitives.WriteUInt32LittleEndian(u32Buf, (uint)sliceLen);
            output.Write(u32Buf);

            output.Write(deflated);

            offset += sliceLen;
        }

        return output.ToArray();
    }

    /// <summary>
    /// Decompresses a chunked zlib stream. Each chunk is: packSize(4) [+ chunkHeaderSize skipped bytes] + zlib data.
    /// </summary>
    public static byte[] Decompress(ReadOnlySpan<byte> input, int expectedSize, int chunkHeaderSize = 0)
    {
        if (expectedSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedSize), "Expected size cannot be negative.");
        }
        if (chunkHeaderSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkHeaderSize), "Chunk header size cannot be negative.");
        }
        if (expectedSize == 0)
        {
            return Array.Empty<byte>();
        }

        byte[] output = new byte[expectedSize];
        int written = 0;
        var reader = new SpanReader(input);

        while (written < expectedSize && reader.Remaining > 0)
        {
            uint packSize = reader.ReadUInt32LE();
            if (packSize == 0)
            {
                break;
            }
            if (packSize > int.MaxValue || packSize > reader.Remaining)
            {
                throw new InvalidDataException($"Chunk packSize {packSize} exceeds remaining input ({reader.Remaining}).");
            }

            ReadOnlySpan<byte> fullChunk = reader.ReadBytes((int)packSize);
            ReadOnlySpan<byte> chunkPayload = fullChunk.Slice(chunkHeaderSize);
            int chunkWritten = DecompressChunk(chunkPayload, output.AsSpan(written));
            if (chunkWritten == 0)
            {
                break;
            }
            written += chunkWritten;
        }

        if (written < expectedSize)
        {
            throw new InvalidDataException($"Decompressed {written} bytes but expected {expectedSize}.");
        }

        return output;
    }

    private static int DecompressChunk(ReadOnlySpan<byte> chunk, Span<byte> destination)
    {
        byte[] buffer = chunk.ToArray();
        using var input = new MemoryStream(buffer, writable: false);
        using var zl = new ZLibStream(input, CompressionMode.Decompress);

        int total = 0;
        while (total < destination.Length)
        {
            int n = zl.Read(destination[total..]);
            if (n == 0)
            {
                break;
            }
            total += n;
        }
        return total;
    }
}
