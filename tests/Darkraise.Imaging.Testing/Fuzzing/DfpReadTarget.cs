using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Gpu;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>dfp-read</c> target: the whole input is a .dfp container, opened as a document and closed again. No tile may
/// stay in the engine's store, whether the file opened or was refused; one that does ends the run with an
/// <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// Under <see cref="Limits"/> the chunks inflate to at most 64 MiB, one of them held at a time, and the manifest and the
/// metadata entries to what 1 MiB of input can inflate to under their own caps. The tiles they decode to, 64 MiB
/// more, are heap arrays too.
/// </remarks>
public static class DfpReadTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists.
    internal static FormatReadLimits Limits => new(MaxCanvasPixels: 1_048_576, MaxLayers: 64, MaxDecodedBytes: 67_108_864);

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "dfp-read",
            ["Darkraise.Imaging.Formats"],
            [
                "src/Darkraise/Imaging/Formats/Dfp",
                "src/Darkraise/Imaging/Formats/FormatReadLimits.cs",
                "src/Darkraise/Imaging/Formats/Hardening",
                "src/Darkraise/Imaging/Documents/DocumentLimits.cs",
                "src/Darkraise/Imaging/Documents/DocumentLimits.Format.cs",
                "src/Darkraise/IO/Crc32.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/DfpReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 536_870_912),
            "dfp-read.dict",
            false,
            static (input, context) => RunAsync(input, context).GetAwaiter().GetResult()
        );

    private static async Task RunAsync(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        using var file = new MemoryStream(input.ToArray(), writable: false);
        await using EngineRuntime engine = TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });
        try
        {
            OpenResult opened = await new DfpReader(new DeflateTileCodec(), 2, Limits)
                .ReadAsync(file, engine, null, context.CancellationToken)
                .ConfigureAwait(false);
            await engine.Documents.CloseAsync(opened.Document.Id).ConfigureAwait(false);
        }
        finally
        {
            if (engine.Store.Pool.ResidentBytes != 0)
                throw new InvalidOperationException($"{engine.Store.Pool.ResidentBytes} bytes of tiles stayed in the store.");
        }
    }
}
