using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Paint;

// Fills one tile of the bottom layer with a byte value, marking exactly that tile dirty.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(
            root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset))
        );
    }
}

public sealed class BrushPreviewSessionTests
{
    private static readonly ColorRgba Black = new(0, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Bounds every wait on the session so a wedged drain fails the test by name instead of hanging the
    // run.
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDoc(EngineRuntime e, int size = 1024) =>
        e.Documents.CreateAsync(
            new SizeI(size, size),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

    private static LayerId Layer(Document doc) => doc.CurrentRevision.Root.Children[0].Id;

    private static BrushStrokeDescriptor Brush(Document doc) =>
        new()
        {
            Tool = BrushToolKind.Brush,
            Target = new PaintTarget(Layer(doc), PaintTargetKind.LayerPixels),
            Foreground = Black,
            Brush = new BrushParameters
            {
                DiameterPx = 40,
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

    private static Task Idle(IInteractiveSession s) =>
        ((InteractiveSession)s).WaitForIdleForTests().WaitAsync(Bound, Ct);

    private static byte BlueAt(Document doc, int x, int y)
    {
        var surface = ((RasterLayer)doc.CurrentRevision.FindLayer(Layer(doc))!).Surface;
        using var lease = surface.ReadTile(new TileIndex(x >> 8, y >> 8));
        return lease.Pixels[(((y & 255) << 8) | (x & 255)) * 4];
    }

    [Fact]
    public async Task AStroke_IsOnTheCanvasBeforeItCommits()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using var s = doc.BeginBrushStroke(Brush(doc));

        Points(s, (100, 100), (300, 100), (500, 100), (700, 100));
        await Idle(s);

        Assert.False(doc.History.CanUndo); // a preview, not an early commit
        Assert.True(BlueAt(doc, 300, 100) < 10, "the stroke is not on the canvas mid-gesture");
        Assert.True((await s.CommitAsync(Ct).WaitAsync(Bound, Ct)).Succeeded);
    }

    // However many previews a stroke published, it is one history step, and undoing it returns to the
    // revision the stroke began from.
    [Fact]
    public async Task AStrokeWithPreviews_IsOneUndoStepBackToItsBaseline()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            for (int i = 0; i < 4; i++)
            {
                Points(s, (100 + i * 150, 100), (175 + i * 150, 100));
                await Idle(s);
            }
            Assert.True((await s.CommitAsync(Ct).WaitAsync(Bound, Ct)).Succeeded);
        }

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Same(baseline, doc.CurrentRevision);
        Assert.False(doc.History.CanUndo);
    }

    // Preview tiles belong to the handler and to the volatile revisions that show them. After the commit
    // only the committed surface's painted tiles are resident — the pre-images are uniform white — and
    // after the close nothing is.
    [Fact]
    public async Task AStrokeWithManyPreviews_LeavesOnlyTheCommittedTilesResident()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        var doc = await NewDoc(e);
        Assert.Equal(0, pool.ResidentBytes);

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            for (int i = 0; i < 8; i++)
            {
                Points(s, (60 + i * 110, 60 + i * 110), (110 + i * 110, 110 + i * 110));
                await Idle(s);
            }
            Assert.True((await s.CommitAsync(Ct).WaitAsync(Bound, Ct)).Succeeded);
        }

