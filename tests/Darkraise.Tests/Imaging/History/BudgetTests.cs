using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Memory;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.History;

// Fills a whole tile with a single byte value (the tile materializes as a real buffer, so each fill
// costs one resident tile). Mirrors HistoryLogTests.FillTileCommand.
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

// A bit-exact fingerprint of a revision: FNV-1a over every raster tile's pixels (uniform tiles
// materialize to a zeroed/filled buffer through ReadTile, so spilled and resident tiles hash the same
// once un-spilled). Two revisions with identical pixels hash identically.
file static class DocHash
{
    public static ulong Of(DocumentRevision revision)
    {
        ulong hash = 14695981039346656037UL; // FNV-1a offset basis
        HashNode(revision.Root, ref hash);
        return hash;
    }

    private static void HashNode(LayerNode node, ref ulong hash)
    {
        if (node is RasterLayer raster)
            HashSurface(raster.Surface, ref hash);
        if (node is GroupLayer group)
            foreach (var child in group.Children)
                HashNode(child, ref hash);
    }

    private static void HashSurface(TileSurface surface, ref ulong hash)
    {
        for (int ty = 0; ty < surface.TilesY; ty++)
        for (int tx = 0; tx < surface.TilesX; tx++)
        {
            using var lease = surface.ReadTile(new TileIndex(tx, ty));
            var pixels = lease.Pixels;
            for (int i = 0; i < pixels.Length; i++)
            {
                hash ^= pixels[i];
                hash *= 1099511628211UL; // FNV-1a prime
            }
        }
    }
}

// Spilled tiles are read back through ScratchFile, which consults VerificationHooks' process-global fault
// state; sharing the collection keeps BudgetSpillFailureTests' armed fault from landing on these reads.
[Collection("VerificationHooks")]
public sealed class BudgetTests
{
    private static readonly long OneTile = TileFormat.Bgra8.BytesPerTile;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static bool TryTileUniform(Document doc, TileIndex tile, out ulong value) =>
        ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface.TryGetUniform(tile, out value);

    private static byte TilePixel0(Document doc, TileIndex tile)
    {
        using var lease = ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface.ReadTile(tile);
        return lease.Pixels[0];
    }

    [Fact]
    public async Task UndoBytes_MatchesMemoryStatus_AfterEdits()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        for (int i = 0; i < 5; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(i, 0), (byte)i), ct: Ct);

        Assert.Equal(e.Memory.Status.UndoBytes, doc.History.Snapshot.ResidentBytes + doc.History.Snapshot.SpilledBytes);
    }

    // Same-tile refills accrue real buffer-backed pre-images (each fill's Before is the prior fill's
    // buffer), so the log charges bytes and UndoBytes is non-zero — a stronger accounting check than
    // distinct-tile fills, whose Befores are all free uniforms.
    [Fact]
    public async Task UndoBytes_TracksBufferBackedPreImages_AndMatchesSnapshot()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

        const int n = 8;
        for (int i = 0; i < n; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);

        var snap = doc.History.Snapshot;
        // First fill's Before is the uniform background (free); the other n-1 are buffer pre-images.
        Assert.Equal((n - 1) * OneTile, snap.ResidentBytes);
        Assert.Equal(0, snap.SpilledBytes);
        Assert.Equal(e.Memory.Status.UndoBytes, snap.ResidentBytes + snap.SpilledBytes);
    }

    [Fact]
    public async Task UndoBytes_AreTheSumOverTheOpenDocuments()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        Task<Document> NewDoc() =>
            e.Documents.CreateAsync(
                new SizeI(512, 512),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.Transparent,
                Ct
            );
        var a = await NewDoc();
        var b = await NewDoc();
        for (int i = 0; i < 3; i++)
            await a.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);
        Assert.Equal(2 * OneTile, e.Memory.Status.UndoBytes);

        for (int i = 0; i < 2; i++)
            await b.ExecuteAsync(new FillTileCommand(new TileIndex(1, 1), (byte)(i + 1)), ct: Ct);
        Assert.Equal(3 * OneTile, e.Memory.Status.UndoBytes);

        await e.Documents.CloseAsync(a.Id);
        Assert.Equal(OneTile, e.Memory.Status.UndoBytes);
        await e.Documents.CloseAsync(b.Id);
        Assert.Equal(0, e.Memory.Status.UndoBytes);
    }

    [Fact]
    public async Task TwoHundredSteps_UndoAll_RestoresInitialStateBitExact_NoEvictions()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                MemoryBudgetBytes = 512L * 1024 * 1024, // pressure to force spill, never evict
                WorkerThreads = 4,
                Gpu = GpuMode.Off,
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(6000, 4000), // ~24 MP
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        ulong initialHash = DocHash.Of(doc.CurrentRevision);

        for (int i = 0; i < 200; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(i % 20, i / 20), (byte)(i + 1)), ct: Ct);

        Assert.Equal(200, doc.History.Snapshot.Entries.Length); // zero evictions (spill allowed)

        for (int i = 0; i < 200; i++)
            Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.Equal(initialHash, DocHash.Of(doc.CurrentRevision)); // bit-exact initial state
    }

    [Fact]
    public async Task TrySpill_ReleasesResidentBytes_RaisesSpilledBytes_AndUndoIsPixelExact()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

        const int n = 12;
        for (int i = 0; i < n; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);

        var before = doc.History.Snapshot;
        Assert.Equal((n - 1) * OneTile, before.ResidentBytes);
        Assert.Equal(0, before.SpilledBytes);
        long poolBefore = e.Store.Pool.ResidentBytes;

        long freed = ((IEvictionHandler)doc.History).TrySpill(long.MaxValue);
        Assert.True(freed > 0);

        var after = doc.History.Snapshot;
        Assert.True(after.ResidentBytes < before.ResidentBytes); // resident dropped
        Assert.True(after.SpilledBytes > 0); // spilled rose
        // UndoBytes conserved: bytes moved buckets, none vanished.
        Assert.Equal(before.ResidentBytes + before.SpilledBytes, after.ResidentBytes + after.SpilledBytes);
        Assert.True(e.Store.Pool.ResidentBytes < poolBefore); // actual RAM reclaimed
        Assert.Equal(e.Memory.Status.UndoBytes, after.ResidentBytes + after.SpilledBytes);

        // Undo through every spilled entry: each republished anchor un-spills its tile on demand and
        // reads back bit-exact.
        for (int i = n - 1; i >= 1; i--)
        {
            Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
            Assert.Equal((byte)i, TilePixel0(doc, new TileIndex(0, 0)));
        }
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);
        Assert.True(TryTileUniform(doc, new TileIndex(0, 0), out var v) && v == 0);
    }

    [Fact]
    public async Task SpilledEntries_FreeScratch_OnClose()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

        for (int i = 0; i < 12; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);

        ((IEvictionHandler)doc.History).TrySpill(long.MaxValue);
        Assert.True(e.Memory.Status.ScratchBytes > 0); // pre-images written to scratch

        await e.Documents.CloseAsync(doc.Id);
        Assert.Equal(0, e.Memory.Status.ScratchBytes); // every scratch slot freed on Dispose
        Assert.Equal(0, e.Store.Pool.ResidentBytes);
    }

    [Fact]
    public async Task TryRelease_DropsOldestEntries_NeverBelowMinUndoDepth()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        doc.History.MinUndoDepth = 10;

        for (int i = 0; i < 30; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);

        ((IEvictionHandler)doc.History).TryRelease(long.MaxValue);

        // Never drops below the floor, even asked to reclaim everything.
        Assert.Equal(10, doc.History.Snapshot.Entries.Length);
    }

    [Fact]
    public async Task TryRelease_UndoToFloor_RestoresTheLastDroppedEntrysState()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );
        doc.History.MinUndoDepth = 10;

        for (int i = 0; i < 12; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);

        ((IEvictionHandler)doc.History).TryRelease(long.MaxValue); // drops fills 1 and 2
        Assert.Equal(10, doc.History.Snapshot.Entries.Length);

        while (doc.History.CanUndo)
            Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        Assert.Equal(2, TilePixel0(doc, new TileIndex(0, 0)));
        Assert.True(doc.History.IsDirty);
    }
}

