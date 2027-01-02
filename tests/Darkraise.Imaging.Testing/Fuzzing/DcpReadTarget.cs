using Darkraise.Imaging.Formats.Dcp;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>The <c>dcp-read</c> target: the whole input is a camera profile, read under the reader's own caps.</summary>
/// <remarks>
/// A tag's values lie inside the file and each tag is read once, so a run allocates a copy of the input, its directory
/// and at most three tables and a table's copy each, each no larger than the input.
/// </remarks>
public static class DcpReadTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "dcp-read",
            ["Darkraise.Imaging.Formats", "Darkraise.IO"],
            [
                "src/Darkraise/Imaging/Formats/Dcp/DcpReader.cs",
                "src/Darkraise/Imaging/Formats/Dcp/DcpColorTable.cs",
                "src/Darkraise/Imaging/Formats/Dcp/DcpProfile.cs",
                "src/Darkraise/Imaging/Formats/Hardening",
                "src/Darkraise/IO/Containers/TiffReader.cs",
                "src/Darkraise/IO/Containers/TiffReader.Values.cs",
                "src/Darkraise/IO/Containers/TiffIfd.cs",
                "src/Darkraise/IO/Containers/ContainerLimits.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/DcpReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 67_108_864),
            "dcp-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        DcpReader.Read(input, context.CancellationToken);
    }
}
