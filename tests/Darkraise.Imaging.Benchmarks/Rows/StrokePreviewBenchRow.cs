using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Viewports;

namespace Darkraise.Imaging.Benchmarks.Rows;

// v0.26's rows: the time from one pointer update to the publish of the preview that carries its coverage,
// over a stroke drawn corner to corner across a 24-megapixel photo with a viewport attached at fit, so
// renders compete with the stroke the way they do on the glass. stroke.preview paints; clone.preview
// clones, which also pays for its private compositor's first read of each source tile.
//
// WHAT IS TIMED: IInteractiveSession.Update to the document's Changed event for the preview it causes.
// The first point emits the stroke's first dab and publishes; its publish is waited for but not timed.
// The second point emits nothing (the stroke builder holds back the segment ending at the newest point),
// so it is neither waited for nor timed. Every later point emits at least one dab because the brush
// spacing (2% of a 100-px tip) is shorter than the distance between points. Each step waits for its own
// publish before the next update, so latest-wins coalescing never merges two measured steps.
//
// WARM: the first warmupSteps timed steps are discarded, so JIT tiering and first-touch allocation are not
// in the figure (docs/v0.25-deferred-findings.md, on a target calibrated against a cold start).
//
// Value is the P99 sample, with the same caveat MoveDragBenchRow's header gives about what P99 buys at
// these sample counts.
public sealed class StrokePreviewBenchRow : BenchRow
{
    private readonly BrushToolKind _tool;
    private readonly int _width;
    private readonly int _height;
    private readonly int _points;
    private readonly int _warmupSteps;
    private readonly bool _requireOptimizedEngine;

    public StrokePreviewBenchRow(
        BrushToolKind tool = BrushToolKind.Brush,
        int width = 6000,
        int height = 4000,
        int points = 2000,
        int warmupSteps = 50,
        bool requireOptimizedEngine = true
    )
    {
        _tool = tool;
        _width = width;
        _height = height;
        _points = points;
        _warmupSteps = warmupSteps;
        _requireOptimizedEngine = requireOptimizedEngine;
    }

    public override string Id => _tool == BrushToolKind.CloneStamp ? "clone.preview" : "stroke.preview";

    // Test-only proof of real work, and the spread the spec asks for.
    public int? PublishesMeasured { get; private set; }
    public double? MedianMs { get; private set; }
    public double? P95FirstQuarterMs { get; private set; }
    public double? P95LastQuarterMs { get; private set; }

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("Stroke preview");

        EngineRuntime? engine = null;
        ViewportView? viewport = null;
        try
        {
            engine = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions());
            var doc = engine
                .Documents.CreateAsync(
                    new SizeI(_width, _height),
                    72,
                    ColorDepth.Bpc8,
                    ColorProfileId.SRgb,
                    BackgroundFill.White,
                    CancellationToken.None
                )
                .GetAwaiter()
                .GetResult();
            var layer = doc.CurrentRevision.Root.Children[0].Id;

            var output = new SizeI(1600, 1000);
            double fit = Math.Min((double)output.Width / _width, (double)output.Height / _height);
            viewport = doc.CreateViewport(
                new ViewportSpec(new RectD(0, 0, _width, _height), fit, output, MonitorProfileId.Default)
            );
            viewport.FrameAvailable += lease => lease.Dispose();

            using var published = new ManualResetEventSlim(false);
            doc.Changed += (_, _) => published.Set();

            using var session = doc.BeginBrushStroke(Descriptor(layer));
            var samples = new List<double>(_points);
            for (int i = 0; i < _points; i++)
            {
                published.Reset();
                long begin = Stopwatch.GetTimestamp();
                session.Update(InteractiveInput.Stroke(new StrokePoint(PointAt(i), 1f, PointerKind.Mouse, 0)));
                if (i == 1)
                    continue; // no dab, so no publish to wait for
                if (!published.Wait(TimeSpan.FromSeconds(30)))
                    throw new InvalidOperationException($"{Id}: point {i} produced no preview within 30 s.");
                double ms = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                if (i >= 2 && i - 2 >= _warmupSteps)
                    samples.Add(ms);
            }
            session.Cancel();

            var measured = samples.ToArray();
            PublishesMeasured = measured.Length;
            int quarter = Math.Max(1, measured.Length / 4);
            P95FirstQuarterMs = Percentile(measured[..quarter], 0.95);
            P95LastQuarterMs = Percentile(measured[^quarter..], 0.95);
            double mean = measured.Average();
            var sorted = measured.Order().ToArray();
            MedianMs = sorted[sorted.Length / 2];
            double p95 = sorted[(int)Math.Floor(0.95 * (sorted.Length - 1))];
            double p99 = sorted[(int)Math.Floor(0.99 * (sorted.Length - 1))];
            // The spread the verdict line does not carry: whether the cost is flat along the stroke is
            // the claim the incremental preview makes. The INFO prefix matches thumbnail.storm's.
            Console.WriteLine(
                FormattableString.Invariant(
                    $"INFO {Id} median={MedianMs:F2}ms p95={p95:F2}ms p95FirstQuarter={P95FirstQuarterMs:F2}ms p95LastQuarter={P95LastQuarterMs:F2}ms samples={sorted.Length}"
                )
            );
            return new BenchSample(p99, p99, mean > 0 ? 1000.0 / mean : null, sorted.Length) { Worst = sorted[^1] };
        }
        finally
        {
            viewport?.Dispose();
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private BrushStrokeDescriptor Descriptor(LayerId layer) =>
        new()
        {
            Tool = _tool,
            Target = new PaintTarget(layer, PaintTargetKind.LayerPixels),
            Foreground = new ColorRgba(0, 0, 0, 255),
            CloneOptions =
                _tool == BrushToolKind.CloneStamp
                    ? new CloneOptions(new PointD(_width / 2.0, 50), null, Aligned: true, SampleAllLayers: true)
                    : null,
            Brush = new BrushParameters
            {
                DiameterPx = 100,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.02f,
            },
        };

    // Corner to corner, inset by the brush radius so every dab lands on the canvas.
    private PointD PointAt(int i)
    {
        double t = _points <= 1 ? 0 : (double)i / (_points - 1);
        return new PointD(60 + t * (_width - 120), 60 + t * (_height - 120));
    }

    private static double Percentile(double[] values, double p)
    {
        var sorted = values.Order().ToArray();
        return sorted[(int)Math.Floor(p * (sorted.Length - 1))];
    }
}
