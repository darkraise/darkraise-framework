using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Documents;

public sealed class CompositeThumbnailTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDocumentAsync(
        EngineRuntime engine,
        int width,
        int height,
        BackgroundFill fill,
        ColorDepth depth = ColorDepth.Bpc8
    ) => engine.Documents.CreateAsync(new SizeI(width, height), 72, depth, ColorProfileId.SRgb, fill, Ct);

    private static void AssertEveryPixel(ThumbnailBitmap thumbnail, byte b, byte g, byte r, byte a)
    {
        var bgra = thumbnail.Bgra.Span;
        for (int i = 0; i < thumbnail.Width * thumbnail.Height; i++)
        {
            Assert.Equal(b, bgra[i * 4]);
            Assert.Equal(g, bgra[(i * 4) + 1]);
            Assert.Equal(r, bgra[(i * 4) + 2]);
            Assert.Equal(a, bgra[(i * 4) + 3]);
        }
    }

    [Fact]
    public async Task ALandscapeDocumentAcrossSeveralTiles_FitsItsLongEdgeToMaxSize()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 1000, 500, BackgroundFill.White);

        var thumbnail = await document.RenderCompositeThumbnailAsync(64, Ct);

        Assert.True(thumbnail.HasContent);
        Assert.Equal(64, thumbnail.Width);
        Assert.Equal(32, thumbnail.Height);
        Assert.Equal(64 * 32 * 4, thumbnail.Bgra.Length);
        AssertEveryPixel(thumbnail, 255, 255, 255, 255);
    }

    [Fact]
    public async Task APortraitDocument_KeepsItsAspect()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 300, 600, BackgroundFill.White);

        var thumbnail = await document.RenderCompositeThumbnailAsync(64, Ct);

        Assert.Equal(32, thumbnail.Width);
        Assert.Equal(64, thumbnail.Height);
    }

    [Fact]
    public async Task ADocumentSmallerThanMaxSize_IsNotEnlarged()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 40, 20, BackgroundFill.White);

        var thumbnail = await document.RenderCompositeThumbnailAsync(64, Ct);

        Assert.Equal(40, thumbnail.Width);
        Assert.Equal(20, thumbnail.Height);
    }

    [Fact]
    public async Task ASixteenBitDocument_KeepsItsColour()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 300, 300, BackgroundFill.Color(0xFF204060), ColorDepth.Bpc16);

        var thumbnail = await document.RenderCompositeThumbnailAsync(32, Ct);

        AssertEveryPixel(thumbnail, 0x60, 0x40, 0x20, 0xFF);
    }

    [Fact]
    public async Task ATransparentDocument_StaysTransparent()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 100, 100, BackgroundFill.Transparent);

        var thumbnail = await document.RenderCompositeThumbnailAsync(32, Ct);

        AssertEveryPixel(thumbnail, 0, 0, 0, 0);
    }

    [Fact]
    public async Task ARepeatedThumbnail_ReadsOneCachedPyramidTile_NotEveryFullResolutionTile()
    {
        await using var engine = NewEngine();
        // 8 x 8 level-0 tiles; a 64 px thumbnail is exactly level 5, one tile.
        var document = await NewDocumentAsync(engine, 2048, 2048, BackgroundFill.White);
        await document.RenderCompositeThumbnailAsync(64, Ct);
        long before = engine.Diagnostics.CompositeCacheHits + engine.Diagnostics.TilesRecomposited;

        var thumbnail = await document.RenderCompositeThumbnailAsync(64, Ct);

        Assert.Equal(1, engine.Diagnostics.CompositeCacheHits + engine.Diagnostics.TilesRecomposited - before);
        Assert.Equal((64, 64), (thumbnail.Width, thumbnail.Height));
        AssertEveryPixel(thumbnail, 255, 255, 255, 255);
    }

    [Fact]
    public async Task ACancelledRender_Throws()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 600, 600, BackgroundFill.White);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            document.RenderCompositeThumbnailAsync(64, cancelled.Token)
        );
    }

    [Fact]
    public async Task AMaxSizeBelowOne_IsRefused()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 10, 10, BackgroundFill.White);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => document.RenderCompositeThumbnailAsync(0, Ct));
    }
}
