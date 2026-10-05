using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.History;

// Fills a whole tile with a single byte value and marks the CANVAS-space dirty rect for that tile.
// Mirrors HistoryLogTests.FillTileCommand — the default document's background layer sits at Offset
// (0,0), so surface-local and canvas-space coincide here.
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

public sealed class JumpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> DocAsync(EngineRuntime e) =>
        e.Documents.CreateAsync(
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

    private static bool TryTileUniform(Document doc, TileIndex tile, out ulong value) =>
        ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface.TryGetUniform(tile, out value);

    private static byte TilePixel0(Document doc, TileIndex tile)
    {
        using var lease = ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface.ReadTile(
            tile
        );
        return lease.Pixels[0];
    }

    // Fills six distinct tiles (index i, value i+1) and returns the entry id recorded for each fill, in
    // order — the shared setup every test below jumps around.
    private static async Task<List<HistoryEntryId>> SixFillsAsync(Document doc)
    {
        var ids = new List<HistoryEntryId>();
        for (int i = 0; i < 6; i++)
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(i, 0), (byte)(i + 1)), ct: Ct);
            ids.Add(doc.History.Snapshot.Entries[^1].Id);
        }
        return ids;
    }

    [Fact]
    public async Task JumpTo_MovesCursorAnyDirection_PublishesTargetAnchor()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var ids = await SixFillsAsync(doc);

        Assert.Equal(5, doc.History.Snapshot.CurrentIndex);
        Assert.True((await doc.History.JumpToAsync(ids[1], Ct)).Succeeded);
        Assert.Equal(1, doc.History.Snapshot.CurrentIndex);
        Assert.True((await doc.History.JumpToAsync(ids[5], Ct)).Succeeded);
        Assert.Equal(5, doc.History.Snapshot.CurrentIndex);
    }

    [Fact]
    public async Task JumpTo_Back3Steps_IsPixelExact_ThenForward2Steps_IsPixelExact()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var ids = await SixFillsAsync(doc); // cursor at index 5

        // Jump back 3 steps: index 5 -> index 2. Tiles 0..2 keep their fill, 3..5 revert to background.
        Assert.True((await doc.History.JumpToAsync(ids[2], Ct)).Succeeded);
        Assert.Equal(2, doc.History.Snapshot.CurrentIndex);
        Assert.Equal(1, TilePixel0(doc, new TileIndex(0, 0)));
        Assert.Equal(2, TilePixel0(doc, new TileIndex(1, 0)));
        Assert.Equal(3, TilePixel0(doc, new TileIndex(2, 0)));
        Assert.True(TryTileUniform(doc, new TileIndex(3, 0), out var t3) && t3 == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(4, 0), out var t4) && t4 == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(5, 0), out var t5) && t5 == 0);

        // Jump forward 2 steps: index 2 -> index 4. Tiles 3 and 4 reappear, tile 5 stays reverted.
        Assert.True((await doc.History.JumpToAsync(ids[4], Ct)).Succeeded);
        Assert.Equal(4, doc.History.Snapshot.CurrentIndex);
        Assert.Equal(4, TilePixel0(doc, new TileIndex(3, 0)));
        Assert.Equal(5, TilePixel0(doc, new TileIndex(4, 0)));
        Assert.True(TryTileUniform(doc, new TileIndex(5, 0), out var t5b) && t5b == 0);
    }

    [Fact]
    public async Task JumpTo_CurrentEntry_IsNoOp_SucceedsWithoutRaisingChanged()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var ids = await SixFillsAsync(doc);
        Assert.True((await doc.History.JumpToAsync(ids[3], Ct)).Succeeded);
        Assert.Equal(3, doc.History.Snapshot.CurrentIndex);

        var fired = false;
        doc.History.Changed += (_, _) => fired = true;

        var result = await doc.History.JumpToAsync(ids[3], Ct); // already there
        Assert.True(result.Succeeded);
        Assert.Equal(3, doc.History.Snapshot.CurrentIndex);
        Assert.False(fired); // no state changed, so nothing to notify
    }

    [Fact]
    public async Task JumpTo_UnknownId_ReturnsTypedFailure()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await SixFillsAsync(doc);

        var result = await doc.History.JumpToAsync(new HistoryEntryId(999_999), Ct);
        Assert.False(result.Succeeded);
        Assert.Equal("UnknownHistoryEntry", result.Failure!.Code);
        Assert.Equal(5, doc.History.Snapshot.CurrentIndex); // cursor untouched by a rejected jump
    }

    [Fact]
    public async Task JumpTo_RejectedWhileGroupScopeOpen()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var ids = await SixFillsAsync(doc);

        using var scope = doc.History.OpenGroup("In Progress");
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 1), 0xAA), ct: Ct);

        var result = await doc.History.JumpToAsync(ids[1], Ct);
        Assert.False(result.Succeeded);
        Assert.Equal("HistoryGroupOpen", result.Failure!.Code);
    }

    [Fact]
    public async Task JumpTo_RaisesChangedWithUnionOfTraversedDirtyRegions()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var ids = await SixFillsAsync(doc); // cursor at index 5

        RectI lastDirty = default;
        doc.Changed += (_, args) => lastDirty = args.DirtyRegion;

        // Jump back to index 1: traverses (undoes) entries 2,3,4,5 — tiles 2..5.
        Assert.True((await doc.History.JumpToAsync(ids[1], Ct)).Succeeded);

        var expected = RectI.Union(
            RectI.Union(new RectI(2 * 256, 0, 256, 256), new RectI(3 * 256, 0, 256, 256)),
            RectI.Union(new RectI(4 * 256, 0, 256, 256), new RectI(5 * 256, 0, 256, 256))
        );
        Assert.Equal(expected, lastDirty);
    }

    [Fact]
    public async Task JumpTo_RaisesChangedExactlyOnce_NotPerTraversedStep()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var ids = await SixFillsAsync(doc); // cursor at index 5

        int historyChangedCount = 0;
        int docChangedCount = 0;
        doc.History.Changed += (_, _) => historyChangedCount++;
        doc.Changed += (_, _) => docChangedCount++;

        Assert.True((await doc.History.JumpToAsync(ids[0], Ct)).Succeeded); // traverses 5 steps back

        Assert.Equal(1, historyChangedCount);
        Assert.Equal(1, docChangedCount);
    }

    [Fact]
    public async Task JumpTo_AcrossSpilledEntries_UnspillsOnDemand_AndIsPixelExact()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);

        // Repeated fills of the SAME tile accrue buffer-backed pre-images (not free uniforms), so
        // spilling has real bytes to move — mirrors BudgetTests.TrySpill_* setup.
        const int n = 8;
        var ids = new List<HistoryEntryId>();
        for (int i = 0; i < n; i++)
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);
            ids.Add(doc.History.Snapshot.Entries[^1].Id);
        }
        var firstId = ids[0];

        long freed = ((IEvictionHandler)doc.History).TrySpill(long.MaxValue);
        Assert.True(freed > 0);
        Assert.True(doc.History.Snapshot.SpilledBytes > 0);

        // Jump straight from the tail past every spilled entry down to the very first one: the anchors
        // stay retained through spill, so the target's pre-image reads back from scratch on first lease.
        Assert.True((await doc.History.JumpToAsync(firstId, Ct)).Succeeded);
        Assert.Equal(0, doc.History.Snapshot.CurrentIndex);
        Assert.Equal(1, TilePixel0(doc, new TileIndex(0, 0)));

        // Jump back to the tail: pixel-exact round trip through the same spilled entries.
        Assert.True((await doc.History.JumpToAsync(ids[^1], Ct)).Succeeded);
        Assert.Equal(n, TilePixel0(doc, new TileIndex(0, 0)));
    }

    [Fact]
    public async Task JumpTo_MarkSavedInterplay_IsDirtyReflectsCursorRelativeToSavedMarker()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var ids = await SixFillsAsync(doc); // cursor at index 5

        Assert.True((await doc.History.JumpToAsync(ids[2], Ct)).Succeeded);
        doc.History.MarkSaved(); // saved marker now pinned to entry 2
        Assert.False(doc.History.IsDirty);

        Assert.True((await doc.History.JumpToAsync(ids[4], Ct)).Succeeded); // jump away from the marker
        Assert.True(doc.History.IsDirty);

        Assert.True((await doc.History.JumpToAsync(ids[2], Ct)).Succeeded); // jump back onto the marker
        Assert.False(doc.History.IsDirty);
    }
}
