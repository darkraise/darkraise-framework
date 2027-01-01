using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Psd;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>psd-read</c> target: the whole input is a PSD, whose composite is decoded to tiles and to rows and whose layers
/// are imported, each of them whether or not the others were refused. The two composites must agree on whether the file
/// has one, and no tile may stay in the store after a refusal or a release; anything else ends the run with an
/// <see cref="InvalidOperationException"/>, outside the expected set.
/// </summary>
/// <remarks>
/// Under <see cref="Limits"/> a run decodes at most 64 MiB of planes. A layer that stores one plane still fills all four
/// samples of its pixels, so its tiles, which are heap arrays, come to 256 MiB; each composite adds at most 8 MiB.
/// </remarks>
public static class PsdReadTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: a larger file returns before the reader.</summary>
    public const int MaxFileBytes = 1_048_576;

    // Built on every access, never in a static initializer: under a campaign, instrumented code may run only once the
    // fuzzer's trace map exists.
    internal static FormatReadLimits Limits => new(MaxCanvasPixels: 1_048_576, MaxLayers: 64, MaxDecodedBytes: 67_108_864);

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "psd-read",
            ["Darkraise.Imaging.Formats"],
            [
                "src/Darkraise/Imaging/Formats/Psd",
                "src/Darkraise/Imaging/Formats/Ingest/SurfaceIngest.cs",
                "src/Darkraise/Imaging/Formats/FormatReadLimits.cs",
                "src/Darkraise/Imaging/Formats/Hardening/SafeBinaryReader.cs",
                "src/Darkraise/Imaging/Documents/DocumentLimits.cs",
                "src/Darkraise/Imaging/Documents/DocumentLimits.Format.cs",
                "src/Darkraise/Imaging/FileFormatException.cs",
                "src/Darkraise/IO/LimitExceededException.cs",
                "src/Darkraise/Imaging/ImagingException.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/PsdReadTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/ContractSink.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 402_653_184),
            "psd-read.dict",
            false,
            Run
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxFileBytes)
            return;
        byte[] file = input.ToArray();
        FormatReadLimits limits = Limits;
        CancellationToken ct = context.CancellationToken;
        context.MarkIdentifyDone();

        var store = TileStore.CreateForTests(1L << 28);
        bool tiles = Try(() =>
        {
            PsdCodec.DecodeToSurface(file, store, out TileDeltaSet delta, ct, limits);
            delta.ReleaseAfters();
            delta.Dispose();
        });
        bool rows = Try(() => PsdCodec.DecodeCompositeBgra8(file, out _, out _, ct, limits));
        if (tiles != rows)
            throw new InvalidOperationException($"The composite decoded to tiles: {tiles}, to rows: {rows}.");

        Try(() => PsdLayerImporter.BuildRevision(file, store, 72, static _ => { }, ct, limits).Release());
        if (store.Pool.ResidentBytes != 0)
            throw new InvalidOperationException($"{store.Pool.ResidentBytes} bytes of tiles stayed in the store.");
    }

    private static bool Try(Action read)
    {
        try
        {
            read();
            return true;
        }
        catch (FileFormatException)
        {
            return false;
        }
    }
}
