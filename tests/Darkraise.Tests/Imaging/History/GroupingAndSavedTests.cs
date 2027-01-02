using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.History;

// Fills a whole tile with a single byte value and marks the CANVAS-space dirty rect for that tile (the
// default document's single background layer sits at Offset (0,0), so surface-local and canvas-space
// coincide here — mirrors HistoryLogTests.FillTileCommand).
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

// A single Apply that writes two DIFFERENT tiles (two RecordDelta calls, two surfaces' worth of
// pre-images) — pins "recording happens per executed command, not per surface write" (controller
// amendment 5; mirrors doc 02's depth-conversion / merge-visible commands, which record once per
// command even though they touch every raster layer).
file sealed class TwoTileFillCommand(TileIndex a, byte aValue, TileIndex b, byte bValue) : DocumentCommand
{
    public override string DisplayName => "Two Tile Fill";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        using var w1 = ctx.OpenWriter(node.Surface);
        w1.GetTileSpan(a).Fill(aValue);
        var s1 = w1.Complete(out var d1);
        ctx.RecordDelta(d1);
        ctx.MarkDirty(new RectI(a.X * 256, a.Y * 256, 256, 256));

        using var w2 = ctx.OpenWriter(s1);
        w2.GetTileSpan(b).Fill(bValue);
        var s2 = w2.Complete(out var d2);
        ctx.RecordDelta(d2);
        ctx.MarkDirty(new RectI(b.X * 256, b.Y * 256, 256, 256));

        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s2, node.Offset)));
    }
}

