using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Imaging.Tiles;
using Darkraise.Imaging.Transforms.Commands;
using Xunit;

namespace Darkraise.Imaging.Tests.Selections;

// No selection-painting command exists yet at Stage 4 (S3 adds only the four global commands), so
// tests that need a pre-existing partial/uniform Active mask build the initial revision directly
// (mirroring DocumentManager.CreateAsync) and wrap it in a Document via the internal ctor.
file static class TestDoc
{
    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    public static async Task<Document> CreateAsync(int width, int height)
    {
        var engine = NewEngine();
        return await engine.Documents.CreateAsync(
            new SizeI(width, height),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            TestContext.Current.CancellationToken
        );
    }

    public static (EngineRuntime Engine, Document Document) CreateWithSelection(int width, int height, MaskSurface mask)
    {
        var engine = NewEngine();
        var size = new SizeI(width, height);
        var format = ColorMapping.ToTileFormat(ColorDepth.Bpc8);
        var content = TileSurface.CreateUniform(
            size,
            format,
            ColorMapping.ResolveFill(BackgroundFill.White, format),
            engine.Store
        );
        var background = new RasterLayer(
            new LayerCommon(
                new LayerId(1),
                "Background",
                true,
                1f,
                1f,
                BlendMode.Normal,
                LayerLocks.None,
                false,
                null,
                LayerEffectStack.Empty,
                0
            ),
            content,
            new PointI(0, 0)
        );
        var root = GroupLayer.NewRoot(size).WithChildren(ImmutableArray.Create<LayerNode>(background));
        var selection = new DocumentSelection(SelectionState.FromMask(mask, 1), null, null);
        var rev0 = new DocumentRevision(
            new RevisionId(0),
            size,
            72.0,
            ColorDepth.Bpc8,
            DocumentColorType.Rgb,
            ColorProfileId.SRgb,
            root,
            ImmutableArray<AlphaChannel>.Empty,
            ImmutableArray<Guide>.Empty,
            DocumentMetadata.Empty,
            selection,
            null,
            0
        );
        return (engine, new Document(engine, DocumentId.New(), rev0));
    }
}

public sealed class GlobalSelectionCommandTests
{
    [Fact]
    public async Task SelectAll_ThenInvert_ThenDeselect_Reselect_RoundTrips()
    {
        var doc = await TestDoc.CreateAsync(256, 256);
        await using var engine = doc.Runtime;
        await doc.ExecuteAsync(new SelectAllCommand(), null, TestContext.Current.CancellationToken);
        Assert.True(doc.CurrentRevision.Selection.Active.IsActive);

        await doc.ExecuteAsync(new InvertSelectionCommand(), null, TestContext.Current.CancellationToken); // all -> empty coverage
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive); // all-zero auto-deselects (doc 04 warnings-not-errors)

