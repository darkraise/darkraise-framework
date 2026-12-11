using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Io;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Games.SpaceRanger.Res.Compression;

/// <summary>
/// Reads and writes chunked zlib-compressed streams used by PKG TYPE_ZL entries. Each chunk is
/// preceded by a 4-byte little-endian length, then that many bytes of RFC 1950 zlib data,
/// decompressing to &lt;= 65536 bytes. Reading stops when cumulative output reaches the expected size.
/// </summary>
public static class ZlibChunkStream
{
    public const int DefaultChunkSize = 0x8000;

    private const string FormatName = "pkg";

    // Deflate packs at most 1,032 bytes into one, so a declared size above this many times the stored bytes cannot
    // be what the chunks hold.
    private const long MaxInflateRatio = 1032;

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
    /// Decompresses a chunked zlib stream under <see cref="DecodeLimits.Default"/>. Each chunk is: packSize(4)
    /// [+ chunkHeaderSize skipped bytes] + zlib data.
    /// </summary>
    /// <param name="input">The chunks.</param>
    /// <param name="expectedSize">The size the chunks unpack to, as the archive declares it.</param>
    /// <param name="chunkHeaderSize">The bytes to skip between a chunk's length and its zlib data.</param>
    /// <returns>The unpacked bytes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="expectedSize"/> or <paramref name="chunkHeaderSize"/> is negative.
    /// </exception>
    /// <exception cref="ResFormatException">
    /// <paramref name="expectedSize"/> is more than one array holds or more than 1,032 times the input's length, a
    /// chunk's length is cut short, passes the input or is below <paramref name="chunkHeaderSize"/>, a chunk is
    /// corrupt, or the chunks unpack to fewer bytes than <paramref name="expectedSize"/>.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// <paramref name="expectedSize"/> passes <see cref="DecodeLimits.MaxDecompressedBytes"/>.
    /// </exception>
    public static byte[] Decompress(ReadOnlySpan<byte> input, int expectedSize, int chunkHeaderSize = 0) =>
        Decompress(input, expectedSize, chunkHeaderSize, DecodeLimits.Default, CancellationToken.None);

    /// <summary>
    /// Decompresses a chunked zlib stream. Each chunk is: packSize(4) [+ chunkHeaderSize skipped bytes] + zlib data.
    /// <paramref name="expectedSize"/> is checked against <see cref="DecodeLimits.MaxDecompressedBytes"/> and
    /// against what the input can unpack to before anything is allocated for it.
    /// </summary>
    /// <param name="input">The chunks.</param>
    /// <param name="expectedSize">The size the chunks unpack to, as the archive declares it.</param>
    /// <param name="chunkHeaderSize">The bytes to skip between a chunk's length and its zlib data.</param>
    /// <param name="limits">The limits of the call; only <see cref="DecodeLimits.MaxDecompressedBytes"/> is read.</param>
    /// <param name="cancellationToken">Checked before anything is allocated and once per chunk.</param>
    /// <returns>The unpacked bytes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="expectedSize"/> or <paramref name="chunkHeaderSize"/> is negative.
    /// </exception>
    /// <exception cref="ResFormatException">
    /// <paramref name="expectedSize"/> is more than one array holds or more than 1,032 times the input's length, a
    /// chunk's length is cut short, passes the input or is below <paramref name="chunkHeaderSize"/>, a chunk is
    /// corrupt, or the chunks unpack to fewer bytes than <paramref name="expectedSize"/>.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// <paramref name="expectedSize"/> passes <see cref="DecodeLimits.MaxDecompressedBytes"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static byte[] Decompress(
        ReadOnlySpan<byte> input,
        int expectedSize,
        int chunkHeaderSize,
        DecodeLimits limits,
        CancellationToken cancellationToken = default
    )
    {
        if (expectedSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedSize), "Expected size cannot be negative.");
        }
        if (chunkHeaderSize < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkHeaderSize), "Chunk header size cannot be negative.");
        }
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        if (expectedSize == 0)
        {
            return Array.Empty<byte>();
        }

        if (expectedSize > Array.MaxLength)
        {
            throw new ResFormatException(
                FormatName,
                0,
                $"The pkg entry declares {expectedSize} bytes, more than one array holds."
            );
        }
        if (expectedSize > limits.MaxDecompressedBytes)
        {
            throw new ImageLimitExceededException(
                $"The pkg entry declares {expectedSize} bytes; the limit is {limits.MaxDecompressedBytes}."
            );
        }
        if (expectedSize > MaxInflateRatio * input.Length)
        {
            throw new ResFormatException(
                FormatName,
                0,
                $"The pkg entry declares {expectedSize} bytes, more than its {input.Length} stored bytes can unpack to."
            );
        }

        byte[] output = new byte[expectedSize];
        int written = 0;
        var reader = new SpanReader(input);

        while (written < expectedSize && reader.Remaining > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int chunkOffset = reader.Position;
            if (reader.Remaining < 4)
            {
                throw new ResFormatException(
                    FormatName,
                    chunkOffset,
                    $"A chunk length is cut short: {reader.Remaining} of 4 bytes."
                );
            }
            uint packSize = reader.ReadUInt32LE();
            if (packSize == 0)
            {
                break;
            }
            if (packSize > int.MaxValue || packSize > reader.Remaining)
            {
                throw new ResFormatException(
                    FormatName,
                    chunkOffset,
                    $"Chunk packSize {packSize} exceeds remaining input ({reader.Remaining})."
                );
            }
            if (packSize < chunkHeaderSize)
            {
                throw new ResFormatException(
                    FormatName,
                    chunkOffset,
                    $"Chunk packSize {packSize} is below the chunk header's {chunkHeaderSize} bytes."
                );
            }

            ReadOnlySpan<byte> fullChunk = reader.ReadBytes((int)packSize);
            ReadOnlySpan<byte> chunkPayload = fullChunk.Slice(chunkHeaderSize);
            int chunkWritten;
            try
            {
                chunkWritten = DecompressChunk(chunkPayload, output.AsSpan(written));
            }
            // A zlib header that asks for a preset dictionary ends in the runtime's internal ZLibException, an IOException;
            // the source is memory, so no other IOException reaches here.
            catch (Exception e) when (e is InvalidDataException or IOException)
            {
                throw new ResFormatException(FormatName, chunkOffset, e.Message, e);
            }
            if (chunkWritten == 0)
            {
                break;
            }
            written += chunkWritten;
        }

        if (written < expectedSize)
        {
            throw new ResFormatException(
                FormatName,
                reader.Position,
                $"Decompressed {written} bytes but expected {expectedSize}."
            );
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
