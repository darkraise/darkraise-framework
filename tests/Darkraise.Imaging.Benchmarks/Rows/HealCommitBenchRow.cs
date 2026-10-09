using System.Diagnostics;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Benchmarks.Rows;

// v0.33's rows: what the healing brush's heal pass adds to a stroke's commit. The pass is internal, so each
// run times IInteractiveSession.CommitAsync for a healing-brush stroke and for a clone-stamp stroke over the
// same path and source on the same document, and reports the difference: both stamp the same dabs and
// composite the same tiles, so what is left is the heal. heal.commit is a 100 px brush over a 400 px
// stroke; heal.commit.worst is a 300 px brush corner to corner, which makes the heal's working rectangle the
// whole canvas. Every stroke is undone before the next, and the clock starts only once the stroke's own
// previews have gone quiet. Informational: nothing sets a figure for this yet.
//
// BUILD CONFIGURATION IS PART OF THE MEASUREMENT, as for panzoom.frame: see EngineBuildGuard.
public sealed class HealCommitBenchRow : BenchRow
{
    private readonly bool _worstCase;
    private readonly int _width;
    private readonly int _height;
    private readonly int _runs;
    private readonly bool _requireOptimizedEngine;
    private long _lastChange;

    public HealCommitBenchRow(
        bool worstCase = false,
        int width = 6000,
        int height = 4000,
        int runs = 5,
        bool requireOptimizedEngine = true
    )
    {
        _worstCase = worstCase;
        _width = width;
        _height = height;
        _runs = runs;
        _requireOptimizedEngine = requireOptimizedEngine;
    }

    public override string Id => _worstCase ? "heal.commit.worst" : "heal.commit";

    /// <summary>The most a heal commit allocated beyond the matching clone commit, over the runs.</summary>
    public long? HealAllocatedBytes { get; private set; }

    public override BenchSample Measure()
    {
        if (_requireOptimizedEngine)
            EngineBuildGuard.RequireOptimizedEngine("Healing Brush");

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
            doc.Changed += (_, _) => Volatile.Write(ref _lastChange, Stopwatch.GetTimestamp());
            var layer = doc.CurrentRevision.Root.Children[0].Id;

            Commit(doc, layer, BrushToolKind.HealingBrush, out _); // warm-up
            Commit(doc, layer, BrushToolKind.CloneStamp, out _);
            var differences = new double[_runs];
            long allocated = 0;
            for (int i = 0; i < _runs; i++)
            {
                double heal = Commit(doc, layer, BrushToolKind.HealingBrush, out long healBytes);
                double clone = Commit(doc, layer, BrushToolKind.CloneStamp, out long cloneBytes);
                differences[i] = heal - clone;
                allocated = Math.Max(allocated, healBytes - cloneBytes);
            }
            HealAllocatedBytes = allocated;
            Array.Sort(differences);
            double median = differences[differences.Length / 2];
            Console.WriteLine(
                FormattableString.Invariant(
                    $"INFO {Id} median={median:F2}ms worst={differences[^1]:F2}ms healAllocatedMB={allocated / 1048576.0:F1} runs={_runs}"
                )
            );
            return new BenchSample(median, differences[^1], null, _runs) { Worst = differences[^1] };
        }
        finally
        {
            engine?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private double Commit(Document doc, LayerId layer, BrushToolKind tool, out long allocatedBytes)
    {
        using var session = doc.BeginBrushStroke(Descriptor(layer, tool));
        foreach (var point in Path())
            session.Update(InteractiveInput.Stroke(new StrokePoint(point, 1f, PointerKind.Mouse, 0)));
        WaitForQuiet();

        long before = GC.GetTotalAllocatedBytes(precise: true);
        long begin = Stopwatch.GetTimestamp();
        var result = session.CommitAsync().GetAwaiter().GetResult();
        double ms = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        allocatedBytes = GC.GetTotalAllocatedBytes(precise: true) - before;
        if (!result.Succeeded)
            throw new InvalidOperationException($"{Id}: the {tool} stroke was refused: {result.Failure?.Message}");
        doc.History.UndoAsync().GetAwaiter().GetResult();
        return ms;
    }

    // The stroke's previews publish on their own lane after the updates return; 300 ms with no document
    // change means they are done, so the commit is timed alone.
    private void WaitForQuiet()
    {
        Volatile.Write(ref _lastChange, Stopwatch.GetTimestamp());
        long deadline = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 30;
        while (Stopwatch.GetElapsedTime(Volatile.Read(ref _lastChange)).TotalMilliseconds < 300)
        {
            if (Stopwatch.GetTimestamp() > deadline)
                throw new InvalidOperationException($"{Id}: the stroke's previews never went quiet.");
            Thread.Sleep(20);
        }
    }

    private BrushStrokeDescriptor Descriptor(LayerId layer, BrushToolKind tool) =>
        new()
        {
            Tool = tool,
            Target = new PaintTarget(layer, PaintTargetKind.LayerPixels),
            CloneOptions = new CloneOptions(
                new PointD(Path()[0].X, Path()[0].Y + (_worstCase ? 200 : 150)),
                null,
                Aligned: true,
                SampleAllLayers: true
            ),
            Brush = new BrushParameters
            {
                DiameterPx = _worstCase ? 300 : 100,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.1f,
            },
        };

    private PointD[] Path()
    {
        int n = _worstCase ? 400 : 41;
        var points = new PointD[n];
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / (n - 1);
            points[i] = _worstCase
                ? new PointD(160 + t * (_width - 320), 160 + t * (_height - 320))
                : new PointD(_width / 2.0 - 200 + t * 400, _height / 2.0);
        }
        return points;
    }
}
