using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

/// <summary>
/// DocumentManager.CreateFromSurfaceAsync — the engine seam New From Clipboard creates a document
/// through (FR-INT-03). Every case here drives a real decoded clipboard surface, because the whole
/// point of the method is adopting one instead of filling a uniform.
/// </summary>
public sealed class CreateFromSurfaceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<ClipboardDecodeResult> DecodePngAsync(
        EngineRuntime engine,
        byte[] bgra,
        SizeI size
    ) =>
        engine.Clipboard.DecodeAsync(
            new ClipboardPixels(
                ClipboardFormat.Png,
                PngBuilder.FromBgra8(bgra, size),
                ImmutableArray<string>.Empty
            ),
            Ct
        );

    // 600 rows: a fixture under 256 rows runs every ingest band loop exactly once at y = 0, where a
    // per-band offset bug evaluates to zero and disappears (established while executing S7-02b).
    private static readonly SizeI TallSize = new(64, 600);

    [Fact]
    public async Task CreateFromSurface_SizesTheCanvasToTheSuppliedSurface()
    {
        await using var engine = NewEngine();
        using var decoded = await DecodePngAsync(
            engine,
            SyntheticImage.Bgra8(TallSize.Width, TallSize.Height, seed: 9),
            TallSize
        );

        var document = await engine.Documents.CreateFromSurfaceAsync(
            decoded.Surface!,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            Ct
        );

        Assert.Equal(TallSize, document.CurrentRevision.CanvasSize);
        var layer = Assert.IsType<RasterLayer>(
            Assert.Single(document.CurrentRevision.Root.Children)
        );
        Assert.Equal("Background", layer.Name);
        Assert.Equal(new PointI(0, 0), layer.Offset);
        Assert.Equal(TallSize, layer.Surface.Size);
    }

    [Fact]
    public async Task CreateFromSurface_AdoptsTheSuppliedPixels_AcrossEveryIngestBand()
    {
        await using var engine = NewEngine();
        byte[] pixels = SyntheticImage.Bgra8(TallSize.Width, TallSize.Height, seed: 9);
        using var decoded = await DecodePngAsync(engine, pixels, TallSize);

        var document = await engine.Documents.CreateFromSurfaceAsync(
            decoded.Surface!,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            Ct
        );

        var layer = (RasterLayer)document.CurrentRevision.Root.Children[0];
        // Band 0, band 1 and band 2: a document filled from a uniform instead of the supplied surface
        // still has the right size, so only a pixel read can see it.
        AssertPixel(layer.Surface, pixels, TallSize, 0, 0);
        AssertPixel(layer.Surface, pixels, TallSize, 17, 300);
        AssertPixel(layer.Surface, pixels, TallSize, 63, 599);
    }

    [Fact]
    public async Task CreateFromSurface_CarriesPpiDepthAndProfile()
    {
        await using var engine = NewEngine();
        // Deliberately not sRGB: a profile hardcoded inside the engine seam fails here.
        var profile = new ColorProfileId("Display P3");
        using var decoded = await DecodePngAsync(
            engine,
            SyntheticImage.Bgra8(16, 16, seed: 2),
            new SizeI(16, 16)
        );

        var document = await engine.Documents.CreateFromSurfaceAsync(
            decoded.Surface!,
            144.0,
            ColorDepth.Bpc8,
            profile,
            Ct
        );

        Assert.Equal(144.0, document.CurrentRevision.Ppi);
        Assert.Equal(ColorDepth.Bpc8, document.CurrentRevision.Depth);
        Assert.Equal(profile, document.CurrentRevision.Profile);
        Assert.Equal(TileFormat.Bgra8, document.CurrentRevision.Format);
    }

    [Fact]
    public async Task CreateFromSurface_RegistersTheDocument_AndRaisesOpened()
    {
        await using var engine = NewEngine();
        var opened = new List<Document>();
        engine.Documents.Changed += (_, e) =>
        {
            if (e.Change == DocumentLifecycle.Opened)
                opened.Add(e.Document);
        };
        using var decoded = await DecodePngAsync(
            engine,
            SyntheticImage.Bgra8(16, 16, seed: 3),
            new SizeI(16, 16)
        );

        var document = await engine.Documents.CreateFromSurfaceAsync(
            decoded.Surface!,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            Ct
        );

        Assert.Same(document, Assert.Single(engine.Documents.OpenDocuments));
        Assert.Same(document, Assert.Single(opened));
    }

    /// <summary>
    /// The ownership contract written above ClipboardDecodeResult: the decoded surface arrives with every
    /// tile at refcount 1, the revision constructor AddRefs the adopted tree, and the caller then disposes
    /// the result exactly once to drop the transient reference. Only pool accounting can see either half
    /// of that going wrong — a document comes back regardless.
    /// </summary>
    [Fact]
    public async Task CreateFromSurface_AdoptsTheTiles_ThenSurvivesTheCallersSingleRelease()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        var decoded = await DecodePngAsync(
            engine,
            SyntheticImage.Bgra8(TallSize.Width, TallSize.Height, seed: 4),
            TallSize
        );
        long afterDecode = pool.ResidentBytes;
        Assert.True(afterDecode > 0, "a decoded surface must hold real tile buffers");

        var document = await engine.Documents.CreateFromSurfaceAsync(
            decoded.Surface!,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            Ct
        );

        decoded.Dispose(); // the one release the contract requires, after the adoption
        Assert.Equal(afterDecode, pool.ResidentBytes); // the revision is now the sole owner

        // The adopted tiles are still readable after that release: a double-free shows up here.
        using (
            var lease = ((RasterLayer)document.CurrentRevision.Root.Children[0]).Surface.ReadTile(
                new TileIndex(0, 1)
            )
        )
        {
            Assert.Equal(TileFormat.Bgra8.BytesPerTile, lease.Pixels.Length);
        }

        await engine.Documents.CloseAsync(document.Id);
        Assert.Equal(0, pool.ResidentBytes); // no leak: closing the document frees everything
    }

    [Fact]
    public async Task CreateFromSurface_RejectsADepthThatContradictsTheSurfaceFormat()
    {
        await using var engine = NewEngine();
        using var decoded = await DecodePngAsync(
            engine,
            SyntheticImage.Bgra8(16, 16, seed: 5),
            new SizeI(16, 16)
        );

        // A Bgra8 surface tagged Bpc16 would leave DocumentRevision.Format disagreeing with every tile
        // in the tree — a silent wrong answer, not a crash, so it is rejected at the seam.
        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await engine.Documents.CreateFromSurfaceAsync(
                decoded.Surface!,
                72.0,
                ColorDepth.Bpc16,
                ColorProfileId.SRgb,
                Ct
            )
        );
    }

    /// <summary>
    /// Changed is a public event, so an app subscriber can throw after the revision constructor has
    /// AddRef'd every adopted tile. Nothing else can free those tiles afterwards — the caller's own
    /// release drops only the transient reference — so the failed adoption must roll itself back.
    /// </summary>
    [Fact]
    public async Task CreateFromSurface_WhenAnOpenedSubscriberThrows_LeavesNoTilesBehind()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        var decoded = await DecodePngAsync(
            engine,
            SyntheticImage.Bgra8(TallSize.Width, TallSize.Height, seed: 7),
            TallSize
        );
        long afterDecode = pool.ResidentBytes;
        Assert.True(afterDecode > 0, "a decoded surface must hold real tile buffers");
        engine.Documents.Changed += (_, e) =>
        {
            if (e.Change == DocumentLifecycle.Opened)
                throw new InvalidOperationException("a subscriber refused the new document");
        };

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await engine.Documents.CreateFromSurfaceAsync(
                decoded.Surface!,
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                Ct
            )
        );

        Assert.Equal(afterDecode, pool.ResidentBytes); // still the caller's, not yet released
        decoded.Dispose(); // the caller's single release — the only reference that should remain
        Assert.Equal(0, pool.ResidentBytes);
        // Nothing half-registered: a document left in the manager would hand out a released revision.
        Assert.Empty(engine.Documents.OpenDocuments);
    }

    /// <summary>
    /// The public TileSurface.CreateUniform overload yields a surface with no store, and a surface from
    /// another runtime carries buffer handles into a foreign pool. Both survive adoption and only fail at
    /// the first render — as a null reference or as another document's pixels — so the seam rejects them.
    /// </summary>
    [Fact]
    public async Task CreateFromSurface_RejectsASurfaceThatIsNotThisRuntimes()
    {
        await using var engine = NewEngine();
        var foreign = TileSurface.CreateUniform(new SizeI(64, 64), TileFormat.Bgra8, 0);

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await engine.Documents.CreateFromSurfaceAsync(
                foreign,
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                Ct
            )
        );
    }

    [Fact]
    public async Task CreateFromSurface_RejectsANullSurface()
    {
        await using var engine = NewEngine();

        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await engine.Documents.CreateFromSurfaceAsync(
                null!,
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                Ct
            )
        );
    }

    private static void AssertPixel(TileSurface surface, byte[] pixels, SizeI size, int x, int y)
    {
        // Tiles are 256 square regardless of image width, so the band index is y / 256 and the row
        // offset inside the tile is (y % 256) * 256 * bytesPerPixel.
        using var lease = surface.ReadTile(
            new TileIndex(x / TileFormat.TileSize, y / TileFormat.TileSize)
        );
        int tileOffset =
            ((y % TileFormat.TileSize) * TileFormat.TileSize + (x % TileFormat.TileSize)) * 4;
        int srcOffset = (y * size.Width + x) * 4;
        for (int c = 0; c < 4; c++)
            Assert.Equal(pixels[srcOffset + c], lease.Pixels[tileOffset + c]);
    }
}