// ScratchFile.Spill reads VerificationHooks' process-global fault state; the "VerificationHooks"
// collection serializes this against every other fault-injecting test so an injected disk-full fault
// can't leak across tests.
[Collection("VerificationHooks")]
public sealed class BudgetSpillFailureTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => VerificationHooks.ResetForTests(new Dictionary<string, string?>());

    [Fact]
    public async Task SpillIoFailure_DropsOldestEntry_LogsDiagnostic_NeverCrashes()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

        const int n = 15;
        for (int i = 0; i < n; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);

        int before = doc.History.Snapshot.Entries.Length;
        long droppedBefore = e.Diagnostics.UndoEntriesDropped;

        // The first scratch write during spill fails (disk full): the log must degrade — drop the
        // oldest entry as the last resort — not crash.
        VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "scratch.write=112:1" });

        long freed = ((IEvictionHandler)doc.History).TrySpill(long.MaxValue); // must not throw

        Assert.True(e.Memory.SpillFrozen); // scratch froze on the injected failure
        Assert.True(doc.History.Snapshot.Entries.Length < before); // oldest entry dropped
        Assert.True(e.Diagnostics.UndoEntriesDropped > droppedBefore); // diagnostic recorded
        Assert.True(freed >= 0);
    }

    // M1 (task-16-review.md): un-spill's read side (ScratchFile.ReadBack, reached lazily at
    // render-lease time — not undo time) must surface a typed failure, not an untyped one silently
    // swallowed by WorkerPool.WorkerLoop. Undo republishes the prior anchor in O(1) and never reads a
    // tile; the spilled Before tile is only touched when something leases it, so the fault must be
    // proven at the lease, not at UndoAsync.
    [Fact]
    public async Task ReadBackIoFailure_DuringLeaseOfSpilledTile_ThrowsTyped_AndRecoversAfterUnfault()
    {
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

        const int n = 12;
        for (int i = 0; i < n; i++)
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), (byte)(i + 1)), ct: Ct);

        long freed = ((IEvictionHandler)doc.History).TrySpill(long.MaxValue);
        Assert.True(freed > 0);
        Assert.True(doc.History.Snapshot.SpilledBytes > 0);

        // O(1) anchor republish; the Before tile stays spilled until something leases it.
        Assert.True((await doc.History.UndoAsync(Ct)).Succeeded);

        VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "scratch.read=5:1" });

        var surface = ((RasterLayer)doc.CurrentRevision.Root.Children[0]).Surface;
        var ex = Assert.Throws<ScratchStorageException>(() => surface.ReadTile(new TileIndex(0, 0)));
        Assert.Contains("scratch", ex.Message, StringComparison.OrdinalIgnoreCase);

        VerificationHooks.ResetForTests(new Dictionary<string, string?>());

        // Recovery: once the fault clears, the same lease un-spills bit-exact.
        using var lease = surface.ReadTile(new TileIndex(0, 0));
        Assert.Equal((byte)(n - 1), lease.Pixels[0]);
    }
}
