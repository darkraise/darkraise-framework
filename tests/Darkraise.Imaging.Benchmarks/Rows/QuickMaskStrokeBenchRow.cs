using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections.Commands;

namespace Darkraise.Imaging.Benchmarks.Rows;

// v0.34's row: what a stroke costs in Quick Mask against the same stroke on a layer. A Quick Mask preview
// invalidates the composite cache under its dabs although no layer changed, so the stroke recomposites the
// stack beneath it; the row times the whole gesture, first point to committed, so that cost is inside the
// number. Value is the median difference (Quick Mask minus layer) over the runs; every stroke is undone
// before the next. Informational: nothing sets a figure for this yet.
//
// BUILD CONFIGURATION IS PART OF THE MEASUREMENT, as for panzoom.frame: see EngineBuildGuard.
public sealed class QuickMaskStrokeBenchRow : BenchRow
{
    private readonly int _width;
    private readonly int _height;
    private readonly int _runs;
    private readonly bool _requireOptimizedEngine;

    public QuickMaskStrokeBenchRow(int width = 6000, int height = 4000, int runs = 5, bool requireOptimizedEngine = true)
    {
        _width = width;
        _height = height;
        _runs = runs;
        _requireOptimizedEngine = requireOptimizedEngine;
    }

    public override string Id => "quickmask.stroke";

    /// <summary>The median Quick Mask stroke on its own, over the runs.</summary>
    public double? QuickMaskStrokeMs { get; private set; }

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("Quick Mask");

        // Sync-over-async is safe here: this runs in the dfverify console and test infra, never inside the
        // app, so there is no SynchronizationContext to deadlock against.
        EngineRuntime? engine = null;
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
            var entered = doc.ExecuteAsync(new EnterQuickMaskCommand(new ColorRgba(255, 0, 0, 255), 0.5f))
                .GetAwaiter()
                .GetResult();
            if (!entered.Succeeded)
                throw new InvalidOperationException($"{Id}: Quick Mask could not be entered: {entered.Failure?.Message}");
            var inQuickMask = new PaintTarget(null, PaintTargetKind.SelectionMask);
            var onLayer = new PaintTarget(doc.CurrentRevision.Root.Children[0].Id, PaintTargetKind.LayerPixels);

            Stroke(doc, inQuickMask); // warm-up
            Stroke(doc, onLayer);
            var differences = new double[_runs];
            var quickMaskTimes = new double[_runs];
            for (int i = 0; i < _runs; i++)
            {
                quickMaskTimes[i] = Stroke(doc, inQuickMask);
                differences[i] = quickMaskTimes[i] - Stroke(doc, onLayer);
            }
            Array.Sort(differences);
            Array.Sort(quickMaskTimes);
            double median = differences[differences.Length / 2];
            QuickMaskStrokeMs = quickMaskTimes[quickMaskTimes.Length / 2];
            Console.WriteLine(
                FormattableString.Invariant(
                    $"INFO {Id} median={median:F2}ms worst={differences[^1]:F2}ms quickMaskStroke={QuickMaskStrokeMs:F2}ms runs={_runs}"
                )
            );
            return new BenchSample(median, differences[^1], null, _runs) { Worst = differences[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private double Stroke(Document doc, PaintTarget target)
    {
        long begin = Stopwatch.GetTimestamp();
        using (var session = doc.BeginBrushStroke(Descriptor(target)))
        {
            foreach (var point in Path())
                session.Update(InteractiveInput.Stroke(new StrokePoint(point, 1f, PointerKind.Mouse, 0)));
            var result = session.CommitAsync().GetAwaiter().GetResult();
            if (!result.Succeeded)
                throw new InvalidOperationException($"{Id}: the stroke was refused: {result.Failure?.Message}");
        }
        double ms = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        doc.History.UndoAsync().GetAwaiter().GetResult();
        return ms;
    }

    private static BrushStrokeDescriptor Descriptor(PaintTarget target) =>
        new()
        {
            Tool = BrushToolKind.Brush,
            Target = target,
            Foreground = new ColorRgba(0, 0, 0, 255),
            Brush = new BrushParameters
            {
                DiameterPx = 300,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.1f,
            },
        };

    private PointD[] Path()
    {
        const int n = 41;
        double half = Math.Min(600.0, _width / 3.0);
        var points = new PointD[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / (n - 1);
            points[i] = new PointD((_width / 2.0) - half + (t * 2 * half), _height / 2.0);
        }
        return points;
    }
}
