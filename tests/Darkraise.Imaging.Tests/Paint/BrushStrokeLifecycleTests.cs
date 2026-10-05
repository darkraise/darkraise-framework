using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

public sealed class BrushStrokeLifecycleTests
{
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Bounds every wait on the session so a wedged drain fails the test by name instead of hanging the
    // run.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static BrushStrokeDescriptor Brush(Document doc) =>
        new()
        {
            Tool = BrushToolKind.Brush,
            Target = new PaintTarget(
                doc.CurrentRevision.Root.Children[0].Id,
                PaintTargetKind.LayerPixels
            ),
            Foreground = Black,
            Brush = new BrushParameters
            {
                DiameterPx = 30,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
            },
        };

    private static void Points(IInteractiveSession s, params (double X, double Y)[] points)
    {
        foreach (var (x, y) in points)
            s.Update(
                InteractiveInput.Stroke(new StrokePoint(new PointD(x, y), 1f, PointerKind.Mouse, 0))
            );
    }

    private static List<RectI> Record(Document doc)
    {
        var regions = new List<RectI>();
        doc.Changed += (_, a) =>
        {
            lock (regions)
                regions.Add(a.DirtyRegion);
        };
        return regions;
    }

    private static RectI Canvas(Document doc) =>
        new(0, 0, doc.CurrentRevision.CanvasSize.Width, doc.CurrentRevision.CanvasSize.Height);

    [Fact]
    public async Task Cancel_RestoresTheBaseline_AnnouncesTheWholeCanvas_AndKeepsItsReferences()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;
        var regions = Record(doc);

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            Points(s, (40, 40), (200, 60), (400, 300));
            await ((InteractiveSession)s).WaitForIdleForTests().WaitAsync(Bound, Ct);
            s.Cancel();
        }

        Assert.Same(baseline, doc.CurrentRevision);
        Assert.Equal(before, baseline.RefCount);
        lock (regions)
            Assert.Equal(Canvas(doc), regions[^1]);
    }

    [Fact]
    public async Task Commit_LeavesTheBaselineWhereHistoryPutsIt()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            Points(s, (40, 40), (200, 60), (400, 300));
            Assert.True((await s.CommitAsync(Ct).WaitAsync(Bound, Ct)).Succeeded);
        }

        Assert.Equal(before - 1, baseline.RefCount);
    }

    [Fact]
    public async Task ACancelledCommit_RestoresAndAnnouncesTheBaseline()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        using var s = doc.BeginBrushStroke(Brush(doc));
        Points(s, (40, 40), (200, 60), (400, 300));
        await ((InteractiveSession)s).WaitForIdleForTests().WaitAsync(Bound, Ct);
        var regions = Record(doc);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            s.CommitAsync(cancelled.Token).WaitAsync(Bound, Ct)
        );

        Assert.Same(baseline, doc.CurrentRevision);
        lock (regions)
            Assert.Equal(Canvas(doc), regions[^1]);
    }

    // Through the develop composite a stroke's pixels are not visible, and a clone stroke's source
    // compositor renders the layer tree rather than the develop pipeline.
    [Fact]
    public async Task AStroke_IsRefusedWhileTheDocumentIsInDevelop()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        await using var develop = await doc.BeginDevelopAsync(Ct);

        Assert.Throws<NotSupportedException>(() => doc.BeginBrushStroke(Brush(doc)));
    }
}
