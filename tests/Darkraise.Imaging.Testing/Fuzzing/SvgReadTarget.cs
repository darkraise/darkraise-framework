using Darkraise.Imaging.Svg;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>svg-read</c> target: the whole input is an SVG document whose size and element names
/// <see cref="SvgDocument.Read"/> reads, with no rasteriser behind it.
/// </summary>
/// <remarks>
/// The reader requests nothing from <c>CodecBuffers</c>, so the request budgets only bound what it might; the heap
/// ceiling is what counts. The XML reader keeps one frame per open element and each distinct name once in its name
/// table, the name list and the set, so a document allocates a few times its own size, well under the 256 MiB
/// <c>HeapCeiling</c> within the 1 MiB input.
/// </remarks>
public static class SvgReadTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "svg-read",
            ["Darkraise.Imaging.Svg"],
            [
                "src/Darkraise/Imaging/Svg",
                "src/Darkraise/Imaging/Primitives/Geometry.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/SvgReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            "svg-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        SvgDocumentInfo info = SvgDocument.Read(input, context.CancellationToken);
        _ = info.ElementNames.Count;
    }
}
