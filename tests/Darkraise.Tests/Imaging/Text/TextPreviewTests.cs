using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Text;
using Xunit;

namespace Darkraise.Imaging.Tests.Text;

public sealed class TextPreviewTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e) =>
        e.Documents.CreateAsync(new SizeI(400, 200), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.Transparent, Ct);

    private static TextStyle Style(double sizePt) =>
        new()
        {
            FontFamily = "Segoe UI",
            Weight = new FontWeight(400),
            Style = FontStyle.Normal,
            SizePt = sizePt,
            Color = new ColorRgba(0, 0, 0, 255),
            Alignment = TextAlignment.Left,
        };

    private static ITextEditSession NewText(Document doc) =>
        doc.BeginTextEdit(TextEditDescriptor.NewPointText(new PointD(10, 40), Style(24)));

    private static Task Settled(ITextEditSession s) => ((PinnedPreviewSession)(object)s).PreviewsSettledForTests();

    private static TextLayer? TopText(Document doc) => doc.CurrentRevision.Root.Children[^1] as TextLayer;

    [Fact]
    public async Task TypedText_IsOnTheCanvasBeforeItCommits()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using var s = NewText(doc);

        s.InsertText("hello");
        await Settled(s);

        Assert.Equal("hello", TopText(doc)?.Content.Text);
        Assert.False(doc.History.CanUndo); // a preview, not an early commit
        Assert.True((await s.CommitAsync(Ct)).Succeeded);
    }

    [Fact]
    public async Task Cancel_RemovesThePreviewLayer_AndKeepsTheBaselineReferences()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;

        using (var s = NewText(doc))
        {
            s.InsertText("hello");
            await Settled(s);
            s.Cancel();
        }

        Assert.Same(baseline, doc.CurrentRevision);
        Assert.Equal(before, baseline.RefCount);
    }

    [Fact]
    public async Task Commit_IsOneLayerAndOneUndoStep()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        int before = baseline.RefCount;
        int layersBefore = baseline.Root.Children.Length;

        using (var s = NewText(doc))
        {
            s.InsertText("hel");
            s.InsertText("lo"); // a preview may still be in flight when the commit starts
            Assert.True((await s.CommitAsync(Ct)).Succeeded);
        }

        Assert.Equal(layersBefore + 1, doc.CurrentRevision.Root.Children.Length);
        Assert.Equal(2, doc.CurrentRevision.RefCount); // chain + history anchor: not a volatile preview
        Assert.Equal(before - 1, baseline.RefCount);

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Same(baseline, doc.CurrentRevision);
    }

    [Fact]
    public async Task EditingAnExistingLayer_ReplacesItsTextLive()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using (var first = NewText(doc))
        {
            first.InsertText("old");
            await first.CommitAsync(Ct);
        }
        var id = doc.CurrentRevision.Root.Children[^1].Id;
        int layers = doc.CurrentRevision.Root.Children.Length;

        using var s = doc.BeginTextEdit(TextEditDescriptor.ForLayer(id));
        s.SelectAll();
        s.InsertText("new");
        await Settled(s);

        Assert.Equal(layers, doc.CurrentRevision.Root.Children.Length);
        Assert.Equal("new", TopText(doc)?.Content.Text);
        s.Cancel();
        Assert.Equal("old", TopText(doc)?.Content.Text);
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

    // Text reaches the shared restore through its own latest-wins drain, so its cancel and its failed
    // commit are checked here as well as through the shape session.
    [Fact]
    public async Task Cancel_AnnouncesTheWholeCanvas()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var regions = Record(doc);

        using (var s = NewText(doc))
        {
            s.InsertText("hello");
            s.Cancel();
        }

        lock (regions)
            Assert.Equal(new RectI(0, 0, 400, 200), regions[^1]);
    }

    [Fact]
    public async Task ACommitCancelledByItsToken_RestoresAndAnnouncesTheBaseline()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        using var s = NewText(doc);
        s.InsertText("hello");
        await Settled(s);
        var regions = Record(doc);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.CommitAsync(cancelled.Token));

        Assert.Same(baseline, doc.CurrentRevision);
        lock (regions)
            Assert.Equal(new RectI(0, 0, 400, 200), regions[^1]);
    }

    [Fact]
    public async Task AKeystrokePreview_MarksItsInk_NotTheWholeCanvas()
    {
        await using var e = NewEngine();
        var doc = await e.Documents.CreateAsync(
            new SizeI(2000, 1000),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        var regions = new List<RectI>();
        doc.Changed += (_, a) =>
        {
            lock (regions)
                regions.Add(a.DirtyRegion);
        };
        using var s = NewText(doc);

        s.InsertText("hi");
        await Settled(s);

        RectI last;
        lock (regions)
            last = regions[^1];
        Assert.False(last.IsEmpty);
        Assert.True(last.Width < 2000 && last.Height < 1000, $"the preview marked {last}");
    }

    // The first preview of an existing layer replaces glyphs no earlier preview drew, so its region must
    // include them. The text is long enough to reach a second 256-px tile the new, empty layout does not.
    // The region assertion is the deterministic one: an earlier preview's carried region can happen to
    // cover the old glyphs, so the pixel comparison alone passes whether or not the rule holds.
    [Fact]
    public async Task DeletingAllOfAnExistingLayersText_LeavesNoOldGlyphCached()
    {
        await using var e = NewEngine();
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        using (var first = NewText(doc))
        {
            first.InsertText("WWWWWWWWWWWWWWWWWWWWWWWW");
            await first.CommitAsync(Ct);
        }
        var id = doc.CurrentRevision.Root.Children[^1].Id;
        using (var pin = doc.PinForComposite()) // cache the committed glyphs in the shared compositor
        using (doc.Composite.ReadCompositeRegion(pin.Revision, pin.Stamp, new RectI(0, 0, 1024, 256), ct: Ct)) { }

        using var s = doc.BeginTextEdit(TextEditDescriptor.ForLayer(id));
        s.SelectAll();
        s.DeleteBackward();
        await Settled(s);

        var session = (TextEditSession)s;
        var committedInk = session.CommittedInkForTests;
        Assert.True(committedInk.Right > 256, $"the committed text should reach a second tile: {committedInk}");
        var region = session.LastPreviewRegionForTests;
        Assert.NotNull(region);
        Assert.Equal(committedInk, RectI.Intersect(region!.Value, committedInk));

        using var now = doc.PinForComposite();
        using var served = doc.Composite.ReadCompositeRegion(now.Revision, now.Stamp, new RectI(0, 0, 1024, 256), ct: Ct);
        using var truthCompositor = new Darkraise.Imaging.Compositing.Compositor(
            new Darkraise.Imaging.Compositing.LayerTreeCompositeProvider(global::Darkraise.Imaging.Testing.TestEngines.Text),
            e.Store
        );
        var truthSampler = new Darkraise.Imaging.Compositing.CompositeSampler(
            truthCompositor,
            global::Darkraise.Imaging.Testing.TestEngines.Text
        );
        using var truth = truthSampler.ReadCompositeRegion(
            now.Revision,
            truthSampler.TakeStamp(),
            new RectI(0, 0, 1024, 256),
            ct: Ct
        );
        Assert.True(served.Pixels.SequenceEqual(truth.Pixels), "old glyphs are still cached");
    }

    [Fact]
    public async Task SelectedText_IsTheTextBetweenTheAnchorAndTheCaret()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using var s = NewText(doc);

        s.InsertText("hello");
        Assert.Equal(string.Empty, s.SelectedText);

        s.MoveCaret(CaretMove.DocStart, extend: true);
        Assert.Equal("hello", s.SelectedText);

        s.SelectAll();
        Assert.Equal("hello", s.SelectedText);
        Assert.True((await s.CommitAsync(Ct)).Succeeded);
    }
}
