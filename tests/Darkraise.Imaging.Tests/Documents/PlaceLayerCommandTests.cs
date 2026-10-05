using System.Linq;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Tests.Formats;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

// FR-FILE-13, engine half: PlaceLayerCommand turns a loaded source surface into a placed layer on a live
// document. Two things it owns rather than its caller — the layer id, minted through ctx.NewLayerId (the
// only allocator that cannot collide with an existing node), and the placement matrix, derived from the
// revision's OWN canvas under the write gate so it can never be fitted to a canvas the document has since
// left. The fixtures are non-square in both the source and the canvas and the source is never
// canvas-sized, so an argument swap, an axis swap or a dropped derivation each has something to fail on.
public sealed class PlaceLayerCommandTests
{
    private static readonly SizeI Canvas = new(256, 200);
    private static readonly long TileBytes = TileFormat.Bgra8.BytesPerTile;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDocAsync(EngineRuntime engine) =>
        engine.Documents.CreateAsync(
            Canvas,
            72.0,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.Transparent,
            Ct
        );

    private static TileSurface Uniform(EngineRuntime engine, SizeI size) =>
        TileSurface.CreateUniform(size, TileFormat.Bgra8, 0ul, engine.Store);

    private static PlacedLayer TopPlaced(Document doc) =>
        (PlacedLayer)doc.CurrentRevision.Root.Children[^1];

    private static async Task<string> WritePngAsync(byte[] bgra, SizeI size)
    {
        string path = Path.Combine(Path.GetTempPath(), $"df-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, PngBuilder.FromBgra8(bgra, size), Ct);
        return path;
    }

    // ── Structure: one layer, above the top, over the very surface it was handed ──────────────────

    [Fact]
    public async Task Place_InsertsOnePlacedLayerAboveTheTop_CarryingTheSourceInstance()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);
        var source = Uniform(engine, new SizeI(512, 280));

        var result = await doc.ExecuteAsync(new PlaceLayerCommand(source, "kitten"), null, Ct);

        Assert.True(result.Succeeded);
        var children = doc.CurrentRevision.Root.Children; // bottom -> top
        Assert.Equal(2, children.Length);
        Assert.IsType<RasterLayer>(children[0]); // the background stayed underneath
        var placed = Assert.IsType<PlacedLayer>(children[1]);
        Assert.Equal("kitten", placed.Name);
        Assert.True(placed.IsVisible);
        Assert.Same(source, placed.Content.Source); // adopted, never resampled into a copy
    }

    // ── Centre-and-fit, derived by hand from s = min(1, min(cw/sw, ch/sh)), t = (canvas - source*s)/2 ──

    // 512x280 into 256x200 -> s = min(1, min(0.5, 0.714...)) = 0.5, scaled 256x140, so tx = 0 and
    // ty = (200 - 140)/2 = 30. Swapping the two arguments would instead give s = 1, tx = 128, ty = 40,
    // so the order in which the command passes source and canvas is discriminated here too.
    [Fact]
    public async Task Place_ALargerSource_IsFittedAndCentredAgainstTheDocumentCanvas()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);

        await doc.ExecuteAsync(
            new PlaceLayerCommand(Uniform(engine, new SizeI(512, 280)), "kitten"),
            null,
            Ct
        );

        Assert.Equal(new Matrix3x2D(0.5, 0, 0, 0.5, 0, 30), TopPlaced(doc).Content.Transform);
    }

    // 64x80 into 256x200 -> never upscaled, so s = 1 with tx = (256 - 64)/2 = 96 and
    // ty = (200 - 80)/2 = 60. Both translations are non-zero and unequal, so a dropped translation and
    // an x/y swap both fail here — which the fitted case above cannot see, since its fitting axis
    // centres at zero.
    [Fact]
    public async Task Place_ASmallerSource_IsCentredAtScaleOne()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);

        await doc.ExecuteAsync(
            new PlaceLayerCommand(Uniform(engine, new SizeI(64, 80)), "stamp"),
            null,
            Ct
        );

        Assert.Equal(new Matrix3x2D(1, 0, 0, 1, 96, 60), TopPlaced(doc).Content.Transform);
    }

    // ── Ids come from the chain, so two placements can never name the same layer ──────────────────

    [Fact]
    public async Task Place_MintsAFreshIdPerCall_SoTwoPlacementsNeverCollide()
    {
        await using var engine = NewEngine();
        var doc = await NewDocAsync(engine);

        await doc.ExecuteAsync(
            new PlaceLayerCommand(Uniform(engine, new SizeI(64, 80)), "one"),
            null,
            Ct
        );
        await doc.ExecuteAsync(
            new PlaceLayerCommand(Uniform(engine, new SizeI(96, 40)), "two"),
            null,
            Ct
        );

        var children = doc.CurrentRevision.Root.Children;
        Assert.Equal(3, children.Length);
        Assert.Equal(3, children.Select(c => c.Id).Distinct().Count());
        // A collision would not throw: FindLayer resolves by id and would silently answer with whichever
        // node the walk reaches first, so the second placement would be unreachable by its own id.
        Assert.Same(children[1], doc.CurrentRevision.FindLayer(children[1].Id));
        Assert.Same(children[2], doc.CurrentRevision.FindLayer(children[2].Id));
    }

    // ── Ownership: the adopting revision AddRefs, so the loader's transient reference must be dropped ──

    [Fact]
    public async Task LoadPlaceDisposeThenClose_ReturnsThePoolToBaseline()
    {
        await using var engine = NewEngine();
        var pool = engine.Store.Pool;
        Assert.Equal(0, pool.ResidentBytes);

        var sourceSize = new SizeI(512, 280); // 2 x 2 tiles, every one materialised by the decode
        string path = await WritePngAsync(
            SyntheticImage.Bgra8(sourceSize.Width, sourceSize.Height, seed: 11),
            sourceSize
        );
        try
        {
            var doc = await NewDocAsync(engine);
            Assert.Equal(0, pool.ResidentBytes); // a transparent background allocates no tile buffers

            var loaded = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);
            Assert.Equal(4 * TileBytes, pool.ResidentBytes);

            var result = await doc.ExecuteAsync(
                new PlaceLayerCommand(loaded.Surface, "kitten"),
                null,
                Ct
            );
            Assert.True(result.Succeeded);

            loaded.Dispose(); // the revision AddRef'd during Apply; this drops the loader's own ref
            Assert.Equal(4 * TileBytes, pool.ResidentBytes); // the document is now sole owner

            await engine.Documents.CloseAsync(doc.Id);
            Assert.Equal(0, pool.ResidentBytes); // ...and it held exactly one reference
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ── Caller errors surface where the caller can see them ───────────────────────────────────────

    [Fact]
    public void Construct_WithNoSourceOrNoName_IsRejectedAtTheCallSite()
    {
        var surface = TileSurface.CreateUniform(new SizeI(4, 4), TileFormat.Bgra8, 0ul);
        Assert.Throws<ArgumentNullException>(() => new PlaceLayerCommand(null!, "x"));
        Assert.Throws<ArgumentException>(() => new PlaceLayerCommand(surface, ""));
    }
}