public sealed class GroupingAndSavedTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> DocAsync(EngineRuntime e) =>
        e.Documents.CreateAsync(new SizeI(512, 512), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.Transparent, Ct);

    private static bool TryTileUniform(Document doc, TileIndex tile, out ulong value) =>
        ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface.TryGetUniform(tile, out value);

    private static BrushStrokeDescriptor RedBrush(PaintTarget target) =>
        new()
        {
            Tool = BrushToolKind.Brush,
            Target = target,
            Foreground = new ColorRgba(255, 0, 0, 255),
            Brush = new BrushParameters
            {
                DiameterPx = 40,
                Hardness = 1,
                Opacity = 1f,
                Flow = 1f,
                SpacingFraction = 0.25f,
            },
        };

    // ── Brief step 1 ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task GroupScope_CoalescesRecordsIntoOneEntry()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        using (var scope = doc.History.OpenGroup("New From Clipboard"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        }
        Assert.Single(doc.History.Snapshot.Entries);
        Assert.Equal("New From Clipboard", doc.History.Snapshot.Entries[0].DisplayName);
        Assert.Equal(HistoryEntryKind.Group, doc.History.Snapshot.Entries[0].Kind);
    }

    [Fact]
    public async Task MarkSaved_ClearsDirty_UntilNextEdit()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        Assert.True(doc.History.IsDirty);
        doc.History.MarkSaved();
        Assert.False(doc.History.IsDirty);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        Assert.True(doc.History.IsDirty);
        await doc.History.UndoAsync(Ct); // back to the saved entry
        Assert.False(doc.History.IsDirty); // dirty dot clears with no extra bookkeeping
    }

    // ── Nested / abandoned scopes ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task NestedGroupScope_FlattensIntoOutermost()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        using (var outer = doc.History.OpenGroup("Outer"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
            using (var inner = doc.History.OpenGroup("Inner"))
            {
                Assert.Same(outer, inner); // nested open returns the SAME scope instance
                await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
            } // inner Dispose: no-op, Depth still > 0
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 3), ct: Ct);
        } // outer Dispose: folds all three into one entry named "Outer"

        Assert.Single(doc.History.Snapshot.Entries);
        Assert.Equal("Outer", doc.History.Snapshot.Entries[0].DisplayName);
    }

    [Fact]
    public async Task NestedGroupScope_InnerSetDisplayName_RenamesTheSharedEntry()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        using (var outer = doc.History.OpenGroup("Outer"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
            using var inner = doc.History.OpenGroup("Inner");
            inner.SetDisplayName("Renamed By Inner"); // mutates the SAME shared instance as `outer`
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        }

        Assert.Single(doc.History.Snapshot.Entries);
        Assert.Equal("Renamed By Inner", doc.History.Snapshot.Entries[0].DisplayName);
    }

    [Fact]
    public async Task AbandonedEmptyScope_RecordsNoEntry()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        using (doc.History.OpenGroup("Nothing Happened"))
        {
            // no commands executed inside the bracket
        }
        Assert.Empty(doc.History.Snapshot.Entries);
    }

    [Fact]
    public async Task SingleRecordScope_KeepsItsOwnEntry_NoCoalescing()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        using (doc.History.OpenGroup("Group Of One"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        }
        // Exactly one record needs no coalescing — it is already the final shape (already-Raster,
        // command's own DisplayName, unrenamed by the scope).
        Assert.Single(doc.History.Snapshot.Entries);
        Assert.Equal("Fill Tile", doc.History.Snapshot.Entries[0].DisplayName);
        Assert.Equal(HistoryEntryKind.Raster, doc.History.Snapshot.Entries[0].Kind);
    }

    // ── Bundle merge / pool balance / dirty-region union ────────────────────────────────────────

    [Fact]
    public async Task GroupScope_BundleMerge_UndoRestoresAllTiles_CloseReturnsPoolToBaseline()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        var doc = await DocAsync(e);

        using (doc.History.OpenGroup("Three Fills"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 0x11), ct: Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 0x22), ct: Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 0x33), ct: Ct);
        }
        Assert.Single(doc.History.Snapshot.Entries);

        // Undoing the ONE merged entry restores all three tiles at once.
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.True(TryTileUniform(doc, new TileIndex(0, 0), out var a) && a == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(1, 0), out var b) && b == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(2, 0), out var c) && c == 0);

        Assert.True(pool.ResidentBytes > 0); // the merged bundle + redo anchor keep tiles resident
        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // History.Dispose released the merged bundle exactly once
    }

    [Fact]
    public async Task GroupScope_Undo_RaisesChangedWithUnionDirtyRegion()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);

        using (doc.History.OpenGroup("Two Fills"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(3, 3), 2), ct: Ct);
        }

        RectI lastDirty = default;
        doc.Changed += (_, args) => lastDirty = args.DirtyRegion;

        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        var expected = RectI.Union(new RectI(0, 0, 256, 256), new RectI(3 * 256, 3 * 256, 256, 256));
        Assert.Equal(expected, lastDirty);
    }

    // ── Group opened after an undo (redo tail present) ───────────────────────────────────────────

    [Fact]
    public async Task GroupScope_OpenedAfterUndo_StillCoalesces()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        var doc = await DocAsync(e);

        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        // Undo drops the second fill into a redo tail: the cursor is no longer at the list tail, so
        // OpenGroup must anchor its range at _cursor + 1, not the stale _entries.Count (M1).
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        using (doc.History.OpenGroup("Grouped After Undo"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 3), ct: Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(3, 0), 4), ct: Ct);
        }

        // The surviving first fill plus exactly ONE group entry — not three uncoalesced entries.
        Assert.Equal(2, doc.History.Snapshot.Entries.Length);
        Assert.Equal("Fill Tile", doc.History.Snapshot.Entries[0].DisplayName);
        Assert.Equal("Grouped After Undo", doc.History.Snapshot.Entries[1].DisplayName);
        Assert.Equal(HistoryEntryKind.Group, doc.History.Snapshot.Entries[1].Kind);

        // Group-undo restores correctly: one undo reverts BOTH grouped tiles at once (the merged
        // entry's dirty region is exactly their union, proving neither the pre-group survivor nor the
        // dropped redo-tail tile is touched) and leaves the surviving first fill untouched.
        RectI lastDirty = default;
        doc.Changed += (_, args) => lastDirty = args.DirtyRegion;
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        var expectedDirty = RectI.Union(new RectI(2 * 256, 0, 256, 256), new RectI(3 * 256, 0, 256, 256));
        Assert.Equal(expectedDirty, lastDirty);
        Assert.True(TryTileUniform(doc, new TileIndex(2, 0), out var c) && c == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(3, 0), out var d) && d == 0);

        Assert.True(pool.ResidentBytes > 0);
        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes); // History.Dispose released every anchor/bundle exactly once
    }

    // ── Capacity trim deferred while a group is open (M2) ───────────────────────────────────────

    [Fact]
    public async Task GroupScope_CapacityTrimDeferred_ThreeRecordGroupStillCoalesces()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        var doc = await DocAsync(e);
        doc.History.Capacity = 2;

        // A pre-group entry gives the open scope a non-zero StartIndex, so an un-deferred trim firing
        // mid-group (the entries count transiently exceeds Capacity while records accumulate) would
        // evict entries out from under it and drift the range (M2's absolute-index root cause).
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);

        using (doc.History.OpenGroup("Three More Fills"))
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 3), ct: Ct);
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(3, 0), 4), ct: Ct);
        }

        // The pre-group fill survives, and the three in-group fills fold into ONE group entry — the
        // list never needed more than Capacity=2 slots once the group settled.
        Assert.Equal(2, doc.History.Snapshot.Entries.Length);
        Assert.Equal("Fill Tile", doc.History.Snapshot.Entries[0].DisplayName);
        Assert.Equal("Three More Fills", doc.History.Snapshot.Entries[1].DisplayName);
        Assert.Equal(HistoryEntryKind.Group, doc.History.Snapshot.Entries[1].Kind);

        // One undo reverts all three grouped tiles together — the merged entry's dirty region is
        // exactly their union, proof the group wasn't silently split, didn't lose a member to a
        // mid-group trim, and didn't drag in the pre-group survivor.
        RectI lastDirty = default;
        doc.Changed += (_, args) => lastDirty = args.DirtyRegion;
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        var expectedDirty = RectI.Union(
            RectI.Union(new RectI(1 * 256, 0, 256, 256), new RectI(2 * 256, 0, 256, 256)),
            new RectI(3 * 256, 0, 256, 256)
        );
        Assert.Equal(expectedDirty, lastDirty);
        Assert.True(TryTileUniform(doc, new TileIndex(1, 0), out var b) && b == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(2, 0), out var c) && c == 0);
        Assert.True(TryTileUniform(doc, new TileIndex(3, 0), out var d) && d == 0);

        Assert.True(pool.ResidentBytes > 0);
        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    [Fact]
    public async Task AbandonedScope_BelowRedoTail_SkipsTrim_RedoStillSucceeds()
    {
        await using var e = NewEngine();
        var pool = e.Store.Pool;
        var doc = await DocAsync(e);

        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded); // redo tail: cursor below tail
        doc.History.Capacity = 1; // over-capacity, but trimming below the tail is never safe

        using (doc.History.OpenGroup("Abandoned"))
        {
            // no commands executed inside the bracket
        }

        // The catch-up trim must NOT run here: with the cursor below the tail, DropEntryUnlocked(0)
        // would drop the PUBLISHED entry (the inverted-guard bug). Both entries survive; the deferred
        // trim waits for the next Record.
        Assert.Equal(2, doc.History.Snapshot.Entries.Length);
        Assert.Equal(0, doc.History.Snapshot.CurrentIndex);
        Assert.True(doc.History.CanRedo);

        var redo = await doc.History.RedoAsync(Ct);
        Assert.True(redo.Succeeded);
        Assert.Equal(1, doc.History.Snapshot.CurrentIndex);
        Assert.False(doc.History.CanRedo);
        // A freshly filled tile never reads back as a uniform ref, so redo republishing the second
        // fill flips this tile from uniform background to non-uniform.
        Assert.False(TryTileUniform(doc, new TileIndex(1, 0), out _));

        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, pool.ResidentBytes);
    }

    // ── Scope + undo interplay ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task UndoAsync_RejectedWhileGroupScopeOpen()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);

        using var scope = doc.History.OpenGroup("In Progress");
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);

        Assert.False(doc.History.CanUndo);
        var result = await doc.History.UndoAsync(Ct);
        Assert.False(result.Succeeded);
        Assert.Equal("HistoryGroupOpen", result.Failure!.Code);
    }

    // ── Session entries ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task BrushStroke_Commit_RecordsExactlyOneSessionEntry()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var id = doc.CurrentRevision.Root.Children[0].Id;

        using (var brush = doc.BeginBrushStroke(RedBrush(new PaintTarget(id, PaintTargetKind.LayerPixels))))
        {
            brush.Update(InteractiveInput.Stroke(new StrokePoint(new PointD(100, 100), 1f, PointerKind.Mouse, 0)));
            var result = await brush.CommitAsync(Ct);
            Assert.True(result.Succeeded);
        }

        Assert.Single(doc.History.Snapshot.Entries);
        Assert.Equal(HistoryEntryKind.Session, doc.History.Snapshot.Entries[0].Kind);
        Assert.Equal("Brush", doc.History.Snapshot.Entries[0].DisplayName);
    }

    [Fact]
    public async Task InteractiveSession_Cancel_RecordsNothing()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var id = doc.CurrentRevision.Root.Children[0].Id;

        var brush = doc.BeginBrushStroke(RedBrush(new PaintTarget(id, PaintTargetKind.LayerPixels)));
        brush.Update(InteractiveInput.Stroke(new StrokePoint(new PointD(50, 50), 1f, PointerKind.Mouse, 0)));
        brush.Cancel();
        brush.Dispose();

        Assert.Empty(doc.History.Snapshot.Entries);
    }

    // ── Composite command = one entry ────────────────────────────────────────────────────────────

    [Fact]
    public async Task CompositeCommand_RecordDeltasMultipleSurfaces_RecordsExactlyOneEntry()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new TwoTileFillCommand(new TileIndex(0, 0), 0xAA, new TileIndex(1, 0), 0xBB), ct: Ct);
        Assert.Single(doc.History.Snapshot.Entries);
        Assert.Equal(HistoryEntryKind.Raster, doc.History.Snapshot.Entries[0].Kind);
    }

    // ── MarkSaved / IsDirty matrix ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task IsDirty_Matrix_Base_Edit_Save_UndoPastMarker_MarkerTrimmed()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);

        // base: never edited, never saved -> not dirty, no marker.
        Assert.False(doc.History.IsDirty);
        Assert.Null(doc.History.SavedEntryId);

        // after edit: dirty.
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        Assert.True(doc.History.IsDirty);

        // after save: clean, marker pinned to the cursor entry.
        doc.History.MarkSaved();
        Assert.False(doc.History.IsDirty);
        var savedId = doc.History.SavedEntryId;
        Assert.NotNull(savedId);

        // undo past (below) the marker: dirty again, marker still present (it's a redo candidate).
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.True(doc.History.IsDirty);
        Assert.Equal(savedId, doc.History.SavedEntryId);

        // re-edit while below the marker: truncates the redo tail, orphaning the marker.
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        Assert.True(doc.History.IsDirty);
        Assert.Null(doc.History.SavedEntryId);

        // marker-trimmed: mark saved again, then force a capacity trim that drops the saved entry.
        doc.History.MarkSaved();
        Assert.False(doc.History.IsDirty);
        doc.History.Capacity = 1;
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 3), ct: Ct); // trims the marker out
        Assert.True(doc.History.IsDirty);
        Assert.Null(doc.History.SavedEntryId);
    }

    // The file on disk holds the saved entry's state. Once that entry is truncated away, no history
    // position equals the file any more, the as-opened state included.
    [Fact]
    public async Task IsDirty_SavedEntryTruncated_StaysDirtyAtTheAsOpenedState()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        doc.History.MarkSaved();

        await doc.History.UndoAsync(Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct); // truncates the saved entry
        await doc.History.UndoAsync(Ct);

        Assert.False(doc.History.CanUndo);
        Assert.True(doc.History.IsDirty);
        Assert.Null(doc.History.SavedEntryId);
    }

    [Fact]
    public async Task IsDirty_SavedEntryTrimmedIntoFloor_ReadsCleanThere_UntilTheFloorMovesOn()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        doc.History.Capacity = 2;
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        doc.History.MarkSaved();
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 1), 3), ct: Ct); // trims the saved entry

        await doc.History.UndoAsync(Ct);
        await doc.History.UndoAsync(Ct);
        Assert.False(doc.History.CanUndo);
        Assert.False(doc.History.IsDirty); // the floor is exactly the saved state

        await doc.History.RedoAsync(Ct);
        await doc.History.RedoAsync(Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 1), 4), ct: Ct); // the floor moves past it
        await doc.History.UndoAsync(Ct);
        await doc.History.UndoAsync(Ct);
        Assert.False(doc.History.CanUndo);
        Assert.True(doc.History.IsDirty);
    }

    [Fact]
    public async Task MarkSaved_AtATrimmedFloor_ReadsCleanThere_ForBothOverloads()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        doc.History.Capacity = 2;
        for (int i = 0; i < 3; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(i % 2, i / 2), (byte)(i + 1)), ct: Ct);
        await doc.History.UndoAsync(Ct);
        await doc.History.UndoAsync(Ct);
        var floor = doc.CurrentRevision;
        Assert.True(doc.History.IsDirty);

        doc.History.MarkSaved();
        Assert.False(doc.History.IsDirty);
        await doc.History.RedoAsync(Ct);
        Assert.True(doc.History.IsDirty);

        doc.History.MarkSaved(); // marker moves to the entry
        doc.History.MarkSaved(floor); // a background save that serialized the floor revision
        Assert.True(doc.History.IsDirty);
        await doc.History.UndoAsync(Ct);
        Assert.False(doc.History.IsDirty);
    }

    [Fact]
    public async Task MarkSaved_RaisesChanged()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);

        var fired = false;
        doc.History.Changed += (_, _) => fired = true;
        doc.History.MarkSaved();

        Assert.True(fired);
    }

    // ── Revision-keyed MarkSaved (the background-save anchor) ──────────────────────────────────────

    // The core of the concurrent-save data-loss guard: marking a REVISION (the one a save serialized)
    // must anchor to that revision's entry, not to wherever the cursor has since advanced. Simulates the
    // race outcome without timing — later edits move the cursor before the marker is set.
    [Fact]
    public async Task MarkSavedByRevision_AnchorsToPinnedRevision_NotAdvancedCursor()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        var saved = doc.CurrentRevision; // the state a save would serialize (entry 0)
        var savedEntryId = doc.History.Snapshot.Entries[0].Id;

        // Two more edits land, advancing the cursor past the serialized revision.
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(2, 0), 3), ct: Ct);

        doc.History.MarkSaved(saved);

        Assert.Equal(savedEntryId, doc.History.SavedEntryId); // marker on entry 0, not the tail
        Assert.True(doc.History.IsDirty); // cursor is past the saved entry -> unsaved edits exist
        await doc.History.UndoAsync(Ct); // back to entry 1
        Assert.True(doc.History.IsDirty);
        await doc.History.UndoAsync(Ct); // back to entry 0 (the saved revision)
        Assert.False(doc.History.IsDirty); // cursor == saved marker
    }

    // A fresh, unedited document's revision is the base anchor: marking it saved reads as "saved at base
    // state" (marker null), and returning the cursor to base reads clean.
    [Fact]
    public async Task MarkSavedByRevision_BaseAnchor_ReadsSavedAtBase()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        var baseRevision = doc.CurrentRevision;
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);

        doc.History.MarkSaved(baseRevision);

        Assert.Null(doc.History.SavedEntryId); // null = saved at base state
        Assert.True(doc.History.IsDirty); // cursor at entry 0, saved at base
        await doc.History.UndoAsync(Ct); // back to base
        Assert.False(doc.History.IsDirty);
    }

    // Conservative fallback: a revision that never entered this log (trimmed mid-save, or a volatile
    // preview) matches nothing, so the marker is left untouched and the document stays dirty rather than
    // falsely reading clean.
    [Fact]
    public async Task MarkSavedByRevision_UnknownRevision_LeavesDocumentDirty()
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);

        await using var other = NewEngine();
        var foreignDoc = await DocAsync(other);
        var foreignRevision = foreignDoc.CurrentRevision; // never entered doc's history

        doc.History.MarkSaved(foreignRevision);

        Assert.True(doc.History.IsDirty); // no match -> marker untouched -> stays dirty
        Assert.Null(doc.History.SavedEntryId);
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(4, 2)]
    [InlineData(2, 0)]
    public async Task AGroupThatRecordedNothing_LeavesTheHistoryAsItWas(int edits, int undone)
    {
        await using var e = NewEngine();
        var doc = await DocAsync(e);
        for (int i = 0; i < edits; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);
        for (int i = 0; i < undone; i++)
            await doc.History.UndoAsync(Ct);
        var before = doc.History.Snapshot;
        bool dirty = doc.History.IsDirty;

        using (doc.History.OpenGroup("nothing"))
        using (doc.History.OpenGroup("nested")) { }

        var after = doc.History.Snapshot;
        Assert.Equal(before.Entries.Select(x => x.Id), after.Entries.Select(x => x.Id));
        Assert.Equal(before.CurrentIndex, after.CurrentIndex);
        Assert.Equal(dirty, doc.History.IsDirty);
        Assert.Equal(undone > 0, doc.History.CanRedo);
    }
}
