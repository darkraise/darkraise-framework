using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Clipboard;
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

    private static readonly (byte B, byte G, byte R, byte A) OpaqueBlack = (0, 0, 0, 255);
    private static readonly (byte B, byte G, byte R, byte A) OpaqueWhite = (255, 255, 255, 255);
    private static readonly (byte B, byte G, byte R, byte A) Transparent = (0, 0, 0, 0);

    /// <summary>A document whose background holds <paramref name="pixel"/>'s straight BGRA at each point.</summary>
    private static async Task<Document> NewPaintedDocumentAsync(
        EngineRuntime engine,
        int width,
        int height,
        Func<int, int, (byte B, byte G, byte R, byte A)> pixel
    )
    {
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var (b, g, r, a) = pixel(x, y);
            int o = ((y * width) + x) * 4;
            bgra[o] = b;
            bgra[o + 1] = g;
            bgra[o + 2] = r;
            bgra[o + 3] = a;
        }
        var size = new SizeI(width, height);
        using var decoded = await engine.Clipboard.DecodeAsync(
            new ClipboardPixels(
                ClipboardFormat.Png,
                global::Darkraise.Imaging.Testing.PngBuilder.FromBgra8(bgra, size),
                ImmutableArray<string>.Empty
            ),
            Ct
        );
        return await engine.Documents.CreateFromSurfaceAsync(decoded.Surface!, 72, ColorDepth.Bpc8, ColorProfileId.SRgb, Ct);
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
    public async Task ABoxThatStraddlesATileEdge_AveragesThePixelsOnBothSides()
    {
        await using var engine = NewEngine();
        // One row, so no pyramid level halves it and the render reads level 0 across three tiles. Three boxes 200
        // columns wide; the middle one spans the tile edge at x = 256 and is half black, half white.
        var document = await NewPaintedDocumentAsync(engine, 600, 1, (x, _) => x < 300 ? OpaqueBlack : OpaqueWhite);

        var thumbnail = await document.RenderCompositeThumbnailAsync(3, Ct);

        Assert.Equal((3, 1), (thumbnail.Width, thumbnail.Height));
        byte[] expected = [0, 0, 0, 255, 128, 128, 128, 255, 255, 255, 255, 255];
        Assert.Equal(expected, thumbnail.Bgra.ToArray());
    }

    [Fact]
    public async Task AHalfTransparentAverage_KeepsItsColour_AndHalvesItsAlpha()
    {
        await using var engine = NewEngine();
        // One row keeps the render on level 0, where every column is averaged with the same weight.
        var document = await NewPaintedDocumentAsync(engine, 600, 1, (x, _) => x < 300 ? OpaqueWhite : Transparent);

        var thumbnail = await document.RenderCompositeThumbnailAsync(1, Ct);

        Assert.Equal((1, 1), (thumbnail.Width, thumbnail.Height));
        byte[] expected = [255, 255, 255, 128];
        Assert.Equal(expected, thumbnail.Bgra.ToArray());
    }

    [Theory]
    [InlineData(ColorDepth.Bpc8)]
    [InlineData(ColorDepth.Bpc16)]
    public async Task ASeeThroughColour_IsNotBrightened(ColorDepth depth)
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 300, 300, BackgroundFill.Color(0x80646464), depth);

        AssertEveryPixel(await document.RenderCompositeThumbnailAsync(32, Ct), 100, 100, 100, 128);
    }

    // Through a level of the pyramid (2x2 boxes of one column of each) and straight from the pixels.
    [Theory]
    [InlineData(32)]
    [InlineData(16)]
    public async Task HalfTransparentColumns_KeepTheirColour_InTheCompositeAndTheLayerThumbnail(int maxSize)
    {
        await using var engine = NewEngine();
        var document = await NewPaintedDocumentAsync(
            engine,
            64,
            64,
            (x, _) => x % 2 == 0 ? ((byte)30, (byte)200, (byte)90, (byte)255) : Transparent
        );

        AssertEveryPixel(await document.RenderCompositeThumbnailAsync(maxSize, Ct), 30, 200, 90, 128);
        var layer = document.CurrentRevision.Root.Children[0].Id;
        AssertEveryPixel(await document.Thumbnails.RenderLayerThumbnailAsync(layer, maxSize, Ct), 30, 200, 90, 127);
    }

    [Fact]
    public async Task ARenderCancelledOnceItHasStarted_Throws()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 600, 600, BackgroundFill.White);
        using var cancel = new CancellationTokenSource();
        bool started = false;
        // Runs inside the render on its pool thread, after Task.Run has already checked the token.
        document.BetweenStampAndPinForTests = () =>
        {
            document.BetweenStampAndPinForTests = null;
            started = true;
            cancel.Cancel();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => document.RenderCompositeThumbnailAsync(64, cancel.Token));
        Assert.True(started);
    }

    [Fact]
    public async Task AMaxSizeBelowOne_IsRefused()
    {
        await using var engine = NewEngine();
        var document = await NewDocumentAsync(engine, 10, 10, BackgroundFill.White);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => document.RenderCompositeThumbnailAsync(0, Ct));
    }
}
