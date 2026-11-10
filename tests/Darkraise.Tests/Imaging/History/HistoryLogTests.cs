using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.History;

// Fills a whole tile with a single byte value (the tile materializes as a real buffer, so each fill
// costs one resident tile). Uses the real DocumentCommand idiom (ctx.OpenWriter / RecordDelta / ctx.With).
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
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// Fills a tile and marks CANVAS-space dirty (tile rect shifted by the layer's current Offset), the way
// a real paint command does (see BrushStrokeSession.DirtyCanvasRect) — unlike FillTileCommand above,
// which hardcodes a surface-local rect only correct for an offset-0 layer.
file sealed class OffsetAwareFillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Offset Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(node.Offset.X + tile.X * 256, node.Offset.Y + tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// Returns its input revision unchanged: the documented no-op path (ReferenceEquals guard). Records nothing.
file sealed class NoOpCommand : DocumentCommand
{
    public override string DisplayName => "No Op";

    protected internal override DocumentRevision Apply(CommandContext ctx) => ctx.Revision;
}

public sealed class HistoryLogTests
{
    private static readonly long OneTile = TileFormat.Bgra8.BytesPerTile;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> DocAsync(EngineRuntime e) =>
        e.Documents.CreateAsync(new SizeI(1024, 1024), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.Transparent, Ct);

    private static bool TryTileUniform(Document doc, TileIndex tile, out ulong value) =>
        ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface.TryGetUniform(tile, out value);

    private static byte TilePixel0(Document doc, TileIndex tile)
    {
        using var lease = ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface.ReadTile(tile);
        return lease.Pixels[0];
    }

    [Fact]
    public async Task Execute_RecordsOneEntry_UndoRestoresPreImage()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0xAB), ct: Ct);

        Assert.Single(doc.History.Snapshot.Entries);
        Assert.True(doc.History.CanUndo);

        var undo = await doc.History.UndoAsync(Ct);
        Assert.True(undo.Succeeded);
        Assert.True(TryTileUniform(doc, new TileIndex(0, 0), out var v)); // back to transparent
        Assert.Equal(0ul, v);
        Assert.False(doc.History.CanUndo);
        Assert.True(doc.History.CanRedo);
    }

    [Fact]
    public async Task Redo_Reapplies_And_EditAfterUndo_TruncatesRedoTail()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        await doc.History.UndoAsync(Ct); // cursor between the two
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 3), ct: Ct); // branch

        Assert.Equal(2, doc.History.Snapshot.Entries.Length);
        Assert.False(doc.History.CanRedo);
    }

    [Fact]
    public async Task MultiCommandChain_UndoWalksBack_RedoWalksForward()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x11), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 0x22), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 0x33), ct: Ct);
        Assert.Equal(3, doc.History.Snapshot.Entries.Length);

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.False(doc.History.CanUndo);
        // Back to the initial state: all three tiles uniform-transparent again.
        Assert.True(TryTileUniform(doc, new TileIndex(0, 0), out var a) && a == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(1, 0), out var b) && b == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(2, 0), out var c) && c == 0);

        Assert.True((await doc.History.RedoAsync(Ct)).Succeeded);
        Assert.True((await doc.History.RedoAsync(Ct)).Succeeded);
        Assert.True((await doc.History.RedoAsync(Ct)).Succeeded);
        Assert.False(doc.History.CanRedo);
        Assert.Equal(0x11, TilePixel0(doc, new TileIndex(0, 0)));
        Assert.Equal(0x22, TilePixel0(doc, new TileIndex(1, 0)));
        Assert.Equal(0x33, TilePixel0(doc, new TileIndex(2, 0)));
    }

    [Fact]
    public async Task UndoThenRedo_IsPixelExactRoundTrip()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(3, 3), 0xCD), ct: Ct);
        Assert.Equal(0xCD, TilePixel0(doc, new TileIndex(3, 3)));

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.True(TryTileUniform(doc, new TileIndex(3, 3), out var v) && v == 0);

        Assert.True((await doc.History.RedoAsync(Ct)).Succeeded);
        Assert.Equal(0xCD, TilePixel0(doc, new TileIndex(3, 3)));
    }

    [Fact]
    public async Task NoOpCommand_RecordsNothing()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var r = await doc.ExecuteAsync(new NoOpCommand(), ct: Ct);
        Assert.True(r.Succeeded);
        Assert.Empty(doc.History.Snapshot.Entries);
        Assert.False(doc.History.CanUndo);
    }

    [Fact]
    public async Task StructuralCommand_RecordsStructuralKind_WithNoBundleCost()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new RenameLayerCommand(new LayerId(1), "Renamed"), ct: Ct);

        var snapshot = doc.History.Snapshot;
        Assert.Single(snapshot.Entries);
        Assert.Equal(HistoryEntryKind.Structural, snapshot.Entries[0].Kind);
        Assert.Equal(0, snapshot.Entries[0].CostBytes);
        Assert.Equal(0, snapshot.ResidentBytes);

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.Equal("Background", doc.CurrentRevision.Root.Children[0].Common.Name);
    }

    [Fact]
    public async Task FillsThenUndoThenClose_ReturnsPoolToBaseline()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);
        var doc = await DocAsync(e);

        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x10), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 0x20), ct: Ct);
        await doc.History.UndoAsync(Ct);
        Assert.True(pool.ResidentBytes > 0); // history keeps the pre-images + anchors resident

        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // History.Dispose released every anchor and bundle
    }

    [Fact]
    public async Task UndoRestoresSelectionState()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);

        await doc.ExecuteAsync(
            new SetSelectionShapeCommand(
                new RectangleShape(new RectD(100, 100, 200, 200)),
                SelectionCombineMode.Replace,
                antiAlias: false
            ),
            ct: Ct
        );
        Assert.True(doc.CurrentRevision.Selection.Active.IsActive);

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive); // the anchor carried the whole revision
    }

    [Fact]
    public async Task Undo_RaisesChangedEvents_WithDirtyRegion()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x55), ct: Ct);

        var gate = new Lock();
        RectI lastDirty = default;
        var docChangedFired = false;
        var historyChangedFired = false;
        doc.Changed += (_, args) =>
        {
            lock (gate)
            {
                docChangedFired = true;
                lastDirty = args.DirtyRegion;
            }
        };
        doc.History.Changed += (_, _) =>
        {
            lock (gate)
                historyChangedFired = true;
        };

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        lock (gate)
        {
            Assert.True(docChangedFired);
            Assert.True(historyChangedFired);
            Assert.False(lastDirty.IsEmpty);
            Assert.True(lastDirty.X <= 0 && lastDirty.Right >= 256); // covers the filled tile
        }
    }

    [Fact]
    public async Task Undo_OnMovedLayer_PublishesCanvasSpaceDirtyRegion_NotSurfaceLocal()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);

        var moveDelta = new PointI(300, 150);
        await doc.ExecuteAsync(new MoveLayersCommand(ImmutableArray.Create(new LayerId(1)), moveDelta), ct: Ct);
        await doc.ExecuteAsync(new OffsetAwareFillTileCommand(new TileIndex(0, 0), 0x77), ct: Ct);

        RectI lastDirty = default;
        doc.Changed += (_, args) => lastDirty = args.DirtyRegion;

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        // Canvas-space location of the edit: the surface-local tile (0,0,256,256) shifted by the
        // layer's Offset. The pre-fix behavior re-derived from the bundle's surface-local tile index
        // and published RectI(0, 0, 256, 256) — the origin, not the moved location — for this same edit.
        var canvasEdit = new RectI(moveDelta.X, moveDelta.Y, 256, 256);
        var surfaceLocalEdit = new RectI(0, 0, 256, 256);
        Assert.Equal(canvasEdit, lastDirty);
        Assert.NotEqual(surfaceLocalEdit, lastDirty);
    }

    // A trimmed entry's post-state is what the oldest surviving entry undoes to, so its anchor becomes
    // the floor (held exactly once) and the floor it replaces is released exactly once.
    [Fact]
    public async Task CapacityTrim_PromotesOldestAnchorToFloor_ReleasesThePreviousFloor()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        doc.History.Capacity = 2;

        var opened = doc.CurrentRevision;
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x11), ct: Ct);
        var first = doc.CurrentRevision;
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 0x22), ct: Ct);
        var second = doc.CurrentRevision;
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 0x33), ct: Ct);

        Assert.Equal(2, doc.History.Snapshot.Entries.Length);
        Assert.Equal(0, opened.RefCount);
        Assert.Equal(1, first.RefCount);

        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(3, 0), 0x44), ct: Ct);

        Assert.Equal(0, first.RefCount);
        Assert.Equal(1, second.RefCount);
    }

    [Fact]
    public async Task CapacityTrim_UndoToFloor_RestoresTheTrimmedEntrysState()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        doc.History.Capacity = 2;

        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x11), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 0x22), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 0x33), ct: Ct); // trims the first fill

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        RectI lastDirty = default;
        doc.Changed += (_, args) => lastDirty = args.DirtyRegion;
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.False(doc.History.CanUndo);
        Assert.Equal(0x11, TilePixel0(doc, new TileIndex(0, 0))); // the trimmed step survives
        Assert.True(TryTileUniform(doc, new TileIndex(1, 0), out var b) && b == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(2, 0), out var c) && c == 0);
        Assert.Equal(new RectI(256, 0, 256, 256), lastDirty); // only the undone entry's region changed
        Assert.True(doc.History.IsDirty); // never saved, and no longer the as-opened state

        Assert.True((await doc.History.RedoAsync(Ct)).Succeeded);
        Assert.True((await doc.History.RedoAsync(Ct)).Succeeded);
        Assert.Equal(0x11, TilePixel0(doc, new TileIndex(0, 0)));
        Assert.Equal(0x22, TilePixel0(doc, new TileIndex(1, 0)));
        Assert.Equal(0x33, TilePixel0(doc, new TileIndex(2, 0)));
    }

    [Fact]
    public async Task CapacityTrim_ThenClose_ReturnsPoolToBaseline()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        var doc = await DocAsync(e);
        doc.History.Capacity = 2;

        for (int i = 0; i < 5; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(i % 4, 0), (byte)(i + 1)), ct: Ct);
        await doc.History.UndoAsync(Ct);
        await doc.History.UndoAsync(Ct);
        Assert.True(pool.ResidentBytes > 0);

        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    [Fact]
    public async Task ConcurrentSnapshotReads_DoNotTearDuringCommits()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        using var stop = new CancellationTokenSource();
        var reader = Task.Run(
            () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    var snap = doc.History.Snapshot;
                    Assert.True(snap.CurrentIndex >= -1);
                    Assert.True(snap.CurrentIndex < snap.Entries.Length);
                    Assert.True(snap.ResidentBytes >= 0);
                }
            },
            Ct
        );

        for (int i = 0; i < 40; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(i % 4, i / 4), (byte)i), ct: Ct);

        stop.Cancel();
        await reader; // no torn read threw
        Assert.Equal(40, doc.History.Snapshot.Entries.Length);
    }
}
