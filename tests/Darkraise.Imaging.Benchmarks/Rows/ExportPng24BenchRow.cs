using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;

namespace Darkraise.Imaging.Benchmarks.Rows;

// Full export time of a 24 MP document to an 8-bit PNG through the engine's own encoder.
public sealed class ExportPng24BenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _runs;

    public ExportPng24BenchRow(int width = SyntheticPng24.Width, int height = SyntheticPng24.Height, int runs = 3)
    {
        _width = width;
        _height = height;
        _runs = runs;
    }

    public override string Id => "export.png24";

    // Test-only proof of real work: set only from the length of a file a real ExportAsync wrote.
    public long? LastExportBytes { get; private set; }

    public override BenchSample Measure()
    {
        string source = SyntheticPng24.Write(_width, _height);
        EngineRuntime? engine = null;
        try
        {
            engine = BenchEngines.Create(new EngineOptions());
            var open = engine.Documents.OpenAsync(source).GetAwaiter().GetResult();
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
                string path = Path.Combine(Path.GetTempPath(), $"df-pngexport-{Guid.NewGuid():N}.png");
                try
                {
                    var sw = Stopwatch.StartNew();
                    engine
                        .Export.ExportAsync(open.Document.CurrentRevision, path, settings, null, default)
                        .GetAwaiter()
                        .GetResult();
                    sw.Stop();
                    samples[i] = sw.Elapsed.TotalMilliseconds;
                    LastExportBytes = new FileInfo(path).Length;
                }
                finally
                {
                    File.Delete(path);
                }
            }
            Array.Sort(samples);
            // Value is the MEDIAN; the maximum is Worst, not P99. See TileBlendBenchRow.
            return new BenchSample(samples[samples.Length / 2], null, null, _runs) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(source);
        }
    }
}
