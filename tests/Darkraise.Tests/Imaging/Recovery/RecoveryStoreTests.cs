using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Recovery;

// The crash-recovery snapshot store (doc 11 §Autosave & recovery store): a generational, atomically-
// swapped copy of a document that lets a crashed session recover the last snapshot instead of the last
// .dfp save. These tests own the atomicity invariant (NFR-07 — the pointer swap IS the commit) and the
// incremental-write contract (only a tile whose identity changed since the last snapshot is physically
// re-encoded into the new generation's file).
[Collection("VerificationHooks")]
public sealed class RecoveryStoreTests
{
    [Fact]
    public async Task Snapshot_IsAtomic_LoadReconstructsRevision()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 1024);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        try
        {
            var docId = Guid.NewGuid();
            var rec = new RecoveryStore(dir, docId);
            int g0 = rec.WriteSnapshot(revision, lastSnapshotted: null);

            string docDir = Path.Combine(dir, docId.ToString("N"));
            Assert.True(File.Exists(Path.Combine(docDir, "current.json")));
            Assert.Equal(g0, rec.HeadGeneration);

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var loaded = rec.Load(engine, out var warnings);
            try
            {
                Assert.Equal(revision.CanvasSize, loaded.CanvasSize);
                Assert.Empty(warnings);
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            revision.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void IncrementalSnapshot_ReusesUnchangedTile_OnlyEncodesTheChangedOne()
    {
        var (store, rev0) = TestDocs.TwoLayerRgb8(px: 2048);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        DocumentRevision? rev1 = null;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            rec.WriteSnapshot(rev0, lastSnapshotted: null);

            // TwoLayerRgb8 paints exactly tile (0,0) of layer "B" — confirm generation 0 really recorded
            // it before using it as the "must stay untouched" baseline below.
            var manifest0 = ReadManifest(docDir, 0);
            var g0Entry = FindNonUniformEntry(manifest0, tileX: 0, tileY: 0);
            Assert.NotNull(g0Entry);

            rev1 = TestDocs.PaintOneTile(store, rev0, new TileIndex(3, 3));
            int g1 = rec.WriteSnapshot(rev1, lastSnapshotted: rev0);
            Assert.True(g1 > 0);

            var manifest1 = ReadManifest(docDir, g1);
            var unchanged = FindNonUniformEntry(manifest1, 0, 0);
            var justPainted = FindNonUniformEntry(manifest1, 3, 3);
            Assert.NotNull(unchanged);
            Assert.NotNull(justPainted);

            // The untouched tile still points at generation 0's file — it was never re-encoded. Only the
            // newly-painted tile lands in generation g1's own file (the incremental-write contract).
            Assert.Equal(0, unchanged!.Chunk);
            Assert.Equal(g1, justPainted!.Chunk);
            Assert.True(File.Exists(Path.Combine(docDir, $"tiles-g{g1:D4}.bin")));
        }
        finally
        {
            rev0.Release();
            rev1?.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    // NFR-07's whole point: a failure exactly at the pointer swap must leave the PREVIOUS generation
    // fully loadable, even though the new generation's chunk/manifest files were already written to
    // disk. FaultPoint fires inside AtomicFile.Replace's temp-file write, so this exercises the real
    // atomic-replace code, not a hand-simulated crash. It arms the RECOVERY channel: the document save,
    // export and preset store each own their own ids, because one shared id let whichever writer reached
    // the global hit counter first consume an injection armed for a different subsystem.
    [Fact]
    public async Task WriteSnapshot_PointerSwapFails_PreviousGenerationStaysLoadable()
    {
        var (store, rev0) = TestDocs.TwoLayerRgb8(px: 512);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        DocumentRevision? rev1 = null;
        try
        {
            var docGuid = Guid.NewGuid();
            var rec = new RecoveryStore(dir, docGuid);
            rec.WriteSnapshot(rev0, lastSnapshotted: null);
            rev1 = TestDocs.PaintOneTile(store, rev0, new TileIndex(1, 1));

            // Scoped to THIS store's document. Unscoped, another engine's autosave timer consumed the
            // injection and this assertion failed with "No exception was thrown" — measured, twice.
            VerificationHooks.ResetForTests(
                new Dictionary<string, string?>
                {
                    ["DARKRAISE_IMAGING_FAULT"] = $"recovery.temp-write@{docGuid:N}={IoErrors.DiskFullError}:1",
                }
            );
            try
            {
                Assert.Throws<DiskFullException>(() => rec.WriteSnapshot(rev1, rev0));
            }
            finally
            {
                VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            }

            Assert.Equal(0, rec.HeadGeneration); // the pointer never advanced past generation 0

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var loaded = rec.Load(engine, out var warnings);
            try
            {
                Assert.Equal(rev0.CanvasSize, loaded.CanvasSize);
                Assert.Empty(warnings);
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            rev0.Release();
            rev1?.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- incremental READ path + pixel-exact cross-generation resolution ----------------------------

    // THE most important gap: all three shipped tests above only ever Load generation 0 (a single file)
    // and never assert pixel bytes, so a silent-corruption bug in the diff or the cross-generation
    // resolver could pass all three. This snapshots three generations with edits scattered across them,
    // proves the HEAD manifest genuinely references tiles across all three tiles-g*.bin files (so the
    // test cannot silently degrade to a full snapshot), then proves Load reconstructs every one of those
    // tiles byte-exact.
    [Fact]
    public async Task MultiGenerationSnapshot_LoadResolvesTilesAcrossGenerations_ByteExact()
    {
        var (store, rev0) = TestDocs.TwoLayerRgb8(px: 2048);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        DocumentRevision? rev1 = null;
        DocumentRevision? rev2 = null;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);

            int g0 = rec.WriteSnapshot(rev0, lastSnapshotted: null);
            rev1 = TestDocs.PaintOneTile(store, rev0, new TileIndex(3, 3), fill: 0xAB);
            int g1 = rec.WriteSnapshot(rev1, lastSnapshotted: rev0);
            rev2 = TestDocs.PaintOneTile(store, rev1, new TileIndex(5, 5), fill: 0xCD);
            int g2 = rec.WriteSnapshot(rev2, lastSnapshotted: rev1);
            Assert.Equal(g2, rec.HeadGeneration);

            var headManifest = ReadManifest(docDir, g2);
            int surfaceBId = FindNonUniformEntry(headManifest, 0, 0)!.SurfaceId;
            Assert.Equal(g0, FindEntry(headManifest, surfaceBId, 0, 0)!.Chunk);
            Assert.Equal(g1, FindEntry(headManifest, surfaceBId, 3, 3)!.Chunk);
            Assert.Equal(g2, FindEntry(headManifest, surfaceBId, 5, 5)!.Chunk);

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var loaded = rec.Load(engine, out var warnings);
            try
            {
                Assert.Empty(warnings);
                var loadedB = (RasterLayer)loaded.Root.Children[1];
                var b0 = (RasterLayer)rev0.Root.Children[1];
                var b1 = (RasterLayer)rev1.Root.Children[1];
                var b2 = (RasterLayer)rev2.Root.Children[1];

                AssertTileBytesEqual(b0.Surface, loadedB.Surface, new TileIndex(0, 0));
                AssertTileBytesEqual(b1.Surface, loadedB.Surface, new TileIndex(3, 3));
                AssertTileBytesEqual(b2.Surface, loadedB.Surface, new TileIndex(5, 5));
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            rev0.Release();
            rev1?.Release();
            rev2?.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    // The reviewer's crash-before-swap case for an INCREMENTAL generation: gen 1 committed fully, then a
    // crash lands gen 2's chunk/manifest files on disk without ever swapping current.json. Rather than
    // fault-inject (test 3 above already owns that scenario for the writer), this constructs the
    // post-crash disk state directly, then reopens with a FRESH RecoveryStore so Load must derive the
    // head purely from current.json, never from in-memory state, and must not be confused by an
    // unreferenced "future" generation sitting on disk.
    [Fact]
    public async Task Load_AfterCrashBeforeGeneration2Swap_ReturnsGeneration1Content()
    {
        var (store, rev0) = TestDocs.TwoLayerRgb8(px: 512);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        DocumentRevision? rev1 = null;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            rec.WriteSnapshot(rev0, lastSnapshotted: null);
            rev1 = TestDocs.PaintOneTile(store, rev0, new TileIndex(1, 1), fill: 0x5C);
            int g1 = rec.WriteSnapshot(rev1, lastSnapshotted: rev0);
            Assert.Equal(1, g1);

            File.WriteAllBytes(Path.Combine(docDir, "tiles-g0002.bin"), new byte[16]);
            File.WriteAllBytes(Path.Combine(docDir, "manifest-g0002.json"), "not a real manifest"u8.ToArray());

            var reopened = new RecoveryStore(dir, docId);
            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var loaded = reopened.Load(engine, out var warnings);
            try
            {
                Assert.Empty(warnings);
                Assert.Equal(1, reopened.HeadGeneration);
                var loadedB = (RasterLayer)loaded.Root.Children[1];
                var b1 = (RasterLayer)rev1.Root.Children[1];
                AssertTileBytesEqual(b1.Surface, loadedB.Surface, new TileIndex(1, 1));
                AssertTileBytesEqual(b1.Surface, loadedB.Surface, new TileIndex(0, 0));
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            rev0.Release();
            rev1?.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- corrupt-store hardening arms -----------------------------------------------------------------

    [Fact]
    public async Task Load_CorruptCurrentJson_ThrowsMalformedFileException()
    {
        var (_, rev0) = TestDocs.TwoLayerRgb8(px: 256);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            rec.WriteSnapshot(rev0, lastSnapshotted: null);

            File.WriteAllText(Path.Combine(docDir, "current.json"), "{ this is not json");

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var fresh = new RecoveryStore(dir, docId);
            var ex = Assert.Throws<MalformedFileException>(() => fresh.Load(engine, out _));
            Assert.Contains("json", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            rev0.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Load_MissingGenerationFile_ThrowsMalformedFileException()
    {
        var (_, rev0) = TestDocs.TwoLayerRgb8(px: 256);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            int g0 = rec.WriteSnapshot(rev0, lastSnapshotted: null);

            File.Delete(Path.Combine(docDir, $"tiles-g{g0:D4}.bin"));

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var fresh = new RecoveryStore(dir, docId);
            var ex = Assert.Throws<MalformedFileException>(() => fresh.Load(engine, out _));
            Assert.Contains("missing", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            rev0.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Load_CorruptTileCrc_ThrowsMalformedFileException()
    {
        var (_, rev0) = TestDocs.TwoLayerRgb8(px: 256);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            int g0 = rec.WriteSnapshot(rev0, lastSnapshotted: null);

            var manifest = ReadManifest(docDir, g0);
            var entry = FindNonUniformEntry(manifest, 0, 0)!;
            string tilesPath = Path.Combine(docDir, $"tiles-g{g0:D4}.bin");
            byte[] bytes = File.ReadAllBytes(tilesPath);
            bytes[entry.Offset] ^= 0xFF; // flip a byte inside the stored tile payload
            File.WriteAllBytes(tilesPath, bytes);

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var fresh = new RecoveryStore(dir, docId);
            var ex = Assert.Throws<MalformedFileException>(() => fresh.Load(engine, out _));
            Assert.Contains("crc", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            rev0.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- StampClean / CleanAtGeneration / Delete --------------------------------------------------

    [Fact]
    public void StampClean_RecordsCleanGeneration_AndIsResetByTheNextSnapshot()
    {
        var (store, rev0) = TestDocs.TwoLayerRgb8(px: 256);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        DocumentRevision? rev1 = null;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            int g0 = rec.WriteSnapshot(rev0, lastSnapshotted: null);

            rec.StampClean(g0);
            var stamped = ReadPointer(docDir);
            Assert.Equal(g0, stamped.Generation);
            Assert.Equal(g0, stamped.CleanAtGeneration);
            Assert.Equal(g0, rec.HeadGeneration); // StampClean never moves the head pointer

            // A NEW snapshot always resets CleanAtGeneration to null: the caller must re-stamp after
            // every subsequent autosave, so a stale "clean" flag can never survive past new unsaved work.
            rev1 = TestDocs.PaintOneTile(store, rev0, new TileIndex(1, 1));
            int g1 = rec.WriteSnapshot(rev1, rev0);
            var afterNextSnapshot = ReadPointer(docDir);
            Assert.Equal(g1, afterNextSnapshot.Generation);
            Assert.Null(afterNextSnapshot.CleanAtGeneration);
        }
        finally
        {
            rev0.Release();
            rev1?.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Delete_RemovesStoreDirectory_AndSubsequentLoadFailsTyped()
    {
        var (_, rev0) = TestDocs.TwoLayerRgb8(px: 256);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            rec.WriteSnapshot(rev0, lastSnapshotted: null);
            Assert.True(Directory.Exists(docDir));

            rec.Delete();
            Assert.False(Directory.Exists(docDir));
            rec.Delete(); // idempotent: a repeat call on an already-removed store must not throw

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var fresh = new RecoveryStore(dir, docId);
            Assert.Throws<MalformedFileException>(() => fresh.Load(engine, out _));
        }
        finally
        {
            rev0.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- empty-generation handling -------------------------------------------------------------------

    // Re-snapshotting the SAME revision as its own predecessor matches every tile by identity, so the
    // collector never physically writes anything new (TileCount == 0) — the real-world trigger is an
    // autosave firing again with no edits since the last snapshot. WriteSnapshot deletes the resulting
    // empty tiles-gNNNN.bin; Load must still work from a manifest whose entries all point at older files.
    [Fact]
    public async Task WriteSnapshot_WithNoChangedTiles_DeletesTheEmptyTileFile_AndLoadStillWorks()
    {
        var (_, rev0) = TestDocs.TwoLayerRgb8(px: 256);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        try
        {
            var docId = Guid.NewGuid();
            string docDir = Path.Combine(dir, docId.ToString("N"));
            var rec = new RecoveryStore(dir, docId);
            int g0 = rec.WriteSnapshot(rev0, lastSnapshotted: null);

            int g1 = rec.WriteSnapshot(rev0, lastSnapshotted: rev0);
            Assert.True(g1 > g0);
            Assert.False(
                File.Exists(Path.Combine(docDir, $"tiles-g{g1:D4}.bin")),
                "a generation with zero newly-encoded tiles must not leave a chunk file behind"
            );

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var loaded = rec.Load(engine, out var warnings);
            try
            {
                Assert.Empty(warnings);
                Assert.Equal(rev0.CanvasSize, loaded.CanvasSize);
                var loadedB = (RasterLayer)loaded.Root.Children[1];
                var b0 = (RasterLayer)rev0.Root.Children[1];
                AssertTileBytesEqual(b0.Surface, loadedB.Surface, new TileIndex(0, 0));
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            rev0.Release();
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- helpers ------------------------------------------------------------------------------------

    private static DfpManifest ReadManifest(string docDir, int generation)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(docDir, $"manifest-g{generation:D4}.json"));
        return JsonSerializer.Deserialize(bytes, DfpJsonContext.Default.DfpManifest)!;
    }

    // SurfaceA (the uniform layer) also carries an Encoding="Uniform" entry at every (tx,ty), so a
    // lookup by coordinate alone would be ambiguous; the non-uniform filter picks out layer B's real
    // painted-tile entry unambiguously.
    private static DfpTileEntry? FindNonUniformEntry(DfpManifest manifest, int tileX, int tileY)
    {
        foreach (var entry in manifest.TileMap.Entries)
            if (entry.TileX == tileX && entry.TileY == tileY && entry.Encoding != "Uniform")
                return entry;
        return null;
    }

    // Scoped by surfaceId (unlike FindNonUniformEntry) so a cross-generation placement check cannot be
    // fooled by picking up the wrong surface's entry at the same tile coordinate.
    private static DfpTileEntry? FindEntry(DfpManifest manifest, int surfaceId, int tileX, int tileY)
    {
        foreach (var entry in manifest.TileMap.Entries)
            if (entry.SurfaceId == surfaceId && entry.TileX == tileX && entry.TileY == tileY)
                return entry;
        return null;
    }

    private static void AssertTileBytesEqual(TileSurface expected, TileSurface actual, TileIndex index)
    {
        using var e = expected.ReadTile(index);
        using var a = actual.ReadTile(index);
        Assert.True(e.Pixels.SequenceEqual(a.Pixels));
    }

    private static CurrentPointer ReadPointer(string docDir)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(docDir, "current.json"));
        return JsonSerializer.Deserialize(bytes, RecoveryJsonContext.Default.CurrentPointer)!;
    }

    [Fact]
    public async Task ASnapshot_CarriesTheDevelopSectionThisBuildCouldNotRead()
    {
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 512);
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-rec-").FullName;
        try
        {
            using var parameters = JsonDocument.Parse("{\"exposure\":0.25}");
            var preserved = new DfpDevelopDto(
                parameters.RootElement.Clone(),
                new DfpDevelopSourceDto("future", null, null, EmbeddedSurfaceId: null),
                BaseLayerId: 1,
                SchemaVersion: 1
            );
            var rec = new RecoveryStore(dir, Guid.NewGuid());
            rec.WriteSnapshot(
                revision,
                lastSnapshotted: null,
                unknownNodes: new DfpUnknownNodeSidecar { PreservedDevelop = preserved }
            );

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
            );
            var loaded = rec.Load(engine, out _, out var carried);
            try
            {
                Assert.Equal("future", carried.PreservedDevelop?.Source?.Kind);
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            revision.Release();
            Directory.Delete(dir, recursive: true);
        }
    }
}
