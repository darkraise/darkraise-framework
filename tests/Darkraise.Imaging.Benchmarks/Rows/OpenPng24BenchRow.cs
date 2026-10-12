using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Benchmarks.Rows;

// Full open time of a 24 MP PNG through the engine's own decoder, the PNG counterpart of open.jpeg24.
public sealed class OpenPng24BenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _coldRuns;

    public OpenPng24BenchRow(int width = SyntheticPng24.Width, int height = SyntheticPng24.Height, int coldRuns = 3)
    {
        _width = width;
        _height = height;
        _coldRuns = coldRuns;
    }

    public override string Id => "open.png24";

    // Test-only proof of real work: set only once a real OpenAsync has decoded a canvas of this size.
    public SizeI? LastOpenedCanvasSize { get; private set; }

    public override BenchSample Measure()
    {
        string path = SyntheticPng24.Write(_width, _height);
        EngineRuntime? engine = null;
        try
        {
            engine = BenchEngines.Create(new EngineOptions());
            var samples = new double[_coldRuns];
            for (int i = 0; i < _coldRuns; i++)
            {
                var sw = Stopwatch.StartNew();
                var open = engine.Documents.OpenAsync(path).GetAwaiter().GetResult();
                sw.Stop();
                LastOpenedCanvasSize = open.Document.CurrentRevision.CanvasSize;
                samples[i] = sw.Elapsed.TotalMilliseconds;
                engine.Documents.CloseAsync(open.Document.Id).GetAwaiter().GetResult();
            }
            Array.Sort(samples);
            // Value is the MEDIAN; the maximum is Worst, not P99. See TileBlendBenchRow.
            return new BenchSample(samples[samples.Length / 2], null, null, _coldRuns) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(path);
        }
    }
}
