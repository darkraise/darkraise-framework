using System.Collections.Concurrent;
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

    // An engine keeps the colour profiles its files brought, so it is replaced now and then.
    private const int RunsPerEngine = 256;

    private static readonly ConcurrentBag<Engine> Engines = [];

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
                "src/Darkraise/IO/NetworkPath.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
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
        // Closing an engine takes some 20 ms, many times what a file takes, so one serves a run after another.
        if (!Engines.TryTake(out Engine? engine))
            engine = new Engine(TestEngines.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }), Runs: 0);
        EngineRuntime runtime = engine.Runtime;
        bool kept = false;
        try
        {
            await OpenAndCloseAsync(file, runtime, context.CancellationToken).ConfigureAwait(false);
            if (runtime.Store.Pool.ResidentBytes != 0)
                throw new InvalidOperationException($"{runtime.Store.Pool.ResidentBytes} bytes of tiles stayed in the store.");
            kept = engine.Runs + 1 < RunsPerEngine;
            if (kept)
                Engines.Add(engine with { Runs = engine.Runs + 1 });
        }
        finally
        {
            if (!kept)
                await runtime.DisposeAsync().ConfigureAwait(false);
        }
    }

    // A refusal ends here, so that the store is looked at after it too.
    private static async Task OpenAndCloseAsync(Stream file, EngineRuntime engine, CancellationToken ct)
    {
        try
        {
            OpenResult opened = await new DfpReader(new DeflateTileCodec(), 2, Limits)
                .ReadAsync(file, engine, null, ct)
                .ConfigureAwait(false);
            await engine.Documents.CloseAsync(opened.Document.Id).ConfigureAwait(false);
        }
        catch (FileFormatException) { }
    }

    private sealed record Engine(EngineRuntime Runtime, int Runs);
}
