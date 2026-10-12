using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;

namespace Darkraise.Imaging.Benchmarks.Rows;

// FR-FILE-17's pre-flight estimate runs the whole PNG encode the export runs, so its latency moves when export cost
// moves. The estimate is cached per revision and settings, so every run opens the file in a fresh engine.
public sealed class ExportEstimateLatencyBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _runs;

    public ExportEstimateLatencyBenchRow(int width = SyntheticPng24.Width, int height = SyntheticPng24.Height, int runs = 3)
    {
        _width = width;
        _height = height;
        _runs = runs;
    }

    public override string Id => "export.estimate.ms";

    // Test-only proof of real work: set only from an actual EstimateSizeAsync result.
    public long? LastEstimateBytes { get; private set; }

    public override BenchSample Measure()
    {
        string path = SyntheticPng24.Write(_width, _height);
        try
        {
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                Metadata: MetadataPolicy.StripAll,
                ColorMode: ExportColorMode.ConvertToSRgb
            );
            var samples = new double[_runs];
            for (int i = 0; i < _runs; i++)
            {
                EngineRuntime? engine = null;
                try
                {
                    engine = BenchEngines.Create(new EngineOptions());
                    var open = engine.Documents.OpenAsync(path).GetAwaiter().GetResult();
                    var sw = Stopwatch.StartNew();
                    LastEstimateBytes = engine
                        .Export.EstimateSizeAsync(open.Document.CurrentRevision, settings, default)
                        .GetAwaiter()
                        .GetResult();
                    sw.Stop();
                    samples[i] = sw.Elapsed.TotalMilliseconds;
                }
                finally
                {
                    engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            Array.Sort(samples);
            // Value is the MEDIAN; the maximum is Worst, not P99. See TileBlendBenchRow.
            return new BenchSample(samples[samples.Length / 2], null, null, _runs) { Worst = samples[^1] };
        }
        finally
        {
            File.Delete(path);
        }
    }
}
