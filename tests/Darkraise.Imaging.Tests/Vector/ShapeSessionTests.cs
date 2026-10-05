using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Vector;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Vector;

// FR-TXT-06/07 shape create/edit sessions + SetShapeContentCommand (doc 07 §Shape model, §On-canvas
// editing). Mirrors the text-edit session test surface: geometry from a drag, one-command commit, degenerate
// discard, edit round-trip, typed rejection, cancel-restore, lock/kind guards at begin, and pool balance.
public sealed class ShapeSessionTests
{
    private static readonly ColorRgba Black = new(0, 0, 0, 255);
    private static readonly ColorRgba Blue = new(40, 80, 220, 255);
    private static readonly ColorRgba Red = new(220, 40, 40, 255);

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, CancellationToken ct) =>
        e.Documents.CreateAsync(
            new SizeI(300, 300),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            ct
        );

    private static ShapeCreateDescriptor RectDescriptor() =>
        new(ShapeKind.Rectangle, new SolidPaint(Blue), Stroke: null);

    private static async Task<LayerId> AddRect(
        Document doc,
        PointD anchor,
        PointD drag,
        CancellationToken ct
    )
    {
        using var s = doc.BeginShapeCreate(RectDescriptor(), anchor);
        await s.DragToAsync(drag, constrain: false, fromCenter: false, ct);
        await s.CommitAsync(ct);
        return doc.CurrentRevision.Root.Children[^1].Id;
    }

    // Brief's Step-1 test, adapted per the controller amendment: the anchor moves to BeginShapeCreate, and
    // the arrowhead rides on the descriptor's EndCap (a Line-only option) rather than being conjured from a
    // Stroke that has no arrowhead field.
    [Fact]
    public async Task LineDrag_WithArrowhead_ProducesOneParametricShapeLayer()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = doc.BeginShapeCreate(
            new ShapeCreateDescriptor(
                ShapeKind.Line,
                Fill: null,
                Stroke: new ShapeStroke(new SolidPaint(Black), 4, StrokeAlignment.Center, [], 0),
                EndCap: new ArrowheadSpec(ArrowheadKind.Triangle, 4, 3)
            ),
            new PointD(50, 50)
        );
        await s.DragToAsync(
            new PointD(250, 250),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );
        await s.CommitAsync(TestContext.Current.CancellationToken);

        var layer = Assert.IsType<ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);
        var line = Assert.IsType<LineGeometry>(layer.Content.Geometry);
        Assert.Equal(ArrowheadKind.Triangle, line.EndCap.Kind); // set from the descriptor options
        Assert.Equal(2, doc.CurrentRevision.Root.Children.Length); // background + the one shape layer
    }

    [Fact]
    public async Task RectangleDrag_ProducesExactBounds()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = doc.BeginShapeCreate(RectDescriptor(), new PointD(50, 50));
        await s.DragToAsync(
            new PointD(150, 120),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );
        await s.CommitAsync(TestContext.Current.CancellationToken);

        var layer = Assert.IsType<ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);
        var rect = Assert.IsType<RectangleGeometry>(layer.Content.Geometry);
        Assert.Equal(new RectD(50, 50, 100, 70), rect.Rect);
        Assert.Equal(0, rect.CornerRadius); // create never rounds; the corner-radius edit does
    }

    [Fact]
    public async Task EllipseDrag_Constrained_ProducesSquareBounds()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = doc.BeginShapeCreate(
            new ShapeCreateDescriptor(ShapeKind.Ellipse, new SolidPaint(Blue), Stroke: null),
            new PointD(50, 50)
        );
        await s.DragToAsync(
            new PointD(150, 120),
            constrain: true,
            fromCenter: false,
            TestContext.Current.CancellationToken
        ); // circle: side = larger delta

        await s.CommitAsync(TestContext.Current.CancellationToken);
        var layer = Assert.IsType<ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);
        var ellipse = Assert.IsType<EllipseGeometry>(layer.Content.Geometry);
        Assert.Equal(new RectD(50, 50, 100, 100), ellipse.Rect);
    }

    [Fact]
    public async Task RectangleDrag_FromCenter_ProducesExactBounds()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        using var s = doc.BeginShapeCreate(RectDescriptor(), new PointD(100, 100));
        await s.DragToAsync(
            new PointD(150, 130),
            constrain: false,
            fromCenter: true,
            TestContext.Current.CancellationToken
        ); // anchor is the center

        await s.CommitAsync(TestContext.Current.CancellationToken);
        var layer = Assert.IsType<ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);
        var rect = Assert.IsType<RectangleGeometry>(layer.Content.Geometry);
        Assert.Equal(new RectD(50, 70, 100, 60), rect.Rect);
    }

    [Fact]
    public async Task LineDrag_Constrained_SnapsDirectionToNearest45Degrees()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var anchor = new PointD(50, 50);
        using var s = doc.BeginShapeCreate(
            new ShapeCreateDescriptor(
                ShapeKind.Line,
                Fill: null,
                Stroke: new ShapeStroke(new SolidPaint(Black), 4, StrokeAlignment.Center, [], 0)
            ),
            anchor
        );
        // Raw drag delta (3, 4): a 3-4-5 triangle at 53.13°, closer to 45° than to 0°/90°, so it snaps to
        // exactly 45° while preserving the drag length (5).
        await s.DragToAsync(
            new PointD(53, 54),
            constrain: true,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );
        await s.CommitAsync(TestContext.Current.CancellationToken);

        var layer = Assert.IsType<ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);
        var line = Assert.IsType<LineGeometry>(layer.Content.Geometry);
        Assert.Equal(anchor, line.Start);
        double expectedDelta = 5.0 / Math.Sqrt(2); // length 5, split evenly at exactly 45°
        Assert.Equal(anchor.X + expectedDelta, line.End.X, precision: 9);
        Assert.Equal(anchor.Y + expectedDelta, line.End.Y, precision: 9);
    }

    [Fact]
    public async Task LineDrag_FromCenter_GrowsSymmetricallyAboutAnchor()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var anchor = new PointD(100, 100);
        using var s = doc.BeginShapeCreate(
            new ShapeCreateDescriptor(
                ShapeKind.Line,
                Fill: null,
                Stroke: new ShapeStroke(new SolidPaint(Black), 4, StrokeAlignment.Center, [], 0)
            ),
            anchor
        );
        await s.DragToAsync(
            new PointD(140, 130),
            constrain: false,
            fromCenter: true,
            TestContext.Current.CancellationToken
        ); // delta (40, 30)
        await s.CommitAsync(TestContext.Current.CancellationToken);

        var layer = Assert.IsType<ShapeLayer>(doc.CurrentRevision.Root.Children[^1]);
        var line = Assert.IsType<LineGeometry>(layer.Content.Geometry);
        Assert.Equal(new PointD(60, 70), line.Start); // anchor - (dx, dy)
        Assert.Equal(new PointD(140, 130), line.End); // anchor + (dx, dy)
    }

    [Fact]
    public async Task DegenerateRectDrag_DiscardsLayer()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        using var s = doc.BeginShapeCreate(RectDescriptor(), new PointD(50, 50));
        await s.DragToAsync(
            new PointD(50, 50),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        ); // zero area

        var result = await s.CommitAsync(TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded); // degenerate commit is a successful no-op
        Assert.Same(before, doc.CurrentRevision); // nothing published
        Assert.Single(doc.CurrentRevision.Root.Children); // only the background raster
    }

    [Fact]
    public async Task DegenerateLineDrag_DiscardsLayer()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        using var s = doc.BeginShapeCreate(
            new ShapeCreateDescriptor(
                ShapeKind.Line,
                Fill: null,
                Stroke: new ShapeStroke(new SolidPaint(Black), 4, StrokeAlignment.Center, [], 0)
            ),
            new PointD(80, 80)
        );
        await s.DragToAsync(
            new PointD(80, 80),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        ); // zero length

        await s.CommitAsync(TestContext.Current.CancellationToken);
        Assert.Same(before, doc.CurrentRevision);
        Assert.Single(doc.CurrentRevision.Root.Children);
    }

    [Fact]
    public async Task CornerRadiusEdit_RoundTrips_InCommittedContent()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddRect(
            doc,
            new PointD(20, 20),
            new PointD(220, 160),
            TestContext.Current.CancellationToken
        );
        int entriesAfterAdd = doc.History.Snapshot.Entries.Length;

        using (var s = doc.BeginShapeEdit(id))
        {
            await s.SetCornerRadiusAsync(20, TestContext.Current.CancellationToken);
            await s.CommitAsync(TestContext.Current.CancellationToken);
        }

        var layer = (ShapeLayer)doc.CurrentRevision.FindLayer(id)!;
        var rect = Assert.IsType<RectangleGeometry>(layer.Content.Geometry);
        Assert.Equal(20, rect.CornerRadius);
        // The HISTORY log, not the revision id. Both counted the same thing until v0.14, when shape
        // sessions began publishing live previews: a preview IS a revision — it just never enters
        // history — so the id now advances during a gesture while the entry count does not. The intent
        // this line always had was "one gesture, one undo step", and that is what it now measures.
        Assert.Equal(entriesAfterAdd + 1, doc.History.Snapshot.Entries.Length);
    }

    [Fact]
    public async Task SetShapeContentCommand_ReplacesContent_AndRejectsNonShape()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddRect(
            doc,
            new PointD(10, 10),
            new PointD(110, 90),
            TestContext.Current.CancellationToken
        );

        var replacement = new ShapeContent(
            new EllipseGeometry(new RectD(0, 0, 50, 50)),
            new SolidPaint(Red),
            Stroke: null,
            Matrix3x2D.Identity
        );
        var ok = await doc.ExecuteAsync(
            new SetShapeContentCommand(id, replacement),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.True(ok.Succeeded);
        Assert.IsType<EllipseGeometry>(
            ((ShapeLayer)doc.CurrentRevision.FindLayer(id)!).Content.Geometry
        );

        var background = doc.CurrentRevision.Root.Children[0].Id;
        var bad = await doc.ExecuteAsync(
            new SetShapeContentCommand(background, replacement),
            null,
            TestContext.Current.CancellationToken
        );
        Assert.False(bad.Succeeded);
        Assert.Equal(nameof(LayerOperationError.NotAShape), bad.Failure!.Code);
    }

    [Fact]
    public async Task Cancel_RestoresPreSessionRevision()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        var s = doc.BeginShapeCreate(RectDescriptor(), new PointD(50, 50));
        await s.DragToAsync(
            new PointD(150, 120),
            constrain: false,
            fromCenter: false,
            TestContext.Current.CancellationToken
        );
        s.Cancel();

        Assert.Same(before, doc.CurrentRevision);

        // The document is still functional after a cancelled session (no refcount corruption).
        var id = await AddRect(
            doc,
            new PointD(10, 10),
            new PointD(60, 60),
            TestContext.Current.CancellationToken
        );
        Assert.IsType<ShapeLayer>(doc.CurrentRevision.FindLayer(id));
    }

    [Fact]
    public async Task BeginShapeEdit_NonShapeLayer_Throws()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var background = doc.CurrentRevision.Root.Children[0].Id;
        var ex = Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginShapeEdit(background)
        );
        Assert.Equal(LayerOperationError.NotAShape, ex.Reason);
    }

    // A nonexistent id must surface as UnknownLayer, the same code the command path
    // (ShapeTarget.Require -> ctx.RequireLayer) reports — not NotAShape, which implies a resolved layer of
    // the wrong kind.
    [Fact]
    public async Task BeginShapeEdit_UnknownLayerId_ThrowsUnknownLayer()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var ex = Assert.Throws<InvalidLayerOperationException>(() =>
            doc.BeginShapeEdit(new LayerId(9999))
        );
        Assert.Equal(LayerOperationError.UnknownLayer, ex.Reason);
    }

    [Fact]
    public async Task BeginShapeEdit_LockedLayer_Throws()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var id = await AddRect(
            doc,
            new PointD(10, 10),
            new PointD(110, 90),
            TestContext.Current.CancellationToken
        );
        await doc.ExecuteAsync(
            new SetLayerPropertiesCommand(id, new LayerPropertyChanges(Locks: LayerLocks.Pixels)),
            null,
            TestContext.Current.CancellationToken
        );

        Assert.Throws<LayerLockedException>(() => doc.BeginShapeEdit(id));
    }

    [Fact]
    public async Task BeginShapeCreate_PinsBaseline_ReleasedExactlyOnce()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        var before = doc.CurrentRevision;
        var beforeRc = before.RefCount;
        using (var s = doc.BeginShapeCreate(RectDescriptor(), new PointD(50, 50)))
        {
            Assert.Equal(beforeRc + 1, before.RefCount); // publishing ref + session pin
            await s.DragToAsync(
                new PointD(150, 120),
                constrain: false,
                fromCenter: false,
                TestContext.Current.CancellationToken
            );
            var res = await s.CommitAsync(TestContext.Current.CancellationToken);
            Assert.True(res.Succeeded);
        }

        // Pin released exactly once — the document is still functional (no leak, no use-after-free).
        var id = await AddRect(
            doc,
            new PointD(10, 10),
            new PointD(60, 60),
            TestContext.Current.CancellationToken
        );
        Assert.IsType<ShapeLayer>(doc.CurrentRevision.FindLayer(id));
    }

    // The preview self-rasterizes into rented tiles; the whole session lifecycle must return every one to
    // the pool. Committing adds a parametric ShapeLayer (no tiles of its own), so after close the pool is
    // back at baseline iff the preview surface and the pin released exactly once.
    [Fact]
    public async Task PoolBalance_CreateSession_ReturnsToBaselineOnClose()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, TestContext.Current.CancellationToken);
        long baseline = e.Store.Pool.ResidentBytes;
        using (
            var s = doc.BeginShapeCreate(
                new ShapeCreateDescriptor(
                    ShapeKind.Rectangle,
                    new SolidPaint(Blue),
                    new ShapeStroke(new SolidPaint(Black), 6, StrokeAlignment.Center, [], 0)
                ),
                new PointD(40, 40)
            )
        )
        {
            await s.DragToAsync(
                new PointD(200, 160),
                constrain: false,
                fromCenter: false,
                TestContext.Current.CancellationToken
            ); // rents preview tiles
            await s.CommitAsync(TestContext.Current.CancellationToken);
        }

        // Close through the manager (unregisters the document) so the engine's own dispose does not
        // close it a second time.
        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(baseline, e.Store.Pool.ResidentBytes);
    }
}
