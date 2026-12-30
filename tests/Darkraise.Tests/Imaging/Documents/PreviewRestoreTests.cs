using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Vector;
using Xunit;
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class PreviewRestoreTests
{
    private static readonly ColorRgba Blue = new(40, 80, 220, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(new SizeI(400, 300), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    private static RectI Canvas(Document doc)
    {
        var s = doc.CurrentRevision.CanvasSize;
        return new RectI(0, 0, s.Width, s.Height);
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

    private static RectI Last(List<RectI> regions)
    {
        lock (regions)
            return regions[^1];
    }

    private static ShapeCreateDescriptor Rect() => new(ShapeKind.Rectangle, new SolidPaint(Blue), Stroke: null);

    private static GradientSpec BlackToBlack =>
        new([new ColorStop(0f, new ColorRgba(0, 0, 0, 255), 0.5f), new ColorStop(1f, new ColorRgba(0, 0, 0, 255), 0.5f)], []);

    // Before the gesture the baseline carries the chain's publishing reference and history's anchor.
    // After a commit it carries the anchor alone — one fewer, never the same.
    [Fact]
    public async Task ShapeCommit_LeavesTheBaselineWhereHistoryPutsIt()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;

        using (var s = doc.BeginShapeCreate(Rect(), new PointD(50, 50)))
        {
            await s.DragToAsync(new PointD(150, 120), constrain: false, fromCenter: false, Ct);
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(before - 1, baseline.RefCount);
    }

    [Fact]
    public async Task ShapeCancel_LeavesTheBaselineReferenceUnchanged()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;

        using (var s = doc.BeginShapeCreate(Rect(), new PointD(50, 50)))
        {
            await s.DragToAsync(new PointD(150, 120), constrain: false, fromCenter: false, Ct);
            s.Cancel();
        }

        Assert.Same(baseline, doc.CurrentRevision);
        Assert.Equal(before, baseline.RefCount);
    }

    [Fact]
    public async Task GradientCommitAndCancel_LeaveTheBaselineReferenceWhereHistoryPutsIt()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var layer = doc.CurrentRevision.Root.Children[0].Id;
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;

        using (var g = doc.BeginGradient(layer, BlackToBlack, GradientShape.Linear, false, false, 1f))
        {
            await g.DragToAsync(new PointD(10, 10), new PointD(300, 200), Ct);
            g.Cancel();
        }
        Assert.Equal(before, baseline.RefCount);

        using (var g = doc.BeginGradient(layer, BlackToBlack, GradientShape.Linear, false, false, 1f))
        {
            await g.DragToAsync(new PointD(10, 10), new PointD(300, 200), Ct);
            Assert.True((await g.CommitAsync(Ct)).Succeeded);
        }
        Assert.Equal(before - 1, baseline.RefCount);
    }

    // The repaint is scheduled from the event's region. An empty region repaints nothing a preview may
    // have covered, so the restore announces the whole canvas.
    [Fact]
    public async Task ShapeCancel_AnnouncesTheWholeCanvas()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var regions = Record(doc);

        using (var s = doc.BeginShapeCreate(Rect(), new PointD(50, 50)))
        {
            await s.DragToAsync(new PointD(150, 120), constrain: false, fromCenter: false, Ct);
            s.Cancel();
        }

        Assert.Equal(Canvas(doc), Last(regions));
    }

    [Fact]
    public async Task MoveCancel_AnnouncesTheWholeCanvas()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var layer = doc.CurrentRevision.Root.Children[0].Id;
        var regions = Record(doc);

        using (var m = doc.BeginMove(new MoveDescriptor { Targets = ImmutableArray.Create(layer) }))
        {
            m.Update(InteractiveInput.MoveDelta(new PointI(10, 0)));
            m.Cancel();
        }

        Assert.Equal(Canvas(doc), Last(regions));
    }

    // A committed revision is held by the chain and by history's anchor; a volatile preview only by the
    // chain. So a current revision with a single reference, once everything has settled, is a preview
    // that landed over the commit.
    [Fact]
    public async Task APreviewStartedAsCommitBegins_NeverLandsAfterTheCommit()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using var s = doc.BeginShapeCreate(Rect(), new PointD(50, 50));
        var session = (PinnedPreviewSession)(object)s;
        Task<CommandResult>? commit = null;
        session.BeforePreviewStartForTests = () =>
        {
            session.BeforePreviewStartForTests = null;
            commit = Task.Run(() => s.CommitAsync(CancellationToken.None));
            // Registered under the session gate, the preview holds the commit off until this returns,
            // and the wait times out. Unregistered, the commit finishes inside it.
            SpinWait.SpinUntil(() => commit.IsCompleted, 500);
        };

        var preview = s.DragToAsync(new PointD(150, 120), false, false, CancellationToken.None);
        var result = await commit!;
        await preview; // let a stray preview land, if one was going to

        Assert.True(result.Succeeded);
        Assert.Equal(2, doc.CurrentRevision.RefCount);
    }

    [Fact]
    public async Task APreviewStartedAsCancelBegins_NeverLandsAfterTheRestore()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        using var s = doc.BeginShapeCreate(Rect(), new PointD(50, 50));
        var session = (PinnedPreviewSession)(object)s;
        Task? cancel = null;
        session.BeforePreviewStartForTests = () =>
        {
            session.BeforePreviewStartForTests = null;
            cancel = Task.Run(s.Cancel, Ct);
            SpinWait.SpinUntil(() => cancel.IsCompleted, 500);
        };

        var preview = s.DragToAsync(new PointD(150, 120), false, false, CancellationToken.None);
        await cancel!;
        await preview;

        Assert.Same(baseline, doc.CurrentRevision);
    }

    // Nothing is published when the command is refused or cancelled, but the canvas is still showing the
    // last preview. The restore is what puts the baseline back on screen, so it has to announce. Once the
    // session is disposed the baseline holds exactly the references it held before the gesture; one more
    // would keep that revision's tiles resident until the document closes.
    [Fact]
    public async Task ACancelledCommit_RestoresAndAnnouncesTheBaseline()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;
        var s = doc.BeginShapeCreate(Rect(), new PointD(50, 50));
        await s.DragToAsync(new PointD(150, 120), false, false, Ct);
        var regions = Record(doc);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.CommitAsync(cancelled.Token));
        s.Dispose();

        Assert.Same(baseline, doc.CurrentRevision);
        Assert.Equal(Canvas(doc), Last(regions));
        Assert.Equal(before, baseline.RefCount);
    }

    // The restore has no document to work on then, and must not put its own failure in the place of the cancel.
    [Theory]
    [InlineData("move")]
    [InlineData("transform")]
    public async Task ACancelledCommit_OfADocumentThatClosed_StillEndsAsCancelled(string gesture)
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        LayerId id = doc.CurrentRevision.Root.Children[0].Id;
        IInteractiveSession s =
            gesture == "move"
                ? doc.BeginMove(new MoveDescriptor { Targets = [id] })
                : doc.BeginTransform(new TransformDescriptor { Target = TransformTarget.Layers([id]) });
        await e.Documents.CloseAsync(doc.Id);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.CommitAsync(cancelled.Token));
    }
}