        var surface = ((RasterLayer)doc.CurrentRevision.FindLayer(Layer(doc))!).Surface;
        int painted = 0;
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
            if (!surface.TryGetUniform(new TileIndex(tx, ty), out _))
                painted++;
        Assert.True(painted > 1);
        Assert.Equal(painted * (long)TileFormat.Bgra8.BytesPerTile, pool.ResidentBytes);

        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    [Fact]
    public async Task ACancelledStrokeWithPreviews_LeavesNothingResident()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        var doc = await NewDoc(e);

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            Points(s, (60, 60), (400, 400), (800, 800));
            await Idle(s);
            s.Cancel();
        }

        Assert.Equal(0, pool.ResidentBytes);
    }

    // Cancelled while input is still draining and a preview may be in flight: the baseline comes back,
    // the whole canvas is announced, and nothing publishes after it.
    [Fact]
    public async Task ACancelMidStream_IsTheLastWordOnTheCanvas()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        var regions = new List<RectI>();
        doc.Changed += (_, a) =>
        {
            lock (regions)
                regions.Add(a.DirtyRegion);
        };

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            Points(s, (20, 20), (44, 44), (68, 68));
            await Idle(s); // a preview is current, so only the restore can bring the baseline back
            for (int i = 3; i < 40; i++)
                Points(s, (20 + i * 24, 20 + i * 24));
            s.Cancel();
        }
        int afterCancel;
        lock (regions)
            afterCancel = regions.Count;
        await Task.Delay(200, Ct);

        Assert.Same(baseline, doc.CurrentRevision);
        lock (regions)
        {
            Assert.Equal(afterCancel, regions.Count);
            Assert.Equal(new RectI(0, 0, 1024, 1024), regions[^1]);
        }
    }

    // Cancelled by its token while previews are still streaming: nothing commits, the restore comes after
    // the last publish, and the baseline is what stays on the canvas.
    [Fact]
    public async Task ACommitCancelledByItsTokenMidStream_RestoresAfterTheLastPreview()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        var baseline = doc.CurrentRevision;
        using var s = doc.BeginBrushStroke(Brush(doc));
        Points(s, (20, 20), (44, 44), (68, 68));
        await Idle(s); // a preview is current, so only the restore can bring the baseline back
        for (int i = 3; i < 40; i++)
            Points(s, (20 + i * 24, 20 + i * 24));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            s.CommitAsync(cancelled.Token).WaitAsync(Bound, Ct)
        );
        await Task.Delay(200, Ct);

        Assert.Same(baseline, doc.CurrentRevision);
        Assert.False(doc.History.CanUndo);
    }

    // The pre-images this checks are real buffers: the layer is painted before the stroke, so a preview
    // that shares a baseline tile and releases it once too often frees a tile history still needs.
    [Fact]
    public async Task PreviewsOverPaintedTiles_LeaveTheBaselineAndItsUndoIntact()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e, 512);
        foreach (
            var tile in new[]
            {
                new TileIndex(0, 0),
                new TileIndex(1, 0),
                new TileIndex(0, 1),
                new TileIndex(1, 1),
            }
        )
            Assert.True(
                (await doc.ExecuteAsync(new FillTileCommand(tile, 0x5A), ct: Ct)).Succeeded
            );
        var painted = doc.CurrentRevision;

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            for (int i = 0; i < 6; i++)
            {
                Points(s, (40 + i * 80, 40 + i * 80), (80 + i * 80, 80 + i * 80));
                await Idle(s);
            }
            s.Cancel();
        }
        Assert.Same(painted, doc.CurrentRevision);
        Assert.Equal(0x5A, BlueAt(doc, 300, 300));

        using (var s = doc.BeginBrushStroke(Brush(doc)))
        {
            for (int i = 0; i < 6; i++)
            {
                Points(s, (40 + i * 80, 40 + i * 80), (80 + i * 80, 80 + i * 80));
                await Idle(s);
            }
            Assert.True((await s.CommitAsync(Ct).WaitAsync(Bound, Ct)).Succeeded);
        }
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.Same(painted, doc.CurrentRevision);
        for (int y = 16; y < 512; y += 64)
        for (int x = 16; x < 512; x += 64)
            Assert.Equal(0x5A, BlueAt(doc, x, y)); // every pre-image tile is live and still reads the fill
    }

    [Fact]
    public async Task NoPreviewPublishes_AfterTheCommit()
    {
        await using var e = NewEngine();
        var doc = await NewDoc(e);
        using var s = doc.BeginBrushStroke(Brush(doc));
        for (int i = 0; i < 40; i++)
            Points(s, (20 + i * 24, 20 + i * 24));

        Assert.True((await s.CommitAsync(Ct).WaitAsync(Bound, Ct)).Succeeded);
        var committed = doc.CurrentRevision;
        await Task.Delay(200, Ct);

        Assert.Same(committed, doc.CurrentRevision);
        Assert.Equal(2, doc.CurrentRevision.RefCount); // chain + history anchor: not a volatile preview
    }
}