        await doc.ExecuteAsync(new SelectAllCommand(), null, TestContext.Current.CancellationToken);
        await doc.ExecuteAsync(new DeselectCommand(), null, TestContext.Current.CancellationToken);
        Assert.NotNull(doc.CurrentRevision.Selection.Stored);
        var r = await doc.ExecuteAsync(new ReselectCommand(), null, TestContext.Current.CancellationToken);
        Assert.True(r.Succeeded && doc.CurrentRevision.Selection.Active.IsActive);
    }

    [Fact]
    public async Task Reselect_WithNothingStored_FailsTyped()
    {
        var doc = await TestDoc.CreateAsync(64, 64);
        await using var engine = doc.Runtime;
        var r = await doc.ExecuteAsync(new ReselectCommand(), null, TestContext.Current.CancellationToken);
        Assert.False(r.Succeeded);
        Assert.Equal(nameof(InvalidSelectionOperationException), r.Failure!.Code);
    }

    [Fact]
    public async Task Deselect_WithNothingActive_IsTrueNoOp()
    {
        var doc = await TestDoc.CreateAsync(64, 64);
        await using var engine = doc.Runtime;
        var before = doc.CurrentRevision;
        var r = await doc.ExecuteAsync(new DeselectCommand(), null, TestContext.Current.CancellationToken);
        Assert.True(r.Succeeded);
        Assert.Same(before, doc.CurrentRevision); // no publish happened: same revision instance
        Assert.False(doc.CurrentRevision.Selection.Active.IsActive);
    }

    [Fact]
    public async Task SelectAll_AfterADeselect_TakesAVersionNoEarlierSelectionHad()
    {
        var doc = await TestDoc.CreateAsync(64, 64);
        await using var engine = doc.Runtime;
        var ct = TestContext.Current.CancellationToken;
        await doc.ExecuteAsync(new SelectAllCommand(), null, ct);
        ulong first = doc.CurrentRevision.Selection.Active.Version;

        await doc.ExecuteAsync(new DeselectCommand(), null, ct);
        await doc.ExecuteAsync(new SelectAllCommand(), null, ct);

        ulong second = doc.CurrentRevision.Selection.Active.Version;
        Assert.True(second > first, $"Select All after a deselect took version {second}; the first one had {first}");
    }

    [Fact]
    public async Task TransformedAndNewSelections_NeverShareAVersion()
    {
        var doc = await TestDoc.CreateAsync(64, 64);
        await using var engine = doc.Runtime;
        var ct = TestContext.Current.CancellationToken;
        var versions = new List<ulong>();

        async Task SelectRect(double x)
        {
            await doc.ExecuteAsync(
                new SetSelectionShapeCommand(new RectangleShape(new RectD(x, 8, 16, 16)), SelectionCombineMode.Replace),
                null,
                ct
            );
            versions.Add(doc.CurrentRevision.Selection.Active.Version);
        }

        async Task Flip()
        {
            await doc.ExecuteAsync(new FlipCanvasCommand(FlipAxis.Horizontal), null, ct);
            versions.Add(doc.CurrentRevision.Selection.Active.Version);
        }

        await SelectRect(4);
        await Flip();
        await doc.ExecuteAsync(new DeselectCommand(), null, ct);
        await SelectRect(32);
        await Flip();

        Assert.True(versions.Distinct().Count() == versions.Count, $"versions {string.Join(", ", versions)}");
    }

    [Fact]
    public async Task Invert_OfUniformMask_StaysUniform_EveryTile()
    {
        var size = new SizeI(512, 512);
        var mask = MaskSurface.CreateUniform(size, 128);
        var (engine, doc) = TestDoc.CreateWithSelection(512, 512, mask);
        try
        {
            var r = await doc.ExecuteAsync(new InvertSelectionCommand(), null, TestContext.Current.CancellationToken);
            Assert.True(r.Succeeded);

            var inverted = doc.CurrentRevision.Selection.Active.Mask;
            var (tilesX, tilesY) = TileMath.TileCount(size);
            for (int ty = 0; ty < tilesY; ty++)
            for (int tx = 0; tx < tilesX; tx++)
            {
                Assert.True(inverted.Surface.TryGetUniform(new TileIndex(tx, ty), out var v));
                Assert.Equal(127ul, v);
            }
        }
        finally
        {
            await doc.CloseAsync();
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task Invert_OfPartialTile_MatchesPerPixelMath_AndReleasesTileOnClose()
    {
        var store = TileStore.CreateForTests(64L * 1024 * 1024);
        var src = MaskSurface.CreateUniform(new SizeI(256, 256), 0);
        using var w = new SurfaceWriter(src.Surface, store);
        var span = w.GetTileSpan(new TileIndex(0, 0));
        // Left half at 200, right half at 55: non-uniform, so Invert must take the per-pixel path
        // rather than the uniform-tile fast path (SetUniform).
        for (int y = 0; y < 256; y++)
        for (int x = 0; x < 256; x++)
            span[(y * 256) + x] = x < 128 ? (byte)200 : (byte)55;
        var painted = w.Complete(out var paintDelta);
        paintDelta.Dispose(); // release the uniform pre-image; keep the After ref so the mask stays live
        var mask = MaskSurface.FromSurface(painted);

        var (engine, doc) = TestDoc.CreateWithSelection(256, 256, mask);
        try
        {
            var r = await doc.ExecuteAsync(new InvertSelectionCommand(), null, TestContext.Current.CancellationToken);
            Assert.True(r.Succeeded);

            var inverted = doc.CurrentRevision.Selection.Active.Mask;
            using var lease = inverted.Surface.ReadTile(new TileIndex(0, 0));
            Assert.Equal(55, lease.Pixels[0]); // 255 - 200
            Assert.Equal(200, lease.Pixels[128]); // 255 - 55
        }
        finally
        {
            await doc.CloseAsync(); // releases the current revision, including the freshly-inverted tile
            Assert.Equal(0, engine.Store.Pool.ResidentBytes); // no leaked buffer from the invert writer
            await engine.DisposeAsync();
        }
    }
}
