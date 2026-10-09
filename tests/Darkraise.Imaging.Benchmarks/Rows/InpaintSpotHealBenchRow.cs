using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint.Inpainting;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Benchmarks.Rows;

// FR-TOOL-08: one spot-heal click, the blemish case, on the same 24 MP noise document inpaint.fill uses,
// timed from SpotHeal.RunAsync to its committed result. Informational: doc 05 sets no figure for spot
// heal, and the 500 ms target is this row's own first guess at "the spot is gone as the button comes
// up". Each timed run is undone before the next, so every run heals the same picture.
//
// BUILD CONFIGURATION IS PART OF THE MEASUREMENT, as for panzoom.frame: see EngineBuildGuard.
public sealed class InpaintSpotHealBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly double _radius;
    private readonly int _runs;
    private readonly bool _requireOptimizedEngine;

    public InpaintSpotHealBenchRow(
        int width = 6000,
        int height = 4000,
        double radius = 20,
        int runs = 9,
        bool requireOptimizedEngine = true
    )
    {
        _width = width;
        _height = height;
        _radius = radius;
        _runs = runs;
        _requireOptimizedEngine = requireOptimizedEngine;
    }

    public override string Id => "inpaint.spotheal";

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("Spot Healing");
        string path = InpaintFillBenchRow.WriteNoiseJpeg(_width, _height);

        // Sync-over-async is safe here: this runs in the dfverify console and test infra, never inside
        // the app, so there is no SynchronizationContext to deadlock against.
        EngineRuntime? engine = null;
        try
        {
            engine = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions());
            var doc = engine.Documents.OpenAsync(path).GetAwaiter().GetResult().Document;
            var layer = doc.CurrentRevision.Root.Children[0].Id;
            var request = new SpotHealRequest(layer, [new PointD(_width / 2.0, _height / 2.0)], _radius, 1f, false);

            Heal(doc, request); // warm-up
            var samples = new double[_runs];
            for (int i = 0; i < _runs; i++)
            {
                var sw = Stopwatch.StartNew();
                Heal(doc, request);
                sw.Stop();
                samples[i] = sw.Elapsed.TotalMilliseconds;
            }
            Array.Sort(samples);
            double p99 = samples[Math.Min(samples.Length - 1, (int)(samples.Length * 0.99))];
            return new BenchSample(samples[samples.Length / 2], p99, null, _runs) { Worst = samples[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
            File.Delete(path);
        }
    }

    private static void Heal(Document doc, SpotHealRequest request)
    {
        var result = SpotHeal.RunAsync(doc, request, null, default).GetAwaiter().GetResult();
        if (!result.Succeeded)
            throw new InvalidOperationException($"inpaint.spotheal: the heal was refused: {result.Failure?.Message}");
        doc.History.UndoAsync().GetAwaiter().GetResult();
    }
}
