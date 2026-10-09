using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Recovery;

// Fills a whole tile with a single byte and marks its canvas-space dirty rect (the default document's
// single background layer sits at Offset (0,0), so surface-local and canvas-space coincide) — mirrors the
// helper of the same name in the other Stage 5 test files.
file sealed class FillTileCommand(TileIndex tile, byte value) : DocumentCommand
{
    public override string DisplayName => "Fill Tile";

    protected internal override DocumentRevision Apply(CommandContext ctx)
    {
        var node = (RasterLayer)ctx.Revision.Root.Children[0];
        ctx.EnsureUnlocked(node, LayerMutationKind.Pixels);
        using var w = ctx.OpenWriter(node.Surface);
        w.GetTileSpan(tile).Fill(value);
        var s = w.Complete(out var delta);
        ctx.RecordDelta(delta);
        ctx.MarkDirty(new RectI(tile.X * 256, tile.Y * 256, 256, 256));
        return ctx.With(root: TreeOps.Replace(ctx.Revision.Root, node.Id, node.WithSurface(s, node.Offset)));
    }
}

// AutosaveScheduler + RecoveryManager (doc 11 §Autosave & recovery store): the write side of crash
// recovery. Covers SnapshotNowAsync's coverage of never-saved documents, NotifySaved's clean-generation
// stamp (Task 11's SaveAsync call site), the incremental-reuse contract across ticks (the retain/release
// lifecycle of the cached "last snapshotted" revision — the hardest part of this wiring), the required
// preview.png (doc-11:113,216's RecoveryCandidate payload), the scheduler's dirty-only/staggered ticking,
// and that closing a document releases the extra revision reference this manager holds for it.
[Collection("VerificationHooks")]
public sealed class AutosaveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<int> SnapshotAndGetGen(EngineRuntime e, Document doc)
    {
        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);
        return e.Recovery.HeadGeneration(doc.Id);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
                throw new TimeoutException("condition was not met within the timeout");
            await Task.Delay(10, Ct);
        }
    }

    private static string FindDocDir(string recoveryRoot, DocumentId id)
    {
        if (!RecoveryProbe.TryFindStoreDirectory(recoveryRoot, id, out string dir))
            throw new InvalidOperationException($"no recovery store found for document {id.Value:N} under {recoveryRoot}");
        return dir;
    }

    private static DfpManifest ReadManifest(string docDir, int generation)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(docDir, $"manifest-g{generation:D4}.json"));
        return JsonSerializer.Deserialize(bytes, DfpJsonContext.Default.DfpManifest)!;
    }

    private static DfpTileEntry? FindNonUniformEntry(DfpManifest manifest, int tileX, int tileY)
    {
        foreach (var entry in manifest.TileMap.Entries)
            if (entry.TileX == tileX && entry.TileY == tileY && entry.Encoding != "Uniform")
                return entry;
        return null;
    }

    [Fact]
    public async Task SnapshotNow_CoversNeverSavedDocument()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(512, 512),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        ); // never saved, "Untitled-1"
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);
        Assert.True(Directory.EnumerateFiles(recDir, "current.json", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task NotifySaved_StampsCleanGeneration_NoLongerARecoveryCandidate()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        int gen = await SnapshotAndGetGen(e, doc);
        e.Recovery.NotifySaved(doc.Id, gen);
        await WaitUntilAsync(() => !RecoveryProbe.IsDirtyCandidate(recDir, doc.Id), TimeSpan.FromSeconds(2)); // background stamp
        Assert.False(RecoveryProbe.IsDirtyCandidate(recDir, doc.Id)); // cleanAtGeneration stamped
    }

    // Mandated wiring B (Task 11's original call site): a real SaveAsync success, not a direct
    // NotifySaved call, must reach the same stamp — proving the DocumentManager.Save.cs wiring, not just
    // RecoveryManager's own method in isolation.
    [Fact]
    public async Task SaveAsync_Success_StampsRecoveryCleanGeneration()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        await e.Recovery.SnapshotNowAsync(doc.Id, Ct); // establish a recovery generation before saving
        Assert.True(RecoveryProbe.IsDirtyCandidate(recDir, doc.Id));

        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-auto-{Guid.NewGuid():N}.dfp");
        try
        {
            await e.Documents.SaveAsync(doc, path, ct: Ct);
            await WaitUntilAsync(() => !RecoveryProbe.IsDirtyCandidate(recDir, doc.Id), TimeSpan.FromSeconds(2));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The hardest part of this task: the second tick must reuse the FIRST tick's cached diff state
    // (RecoveryStore.WriteSnapshot's ReferenceEquals fast path), which only works if RecoveryManager kept
    // the exact same DocumentRevision object retained across the two calls. If the retain were skipped,
    // or the revision released too early, this would either silently degrade to a full re-encode (Chunk
    // pointing at g1 instead of g0 below) or crash outright reading freed tiles.
    [Fact]
    public async Task SnapshotNow_SecondCall_ReusesUnchangedTile_ViaRetainedLastSnapshot()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(2048, 2048),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        int g0 = await SnapshotAndGetGen(e, doc);

        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(3, 3), 2), ct: Ct);
        int g1 = await SnapshotAndGetGen(e, doc);
        Assert.True(g1 > g0);

        string docDir = FindDocDir(recDir, doc.Id);
        var manifest = ReadManifest(docDir, g1);
        var unchanged = FindNonUniformEntry(manifest, 0, 0);
        var justPainted = FindNonUniformEntry(manifest, 3, 3);
        Assert.NotNull(unchanged);
        Assert.NotNull(justPainted);
        Assert.Equal(g0, unchanged!.Chunk); // reused straight from generation g0's file — never re-encoded
        Assert.Equal(g1, justPainted!.Chunk);
    }

    // Mandated wiring A (doc-11:113,216's RecoveryCandidate preview PNG bytes): every snapshot must leave
    // a real, decodable preview.png behind, sized off the actual canvas.
    [Fact]
    public async Task SnapshotNow_WritesADecodablePreviewPng()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(300, 200),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);

        string previewPath = Path.Combine(FindDocDir(recDir, doc.Id), "preview.png");
        Assert.True(File.Exists(previewPath));
        byte[] png = await File.ReadAllBytesAsync(previewPath, Ct);

        var factory = new WicFactory();
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var decoded = new WicDecoder(factory).Decode(png, store, out _, out var delta);
        try
        {
            Assert.Equal(300, decoded.Surface.Size.Width);
            Assert.Equal(200, decoded.Surface.Size.Height);
        }
        finally
        {
            delta.ReleaseAfters();
            delta.Dispose();
        }
    }

    // doc 11 §Error handling: a write fault must be swallowed (never crash the caller), raised as
    // SnapshotFailed, and leave the previous generation as HEAD — never regress recoverability.
    [Fact]
    public async Task SnapshotNow_OnInjectedWriteFault_RaisesSnapshotFailed_KeepsPreviousGenerationLive()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        int g0 = await SnapshotAndGetGen(e, doc);

        StorageHealthChangedEventArgs? raised = null;
        e.Recovery.StorageHealthChanged += args => raised = args;

        // Scoped to this document's recovery store, so a parallel engine's autosave timer cannot eat it.
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = $"recovery.temp-write@{doc.Id.Value:N}=112:1" }
        );
        try
        {
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 1), 2), ct: Ct);
            await e.Recovery.SnapshotNowAsync(doc.Id, Ct); // swallows the fault, raises the event instead
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
        }

        Assert.NotNull(raised);
        Assert.Equal(StorageHealthKind.SnapshotFailed, raised!.Kind);
        Assert.Equal(g0, e.Recovery.HeadGeneration(doc.Id)); // head never advanced past the last good one
    }

    [Fact]
    public async Task TickAsync_SnapshotsDirtyDocuments_SkipsCleanOnes()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var dirty = await e.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await dirty.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        var clean = await e.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        ); // never edited: History.IsDirty is false

        await e.Recovery.TickAsync(Ct);

        Assert.True(RecoveryProbe.TryFindStoreDirectory(recDir, dirty.Id, out _));
        Assert.False(RecoveryProbe.TryFindStoreDirectory(recDir, clean.Id, out _));
    }

    // 30 s timer granularity, per-document AutosaveInterval: proves the scheduler's due-time gate without
    // waiting the real interval — a second tick well inside a 5-minute window must be a no-op.
    [Fact]
    public async Task TickAsync_SkipsDocumentBeforeItsAutosaveIntervalElapses()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir, AutosaveInterval = TimeSpan.FromMinutes(5) },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);

        await e.Recovery.TickAsync(Ct); // first tick: due immediately, never snapshotted before
        int g0 = e.Recovery.HeadGeneration(doc.Id);
        Assert.True(g0 >= 0);

        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct); // still dirty
        await e.Recovery.TickAsync(Ct); // second tick, well inside the 5-minute interval: must be skipped
        Assert.Equal(g0, e.Recovery.HeadGeneration(doc.Id)); // no new generation was written
    }

    // Ownership canon (retain/release across every path this manager touches): closing a document must
    // release the extra reference RecoveryManager retained for incremental diffing, or its tiles stay
    // pinned forever. Pre-fix (no release on close) this leaves ResidentBytes > 0 after Close.
    [Fact]
    public async Task CloseDocument_ReleasesRetainedSnapshotRevision_PoolReturnsToBaseline()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var pool = e.Store.Pool;
        var doc = await e.Documents.CreateAsync(
            new SizeI(1024, 1024),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);
        await e.Recovery.SnapshotNowAsync(doc.Id, Ct);
        await doc.ExecuteAsync(new FillTileCommand(new TileIndex(1, 0), 2), ct: Ct);
        await e.Recovery.SnapshotNowAsync(doc.Id, Ct); // second tick releases the FIRST retained revision

        await e.Documents.CloseAsync(doc.Id); // must release the SECOND (still-retained) revision too
        Assert.Equal(0, pool.ResidentBytes);
    }

    // A NotifySaved for a document that was never autosaved (no store) must be a silent no-op: no store
    // directory is created and HeadGeneration stays -1. Guards the SaveAsync-on-a-never-autosaved-doc path.
    [Fact]
    public async Task NotifySaved_OnNeverAutosavedDocument_IsANoOp()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        await using var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        var doc = await e.Documents.CreateAsync(
            new SizeI(64, 64),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );

        e.Recovery.NotifySaved(doc.Id, 0); // no snapshot ever taken: no store to stamp

        Assert.Equal(-1, e.Recovery.HeadGeneration(doc.Id));
        Assert.False(RecoveryProbe.TryFindStoreDirectory(recDir, doc.Id, out _));
    }

    // C1 liveness regression: a snapshot stalled between its document lookup and Revisions.Pin() must be
    // DRAINED before close tears the revision down. Pre-fix, close freed the current revision out from
    // under the stalled snapshot; its Pin() then spun forever on the zeroed, never-republished _current
    // while holding the per-document gate — wedging close (blocked on that gate) and engine dispose with
    // it. The fix drains the in-flight snapshot first (its Pin() still sees a live revision), so both the
    // snapshot and the close complete. The BeforePinForTests seam makes the interleaving deterministic.
    [Fact]
    public async Task CloseDuringInFlightSnapshot_DrainsSnapshotBeforeRevisionTeardown()
    {
        string recDir = Directory.CreateTempSubdirectory("darkraise-imaging-auto-").FullName;
        var e = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Recovery = new RecoveryOptions { RecoveryDirectory = recDir },
            }
        );
        try
        {
            var doc = await e.Documents.CreateAsync(
                new SizeI(256, 256),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            await doc.ExecuteAsync(new FillTileCommand(new TileIndex(0, 0), 1), ct: Ct);

            using var reachedSeam = new ManualResetEventSlim();
            using var releaseSeam = new ManualResetEventSlim();
            e.Recovery.BeforePinForTests = () =>
            {
                reachedSeam.Set();
                // Runs on a worker thread where TestContext.Current is unavailable, so no test token here.
                releaseSeam.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
            };

            // Runs on a worker; parks at the pre-Pin seam holding the per-document gate.
            var snapshot = e.Recovery.SnapshotNowAsync(doc.Id, Ct);
            Assert.True(reachedSeam.Wait(TimeSpan.FromSeconds(10), Ct), "snapshot never reached the pre-Pin seam");

            var close = Task.Run(() => e.Documents.CloseAsync(doc.Id), Ct);
            // Let close reach the revision teardown (pre-fix) / the drain wait (post-fix) before releasing
            // the stall, so the interleaving is the real race and not a benign ordering.
            await Task.Delay(TimeSpan.FromMilliseconds(250), Ct);
            releaseSeam.Set();

            var both = Task.WhenAll(snapshot, close);
            var finished = await Task.WhenAny(both, Task.Delay(TimeSpan.FromSeconds(15), Ct));
            Assert.Same(both, finished); // neither the snapshot nor the close may hang
            await both; // surface any unhandled exception from either path
        }
        finally
        {
            e.Recovery.BeforePinForTests = null;
            await e.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15), Ct); // dispose must not wedge
        }
    }
}
