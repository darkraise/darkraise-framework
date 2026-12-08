using System.Buffers.Binary;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>games-zl-chunks</c> target, for
/// <see cref="ZlibChunkStream.Decompress(ReadOnlySpan{byte}, int, int, DecodeLimits, CancellationToken)"/> under
/// <see cref="Limits"/>. The input carries the two arguments an archive gives the decompressor: byte 0 chooses the
/// chunk header size (0 when even, 8 when odd), bytes 1 to 4 are the expected size (little-endian, top bit cleared),
/// and the chunks follow. The request budgets are 0 and the heap ceiling is the bound, as for
/// <see cref="ZlUnpackTarget"/>.
/// </summary>
public static class ZlChunksTarget
{
    /// <summary>The largest input run; a larger one returns at once.</summary>
    public const int MaxInputBytes = 1_048_576;

    private const int PrefixBytes = 5;

    public static FuzzTarget Target { get; } =
        new(
            "games-zl-chunks",
            ZlUnpackTarget.Prefixes,
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/ZlChunksTarget.cs",
                "src/Darkraise/Games/SpaceRanger/Res/Compression/ZlibChunkStream.cs",
                "src/Darkraise/Games/SpaceRanger/Res/Io/SpanReader.cs",
                .. ZlUnpackTarget.SharedSources,
            ],
            ZlUnpackTarget.Budgets,
            null,
            false,
            Run
        );

    public static DecodeLimits Limits => ZlUnpackTarget.Limits;

    /// <summary>Three chunks of 1,000 bytes with the 8-byte chunk header <see cref="ZlibChunkStream.Compress"/> writes.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes)> Seeds()
    {
        byte[] chunks = ZlibChunkStream.Compress(ZlUnpackTarget.Pattern(3_000), chunkSize: 1_000);
        var bytes = new byte[PrefixBytes + chunks.Length];
        bytes[0] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(1), 3_000);
        chunks.CopyTo(bytes, PrefixBytes);
        return [("three-chunks", bytes)];
    }

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxInputBytes || input.Length < PrefixBytes)
            return;
        ReadOnlySpan<byte> bytes = input.Span;
        int chunkHeaderSize = (bytes[0] & 1) == 0 ? 0 : 8;
        int expectedSize = (int)(BinaryPrimitives.ReadUInt32LittleEndian(bytes[1..]) & 0x7FFF_FFFF);
        ZlibChunkStream.Decompress(bytes[PrefixBytes..], expectedSize, chunkHeaderSize, Limits, context.CancellationToken);
    }
}
