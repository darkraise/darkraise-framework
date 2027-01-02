using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>riff</c> target: the whole input is a RIFF file. It walks every top-level chunk and the chunk list inside
/// every <c>ANMF</c> payload, nested to the depth cap, and reads every chunk's data.
/// </summary>
public static class RiffTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    // An ANMF payload opens with its frame header (offsets, size, duration and flags) before its chunks.
    private const int FrameHeaderBytes = 16;

    // Budgets follow from the limits: MaxRequest is MaxValueBytes (8 MiB, a 1 MiB BYTE value widened to 64 bits);
    // there is no identify phase, so IdentifyBudget and BufferBudget are both MaxTotalBytes (64 MiB); HeapCeiling is
    // four times MaxTotalBytes (256 MiB) for the chunk index the reader builds beside its arrays.
    public static FuzzTarget Target { get; } =
        new(
            "riff",
            ["Darkraise.IO"],
            [
                "src/Darkraise/IO/Containers/RiffReader.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/RiffTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(
                MaxRequest: 8_388_608,
                IdentifyBudget: 67_108_864,
                BufferBudget: 67_108_864,
                HeapCeiling: 268_435_456
            ),
            "riff.dict",
            false,
            Run
        );

    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once
    // the fuzzer's trace map exists, and ContainerLimits is instrumented.
    internal static ContainerLimits Limits =>
        new(MaxNestingDepth: 16, MaxChainLength: 256, MaxValueBytes: 8_388_608, MaxTotalBytes: 67_108_864, MaxEntries: 4_096);

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        using IByteSource source = ByteSource.FromMemory(input);
        RiffReader reader = RiffReader.Open(source, Limits, context.CancellationToken);
        foreach (RiffChunk chunk in reader.Chunks())
            Visit(reader, chunk);
    }

    private static void Visit(RiffReader reader, RiffChunk chunk)
    {
        reader.ReadData(chunk);
        if (chunk.FourCc != "ANMF" || chunk.Size < FrameHeaderBytes)
            return;
        foreach (RiffChunk inner in reader.ChunksIn(chunk.DataOffset + FrameHeaderBytes, chunk.Size - FrameHeaderBytes))
            Visit(reader, inner);
    }
}
