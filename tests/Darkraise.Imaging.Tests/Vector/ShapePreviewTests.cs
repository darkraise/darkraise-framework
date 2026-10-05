using Darkraise.Imaging;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Vector;

/// <summary>
/// The live on-canvas preview a shape drag publishes (v0.14).
///
/// <para><b>What was there before, and why these tests could not have passed.</b>
/// <c>ShapeSessionBase.RenderPreview</c> allocated a canvas-sized surface, rasterized the shape into it,
/// adopted the written tiles, and handed the result to <c>InteractiveContext.PublishPreview</c> — whose
/// entire body unions a dirty rectangle and DISCARDS the surface it is given. Nothing read the field it
/// was stored in. So the whole path produced no pixels and a drag showed nothing until mouse-up, while
/// looking to a reader exactly like a working preview.</para>
///
/// <para><b>Why that is worse for a shape than for a brush.</b> A stroke appearing at mouse-up is
/// tolerable because the hand knows where it went. Dragging a rectangle out blind means not seeing the
/// size or position being chosen, which is most of what the gesture is for.</para>
///
/// <para>These assert on the COMPOSITE of the published revision rather than on any session internal,
/// so they describe what a person would see and stay true however the preview is produced.</para>
/// </summary>
public sealed class ShapePreviewTests
{
    private const int Canvas = 256;
    private static readonly ColorRgba Blue = new(40, 80, 220, 255);

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, CancellationToken ct) =>
        e.Documents.CreateAsync(
            new SizeI(Canvas, Canvas),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );

    private static ShapeCreateDescriptor RectDescriptor() =>
        new(ShapeKind.Rectangle, new SolidPaint(Blue), Stroke: null);

    /// <summary>
    /// The composite of the CURRENT revision at one point. The whole subject of this file is what the
    /// canvas shows mid-gesture, so nothing here reads a session field.
    /// </summary>
    private static ColorRgba SampleAt(Document doc, int x, int y)
    {
        var buffer = new byte[TileFormat.TileSize * TileFormat.TileSize * 4];
        new LayerCompositor(TileFormat.Bgra8).CompositeRootTile(
            doc.CurrentRevision,
            new TileIndex(0, 0),
            buffer
        );
        int i = ((y * TileFormat.TileSize) + x) * 4;
        return new ColorRgba(buffer[i + 2], buffer[i + 1], buffer[i], buffer[i + 3]);
    }

    private static bool IsBlue(ColorRgba c) => c.B > 150 && c.R < 120;

    [Fact]
    public async Task ADragStep_ShowsTheShapeOnTheCanvasBeforeAnythingIsCommitted()
    {
        await using var e = NewEngine();
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e, ct);

        Assert.False(IsBlue(SampleAt(doc, 100, 100)), "the fixture starts white");

        using var session = doc.BeginShapeCreate(RectDescriptor(), new PointD(20, 20));
        await session.DragToAsync(
            new PointD(200, 200),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );

        Assert.True(
            IsBlue(SampleAt(doc, 100, 100)),
            "the canvas does not show the shape mid-drag. A shape drag must publish a live preview: "
                + "before v0.14 the session rasterized one into a surface PublishPreview threw away, so "
                + "nothing reached the canvas until mouse-up"
        );
    }

    /// <summary>
    /// A preview is a VOLATILE publish: it reaches the canvas and never the undo stack. Otherwise a
    /// person would need one undo per drag step to take back one gesture.
    /// </summary>
    [Fact]
    public async Task DragSteps_DoNotGrowHistory()
    {
        await using var e = NewEngine();
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e, ct);
        int before = doc.History.Snapshot.Entries.Length;

        using var session = doc.BeginShapeCreate(RectDescriptor(), new PointD(20, 20));
        for (int i = 40; i <= 200; i += 20)
            await session.DragToAsync(
                new PointD(i, i),
                constrain: false,
                fromCenter: false,
                TestContext.Current.CancellationToken
            );

        Assert.Equal(before, doc.History.Snapshot.Entries.Length);

        await session.CommitAsync(ct);

        Assert.Equal(before + 1, doc.History.Snapshot.Entries.Length);
    }

    /// <summary>
    /// Every preview is built from the session BASELINE rather than from the previous preview, so the
    /// shape follows the pointer instead of accumulating one layer per drag step.
    /// </summary>
    [Fact]
    public async Task PreviewsDoNotCompound_OneLayerLandsHoweverManyStepsThereWere()
    {
        await using var e = NewEngine();
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e, ct);
        int before = doc.CurrentRevision.Root.Children.Length;

        using var session = doc.BeginShapeCreate(RectDescriptor(), new PointD(20, 20));
        for (int i = 40; i <= 200; i += 20)
            await session.DragToAsync(
                new PointD(i, i),
                constrain: false,
                fromCenter: false,
                TestContext.Current.CancellationToken
            );

        Assert.Equal(before + 1, doc.CurrentRevision.Root.Children.Length);

        await session.CommitAsync(ct);

        Assert.Equal(before + 1, doc.CurrentRevision.Root.Children.Length);
    }

    /// <summary>
    /// Shrinking the drag must take the preview back with it. A preview built on its predecessor would
    /// leave the larger shape behind, which is the compounding failure stated positively.
    /// </summary>
    [Fact]
    public async Task ShrinkingTheDrag_TakesThePreviewBackWithIt()
    {
        await using var e = NewEngine();
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e, ct);

        using var session = doc.BeginShapeCreate(RectDescriptor(), new PointD(20, 20));
        await session.DragToAsync(
            new PointD(200, 200),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );
        Assert.True(IsBlue(SampleAt(doc, 150, 150)));

        await session.DragToAsync(
            new PointD(60, 60),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );

        Assert.False(
            IsBlue(SampleAt(doc, 150, 150)),
            "the point is outside the smaller rectangle and must have gone back to white"
        );
        Assert.True(IsBlue(SampleAt(doc, 40, 40)), "the smaller rectangle is still drawn");
    }

    [Fact]
    public async Task Cancel_LeavesNoPreviewOnTheCanvas()
    {
        await using var e = NewEngine();
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e, ct);
        int before = doc.History.Snapshot.Entries.Length;

        using (var session = doc.BeginShapeCreate(RectDescriptor(), new PointD(20, 20)))
        {
            await session.DragToAsync(
                new PointD(200, 200),
                constrain: false,
                fromCenter: false,
                TestContext.Current.CancellationToken
            );
            Assert.True(IsBlue(SampleAt(doc, 100, 100)));
            session.Cancel();
        }

        Assert.False(IsBlue(SampleAt(doc, 100, 100)));
        Assert.Equal(before, doc.History.Snapshot.Entries.Length);
    }

    /// <summary>
    /// A degenerate drag — a click with no movement — draws nothing. Pinned alongside the previews
    /// because the preview path is the first thing that would show one.
    /// </summary>
    [Fact]
    public async Task ADegenerateDrag_PreviewsNothing()
    {
        await using var e = NewEngine();
        var ct = TestContext.Current.CancellationToken;
        var doc = await NewDoc(e, ct);

        using var session = doc.BeginShapeCreate(RectDescriptor(), new PointD(20, 20));
        await session.DragToAsync(
            new PointD(20, 20),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );

        Assert.False(IsBlue(SampleAt(doc, 20, 20)));
    }
}
