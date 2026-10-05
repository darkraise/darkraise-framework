using System.Collections.Immutable;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Recovery;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Recovery;

// The recovery store writes through DfpDocumentSerializer.ToManifest against RecoverySnapshotCollector,
// whose Register dedupes by REFERENCE, so a surface shared across layers is recorded under one id whose
// tiles are stored exactly once. These tests own the read half of that promise on the recovery path: a
// repeated surface id must resolve to ONE TileSurface instance, or every recovery load doubles the
// document's tile memory and the next autosave generation re-records those tiles.
[Collection("VerificationHooks")]
public sealed class RecoverySharedSurfaceTests
{
    private static readonly SizeI Canvas = new(512, 512);

    [Fact]
    public async Task Snapshot_TwoRasterLayersSharingASurface_ReloadSharesOneInstance()
    {
        var (_, revision) = SharedRasterDoc();
        var scope = NewStore();
        try
        {
            scope.Store.WriteSnapshot(revision, lastSnapshotted: null);

            await using var engine = NewEngine();
            var loaded = new RecoveryStore(scope.SessionDir, scope.DocId).Load(engine, out _);
            try
            {
                var a = Assert.IsType<RasterLayer>(loaded.Root.Children[0]);
                var b = Assert.IsType<RasterLayer>(loaded.Root.Children[1]);
                Assert.Same(a.Surface, b.Surface);
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            revision.Release();
            scope.Delete();
        }
    }

    // A raster layer and a placed layer over one source is the mixed case neither resolver had covered:
    // the two DTO arms derive their Resolve arguments separately, so the id has to alias across them too.
    [Fact]
    public async Task Snapshot_RasterAndPlacedSharingOneSurface_ReloadSharesOneInstance()
    {
        var (_, revision) = MixedSharedDoc();
        var scope = NewStore();
        try
        {
            scope.Store.WriteSnapshot(revision, lastSnapshotted: null);

            await using var engine = NewEngine();
            var loaded = new RecoveryStore(scope.SessionDir, scope.DocId).Load(engine, out _);
            try
            {
                var raster = Assert.IsType<RasterLayer>(loaded.Root.Children[0]);
                var placed = Assert.IsType<PlacedLayer>(loaded.Root.Children[1]);
                Assert.NotNull(placed.Content.Source);
                Assert.Same(raster.Surface, placed.Content.Source);
            }
            finally
            {
                loaded.Release();
            }
        }
        finally
        {
            revision.Release();
            scope.Delete();
        }
    }

    // Tile accounting, measured rather than inspected. The shared document and the unshared control differ
    // by exactly one painted surface, so the resident-byte delta between their loads is one tile's worth of
    // bytes -- which only holds if the shared load materialized one copy. Both must also return to their
    // pre-load baseline on release: sharing makes the revision's pinning walk visit one surface twice, and
    // a resolver ref that no longer pairs with that walk either leaks or frees a surface a live layer
    // still points at.
    [Fact]
    public async Task Load_SharedSurface_MaterializesOneCopy_AndBalancesThePool()
    {
        var (_, sharedRevision) = SharedRasterDoc();
        var (_, splitRevision) = UnsharedRasterDoc();
        var sharedScope = NewStore();
        var splitScope = NewStore();
        try
        {
            sharedScope.Store.WriteSnapshot(sharedRevision, lastSnapshotted: null);
            splitScope.Store.WriteSnapshot(splitRevision, lastSnapshotted: null);

            long sharedDelta = await LoadReleaseDeltaAsync(sharedScope);
            long splitDelta = await LoadReleaseDeltaAsync(splitScope);

            Assert.Equal(TileFormat.Bgra8.BytesPerTile, splitDelta - sharedDelta);
        }
        finally
        {
            sharedRevision.Release();
            splitRevision.Release();
            sharedScope.Delete();
            splitScope.Delete();
        }
    }

    // The compounding consequence, on the path that writes most often: if the recovery load splits the
    // shared surface in two, the NEXT autosave generation registers two surfaces and records their tiles
    // twice, and the store grows on every cycle from then on.
    [Fact]
    public async Task ReloadThenResnapshot_OfASharedSurfaceDocument_RecordsItsTilesOnce()
    {
        var (_, revision) = SharedRasterDoc();
        var scope = NewStore();
        try
        {
            scope.Store.WriteSnapshot(revision, lastSnapshotted: null);

            await using var engine = NewEngine();
            var reloaded = new RecoveryStore(scope.SessionDir, scope.DocId).Load(engine, out _);
            try
            {
                int g1 = scope.Store.WriteSnapshot(reloaded, lastSnapshotted: null);
                var manifest = ReadManifest(scope.DocDir, g1);

                // Independently derived: the document's only surface is 512x512, so its grid is 2x2 and
                // the whole re-written tile map is four entries -- not the eight a split surface records.
                Assert.Equal(4, manifest.TileMap.Entries.Length);
                Assert.Single(manifest.Surfaces);
                var ra = (DfpRasterDto)((DfpGroupDto)manifest.Root).Children[0];
                var rb = (DfpRasterDto)((DfpGroupDto)manifest.Root).Children[1];
                Assert.Equal(ra.SurfaceId, rb.SurfaceId);
            }
            finally
            {
                reloaded.Release();
            }
        }
        finally
        {
            revision.Release();
            scope.Delete();
        }
    }

    // A rebuild that throws part way leaves the revision unbuilt, so nothing but the resolver holds the
    // surfaces it already materialized. Load wraps it in a using, and Dispose must drop exactly the refs
    // taken -- one per distinct surface -- or the recovery attempt that failed leaks every tile it managed
    // to read. Corrupting the SECOND surface's payload is what makes the first one already-built at the
    // moment of the throw.
    [Fact]
    public async Task Load_ThrowsPartWayThroughRebuild_ReleasesTheSurfacesAlreadyBuilt()
    {
        var (_, revision) = SharedPlusExtraDoc();
        var scope = NewStore();
        try
        {
            int g0 = scope.Store.WriteSnapshot(revision, lastSnapshotted: null);
            CorruptTilePayload(scope.DocDir, g0, surfaceId: 1);

            await using var engine = NewEngine();
            long before = engine.Store.Pool.ResidentBytes;
            var fresh = new RecoveryStore(scope.SessionDir, scope.DocId);
            var ex = Assert.Throws<MalformedFileException>(() => fresh.Load(engine, out _));
            Assert.Contains("crc", ex.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(before, engine.Store.Pool.ResidentBytes);
        }
        finally
        {
            revision.Release();
            scope.Delete();
        }
    }

    // Aliasing by id makes the id MEAN one surface, so a manifest that names one id at two shapes is
    // describing two surfaces under one name. The recovery manifest is on-disk data that Load already
    // hardens against (dimension caps, the malformed-data translation in Rebuild), so this must be refused
    // rather than handing the compositor an Alpha8 mask surface as Bgra8 colour.
    [Fact]
    public async Task Load_SurfaceIdReferencedAtTwoShapes_IsRefused()
    {
        var (_, revision) = SharedRasterDoc();
        var scope = NewStore();
        try
        {
            scope.Store.WriteSnapshot(revision, lastSnapshotted: null);
            WriteManifest(scope.DocDir, 0, TwoShapeManifest());

            await using var engine = NewEngine();
            var fresh = new RecoveryStore(scope.SessionDir, scope.DocId);
            var ex = Assert.Throws<MalformedFileException>(() => fresh.Load(engine, out _));
            Assert.Contains("referenced as both", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            revision.Release();
            scope.Delete();
        }
    }

    // ---- documents ---------------------------------------------------------------------------------------

    // group{ raster A, raster B } over ONE surface -- the shape a duplicate-layer command produces.
    private static (TileStore Store, DocumentRevision Revision) SharedRasterDoc()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var deltas = new List<TileDeltaSet>();
        var shared = TestDocs.Paint(store, Canvas, TileFormat.Bgra8, 0x40, deltas);
        return (
            store,
            Finish(
                deltas,
                new RasterLayer(TestDocs.Common(1, "A"), shared, new PointI(0, 0)),
                new RasterLayer(TestDocs.Common(2, "B"), shared, new PointI(0, 0))
            )
        );
    }

    // The control for the accounting test: identical except that the two layers own separate surfaces, so
    // it legitimately costs one more resident tile.
    private static (TileStore Store, DocumentRevision Revision) UnsharedRasterDoc()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var deltas = new List<TileDeltaSet>();
        var a = TestDocs.Paint(store, Canvas, TileFormat.Bgra8, 0x40, deltas);
        var b = TestDocs.Paint(store, Canvas, TileFormat.Bgra8, 0x41, deltas);
        return (
            store,
            Finish(
                deltas,
                new RasterLayer(TestDocs.Common(1, "A"), a, new PointI(0, 0)),
                new RasterLayer(TestDocs.Common(2, "B"), b, new PointI(0, 0))
            )
        );
    }

    // group{ raster, placed } over ONE surface -- placing the layer's own pixels a second time. The shared
    // surface is deliberately SMALLER than the canvas so the two arms' size derivation is exercised: both
    // must read the extent from the surface table, not fall back to the canvas.
    private static (TileStore Store, DocumentRevision Revision) MixedSharedDoc()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var deltas = new List<TileDeltaSet>();
        var shared = TestDocs.Paint(store, new SizeI(300, 200), TileFormat.Bgra8, 0x40, deltas);
        return (
            store,
            Finish(
                deltas,
                new RasterLayer(TestDocs.Common(1, "base"), shared, new PointI(0, 0)),
                new PlacedLayer(
                    TestDocs.Common(2, "copy"),
                    new PlacedContent
                    {
                        Source = shared,
                        Transform = new Matrix3x2D(0.5, 0, 0, 0.5, 120, 60),
                    }
                )
            )
        );
    }

