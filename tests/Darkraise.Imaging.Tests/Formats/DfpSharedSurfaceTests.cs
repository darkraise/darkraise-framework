using System.Collections.Immutable;
using System.IO.Compression;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// The write side dedupes a surface shared across layers onto one id whose tiles are recorded exactly once
// (DocumentSerializerTests.SharedSurface_RegistersOnce_WithOneStableSurfaceId). These tests own the READ
// half of that promise: a repeated surface id must resolve to ONE TileSurface instance, or the sharing is
// silently lost on load and every subsequent save doubles the tiles it writes.
public sealed class DfpSharedSurfaceTests
{
    private static readonly SizeI Canvas = new(512, 512);

    [Fact]
    public async Task SaveThenLoad_TwoRasterLayersSharingASurface_ShareOneInstance()
    {
        var (store, revision) = SharedRasterDoc();
        try
        {
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();

            var rebuilt = (
                await new DfpReader().ReadAsync(
                    ms,
                    engine,
                    null,
                    TestContext.Current.CancellationToken
                )
            )
                .Document
                .CurrentRevision;

            var a = Assert.IsType<RasterLayer>(rebuilt.Root.Children[0]);
            var b = Assert.IsType<RasterLayer>(rebuilt.Root.Children[1]);
            Assert.Same(a.Surface, b.Surface);
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task SaveThenLoad_TwoPlacedLayersSharingASource_ShareOneInstance()
    {
        var (store, revision) = SharedPlacedDoc();
        try
        {
            using var ms = WriteDoc(store, revision);
            await using var engine = NewEngine();

            var rebuilt = (
                await new DfpReader().ReadAsync(
                    ms,
                    engine,
                    null,
                    TestContext.Current.CancellationToken
                )
            )
                .Document
                .CurrentRevision;

            var a = Assert.IsType<PlacedLayer>(rebuilt.Root.Children[0]);
            var b = Assert.IsType<PlacedLayer>(rebuilt.Root.Children[1]);
            Assert.NotNull(a.Content.Source);
            Assert.Same(a.Content.Source, b.Content.Source);
            // The two placements stay independent even though the pixels behind them are one surface.
            Assert.NotEqual(a.Content.Transform, b.Content.Transform);
        }
        finally
        {
            revision.Release();
        }
    }

    // The compounding consequence: if load splits the shared surface in two, the NEXT save records its
    // tiles twice and the file grows. Entries are compared by name and inflated content rather than by
    // whole-file bytes because a zip local header carries the entry's creation time, which differs between
    // two saves that straddle a DOS-timestamp boundary; the payload is what this task can promise.
    [Fact]
    public async Task LoadThenResave_OfASharedSurfaceDocument_ReproducesTheSameContainer()
    {
        var (store, revision) = SharedRasterDoc();
        try
        {
            using var first = WriteDoc(store, revision);
            await using var engine = NewEngine();

            var doc = (
                await new DfpReader().ReadAsync(
                    first,
                    engine,
                    null,
                    TestContext.Current.CancellationToken
                )
            ).Document;

            using var second = WriteDoc(engine.Store, doc.CurrentRevision, doc.UnknownNodes);
            Assert.Equal(first.Length, second.Length);
            AssertSameEntries(first, second);

            // Independently derived: the document's only surface is 512x512, so its grid is 2x2 and the
            // whole re-saved tile map is four entries — not the eight a split surface writes.
            var manifest = ReadManifest(second);
            Assert.Equal(4, manifest.TileMap.Entries.Length);
            var ra = (DfpRasterDto)((DfpGroupDto)manifest.Root).Children[0];
            var rb = (DfpRasterDto)((DfpGroupDto)manifest.Root).Children[1];
            Assert.Equal(ra.SurfaceId, rb.SurfaceId);
        }
        finally
        {
            revision.Release();
        }
    }

    // Tile accounting, not inspection. The shared document and the unshared control differ by exactly one
    // painted surface, so the resident delta between them is one tile's worth of bytes -- which is only
    // true if the shared load materialized one copy. Both must return to their baseline on close: sharing
    // makes the revision's pinning walk visit one surface twice, and an AddRef/Release pair that no longer
    // matches under that walk leaks (or, worse, frees a surface a live layer still points at).
    [Fact]
    public async Task OpenThenClose_SharedSurface_MaterializesOneCopy_AndBalancesThePool()
    {
        var (sharedStore, sharedRevision) = SharedRasterDoc();
        var (splitStore, splitRevision) = UnsharedRasterDoc();
        try
        {
            using var sharedFile = WriteDoc(sharedStore, sharedRevision);
            using var splitFile = WriteDoc(splitStore, splitRevision);

            long sharedDelta = await OpenCloseDeltaAsync(sharedFile);
            long splitDelta = await OpenCloseDeltaAsync(splitFile);

            Assert.Equal(TileFormat.Bgra8.BytesPerTile, splitDelta - sharedDelta);
        }
        finally
        {
            sharedRevision.Release();
            splitRevision.Release();
        }
    }

    // The identity map turns a repeated surface id into an aliased instance, so the id has to mean one
    // surface. A hostile manifest that uses a single id as both an Alpha8 mask and a Bgra8 raster is
    // describing two surfaces under one name and must be refused, not handed the mask's pixels as colour.
    [Fact]
    public async Task Read_SurfaceIdReferencedAtTwoShapes_IsRefused()
    {
        var raster = new DfpRasterDto
        {
            Id = 1,
            Name = "r",
            BlendMode = "Normal",
            SurfaceId = 0,
            Mask = new DfpMaskDto(0, 0, 0, 0, true, false),
        };
        var manifest = new DfpManifest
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

        using var ms = BuildDfp(manifest);
        await using var engine = NewEngine();

        var ex = await Assert.ThrowsAsync<MalformedFileException>(() =>
            new DfpReader().ReadAsync(ms, engine, null, TestContext.Current.CancellationToken)
        );
        Assert.Contains("referenced as both", ex.Message, StringComparison.Ordinal);
    }

    // Resident bytes the open added, asserting on the way through that close returns the pool to its
    // pre-open baseline.
    private static async Task<long> OpenCloseDeltaAsync(MemoryStream file)
    {
        await using var engine = NewEngine();
        file.Position = 0;

        long before = engine.Store.Pool.ResidentBytes;
        var doc = (
            await new DfpReader().ReadAsync(
                file,
                engine,
                null,
                TestContext.Current.CancellationToken
            )
        ).Document;
        long open = engine.Store.Pool.ResidentBytes;

        await engine.Documents.CloseAsync(doc.Id);
        Assert.Equal(before, engine.Store.Pool.ResidentBytes);
        return open - before;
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

    // The control for the accounting test: identical in every way except that the two layers own separate
    // surfaces, so it legitimately costs one more resident tile.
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

    // Placing the same image twice at two placements -- the natural way FR-DOC-12 produces sharing.
    private static (TileStore Store, DocumentRevision Revision) SharedPlacedDoc()
    {
        var store = TileStore.CreateForTests(1L << 30);
        var deltas = new List<TileDeltaSet>();
        var shared = TestDocs.Paint(store, new SizeI(300, 200), TileFormat.Bgra8, 0x6D, deltas);
        return (
            store,
            Finish(
                deltas,
                new PlacedLayer(
                    TestDocs.Common(1, "left"),
                    new PlacedContent { Source = shared, Transform = Matrix3x2D.Identity }
                ),
                new PlacedLayer(
                    TestDocs.Common(2, "right"),
                    new PlacedContent
                    {
                        Source = shared,
                        Transform = new Matrix3x2D(0.5, 0, 0, 0.5, 120, 60),
                    }
                )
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

    // ---- helpers -----------------------------------------------------------------------------------------

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static MemoryStream WriteDoc(
        TileStore store,
        DocumentRevision revision,
        DfpUnknownNodeSidecar? sidecar = null
    )
    {
        using var factory = new WicFactory();
        var ms = new MemoryStream();
        new DfpWriter(new WicEncoder(factory), store, new ColorEngine()).Write(
            ms,
            revision,
            new DfpSaveOptions(),
            sidecar,
            progress: null,
            CancellationToken.None
        );
        ms.Position = 0;
        return ms;
    }

    private static MemoryStream BuildDfp(DfpManifest manifest)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var e = zip.CreateEntry("mimetype", CompressionLevel.NoCompression).Open())
                e.Write("application/x-darkfoto"u8);
            using var m = zip.CreateEntry("manifest.json", CompressionLevel.Optimal).Open();
            System.Text.Json.JsonSerializer.Serialize(
                m,
                manifest,
                DfpJsonContext.Default.DfpManifest
            );
        }
        ms.Position = 0;
        return ms;
    }

    private static DfpManifest ReadManifest(MemoryStream file)
    {
        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        return System.Text.Json.JsonSerializer.Deserialize(
            DfpReader.ReadEntryCapped(zip.GetEntry("manifest.json")!, 1 << 24, "manifest.json"),
            DfpJsonContext.Default.DfpManifest
        )!;
    }

    private static void AssertSameEntries(MemoryStream first, MemoryStream second)
    {
        var a = InflateAll(first);
        var b = InflateAll(second);
        Assert.Equal(a.Keys, b.Keys);
        foreach (var (name, bytes) in a)
            Assert.True(bytes.AsSpan().SequenceEqual(b[name]), $"entry '{name}' differs");
    }

    private static Dictionary<string, byte[]> InflateAll(MemoryStream file)
    {
        file.Position = 0;
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        var map = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            using var stream = entry.Open();
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            map[entry.FullName] = buffer.ToArray();
        }
        return map;
    }
}