    // group{ raster A, raster B } over one surface plus a third layer over its own -- the walk registers
    // the shared surface as id 0 and the extra one as id 1, so corrupting id 1 throws only after id 0 is
    // already in the resolver's identity map.
    private static (TileStore Store, DocumentRevision Revision) SharedPlusExtraDoc()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var deltas = new List<TileDeltaSet>();
        var shared = TestDocs.Paint(store, Canvas, TileFormat.Bgra8, 0x40, deltas);
        var extra = TestDocs.Paint(store, Canvas, TileFormat.Bgra8, 0x41, deltas);
        return (
            store,
            Finish(
                deltas,
                new RasterLayer(TestDocs.Common(1, "A"), shared, new PointI(0, 0)),
                new RasterLayer(TestDocs.Common(2, "B"), shared, new PointI(0, 0)),
                new RasterLayer(TestDocs.Common(3, "C"), extra, new PointI(0, 0))
            )
        );
    }

    private static DocumentRevision Finish(List<TileDeltaSet> deltas, params LayerNode[] children)
    {
        var root = GroupLayer.NewRoot(Canvas).WithChildren(ImmutableArray.Create(children));
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            Canvas,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            root
        );
        foreach (var d in deltas)
        {
            d.ReleaseAfters();
            d.Dispose();
        }
        return revision;
    }

    // One raster whose own surface and whose mask both name surface 0, which the surface table declares
    // Bgra8: the mask resolves it Alpha8 first, then the raster arm asks for the same id as Bgra8.
    private static DfpManifest TwoShapeManifest()
    {
        var raster = new DfpRasterDto
        {
            Id = 1,
            Name = "r",
            BlendMode = "Normal",
            SurfaceId = 0,
            Mask = new DfpMaskDto(0, 0, 0, 0, true, false),
        };
        return new DfpManifest
        {
            Canvas = new DfpCanvas(64, 64, 72, "Bpc8", "Rgb", "U8", "sRGB"),
            Root = new DfpGroupDto
            {
                Id = 0,
                Name = "Root",
                BlendMode = "PassThrough",
                Children = ImmutableArray.Create<DfpNodeDto>(raster),
            },
            Surfaces = ImmutableArray.Create(new DfpSurfaceDto(0, 64, 64, "Bgra8")),
            TileMap = new DfpTileMap(ImmutableArray<DfpTileEntry>.Empty),
        };
    }

    // ---- helpers -----------------------------------------------------------------------------------------

    // Resident bytes the load added, asserting on the way through that releasing the revision returns the
    // pool to its pre-load baseline.
    private static async Task<long> LoadReleaseDeltaAsync(StoreScope scope)
    {
        await using var engine = NewEngine();
        long before = engine.Store.Pool.ResidentBytes;
        var loaded = new RecoveryStore(scope.SessionDir, scope.DocId).Load(engine, out _);
        long open = engine.Store.Pool.ResidentBytes;
        loaded.Release();
        Assert.Equal(before, engine.Store.Pool.ResidentBytes);
        return open - before;
    }

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static StoreScope NewStore()
    {
        string sessionDir = Directory.CreateTempSubdirectory("df-recshare-").FullName;
        var docId = Guid.NewGuid();
        return new StoreScope(sessionDir, docId, new RecoveryStore(sessionDir, docId));
    }

    private static DfpManifest ReadManifest(string docDir, int generation)
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(docDir, $"manifest-g{generation:D4}.json"));
        return JsonSerializer.Deserialize(bytes, DfpJsonContext.Default.DfpManifest)!;
    }

    // Flip a byte inside the stored payload of the named surface's one painted tile, so its recorded crc32
    // no longer matches what the generation file holds.
    private static void CorruptTilePayload(string docDir, int generation, int surfaceId)
    {
        var manifest = ReadManifest(docDir, generation);
        var entry = manifest.TileMap.Entries.Single(e =>
            e.SurfaceId == surfaceId && e.Encoding != "Uniform"
        );
        string tilesPath = Path.Combine(docDir, $"tiles-g{generation:D4}.bin");
        byte[] bytes = File.ReadAllBytes(tilesPath);
        bytes[entry.Offset] ^= 0xFF;
        File.WriteAllBytes(tilesPath, bytes);
    }

    private static void WriteManifest(string docDir, int generation, DfpManifest manifest)
    {
        using var fs = File.Create(Path.Combine(docDir, $"manifest-g{generation:D4}.json"));
        JsonSerializer.Serialize(fs, manifest, DfpJsonContext.Default.DfpManifest);
    }

    private sealed record StoreScope(string SessionDir, Guid DocId, RecoveryStore Store)
    {
        public string DocDir => Path.Combine(SessionDir, DocId.ToString("N"));

        public void Delete() => Directory.Delete(SessionDir, recursive: true);
    }
}
