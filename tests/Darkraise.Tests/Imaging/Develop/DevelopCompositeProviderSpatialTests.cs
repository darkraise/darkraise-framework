using Darkraise.Imaging.Color;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopCompositeProviderSpatialTests
{
    private const int S = TileFormat.TileSize;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DevelopParameters WithClarity(double clarity, double exposure = 0) =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = exposure },
            Presence = new PresenceSettings { Clarity = clarity },
        };

    private static DevelopParameters Everything =>
        DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.3 },
            Presence = new PresenceSettings { Clarity = 40, Dehaze = 30 },
            Detail = new DetailSettings
            {
                Sharpening = new SharpeningSettings { Amount = 80, Masking = 10 },
                NoiseReduction = new NoiseReductionSettings { Luminance = 40, Color = 30 },
            },
        };

    private static byte[] Render(DevelopTestHarness h, DevelopParameters p, int level, TileIndex tile)
    {
        var dst = new byte[S * S * 4];
        Assert.True(h.Provider.TryRenderLevelTile(h.RevisionWithDevelop(p), level, tile, dst));
        return dst;
    }

    [Fact]
    public void WithEveryNewControlAtZero_TheProviderIsTheRowLoop()
    {
        using var h = DevelopTestHarness.WithPaintedSource(768, 768);
        var p = DevelopParameters.Defaults with
        {
            Tone = new ToneSettings { ExposureEv = 0.4 },
            Detail = new DetailSettings { Sharpening = new SharpeningSettings { Radius = 2.5 } },
        };

        Assert.Equal(h.RenderSourceTileThroughPlan(p, new TileIndex(1, 1)), Render(h, p, 0, new TileIndex(1, 1)));
        Assert.Equal(0, h.Provider.CoarseBuildCount);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ASpatialControl_RendersWhatTheRendererDraws(int level)
    {
        using var h = DevelopTestHarness.WithPaintedSource(768, 768);
        var actual = Render(h, Everything, level, new TileIndex(0, 0));

        var plan = CompiledDevelopPlan.Compile(Everything, PixelDepth.Unorm8, Matrix3.SRgbToXyz);
        using var pyramid = h.CreateSourcePyramid();
        var coarse = CoarsePass.Build(plan, pyramid, new PlanePool(), Ct);
        var expected = new byte[S * S * 4];
        SpatialTileRenderer.RenderTile(plan, pyramid, coarse, level, new TileIndex(0, 0), expected, new PlanePool(), Ct);

        Assert.Equal(expected, actual);
        if (level == 0)
            Assert.NotEqual(h.RenderSourceTileThroughPlan(Everything, new TileIndex(0, 0)), actual);
    }

    [Fact]
    public void TheCoarseResult_RebuildsOnlyForWhatItReads()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var p = WithClarity(30);
        var tile = new TileIndex(0, 0);

        Render(h, p, 0, tile);
        Assert.Equal(1, h.Provider.CoarseBuildCount);

        Render(h, p with { Tone = p.Tone with { Contrast = 40 } }, 0, tile);
        Render(h, p with { Hsl = new HslSettings { Red = new HslBand { Hue = 5 } } }, 0, tile);
        Render(h, p with { Presence = p.Presence with { Vibrance = 20 } }, 0, tile);
        Render(h, p with { Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 50 } } }, 0, tile);
        Assert.Equal(1, h.Provider.CoarseBuildCount);

        Render(h, WithClarity(30, exposure: 1), 0, tile);
        Assert.Equal(2, h.Provider.CoarseBuildCount);
        Render(h, WithClarity(45, exposure: 1), 0, tile);
        Assert.Equal(3, h.Provider.CoarseBuildCount);
    }

    [Fact]
    public void TwoAlternatingRevisions_DoNotRebuild()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var a = WithClarity(30);
        var b = WithClarity(30, exposure: 1);
        var tile = new TileIndex(0, 0);

        Render(h, a, 0, tile);
        Render(h, b, 0, tile);
        Render(h, a, 0, tile);
        Render(h, b, 0, tile);

        Assert.Equal(2, h.Provider.CoarseBuildCount);
    }

    [Fact]
    public void SharpeningAlone_BuildsNoCoarseResult()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        Render(
            h,
            DevelopParameters.Defaults with
            {
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 80 } },
            },
            0,
            new TileIndex(0, 0)
        );
        Assert.Equal(0, h.Provider.CoarseBuildCount);
    }

    [Fact]
    public void ConcurrentTiles_BuildTheCoarseResultOnce()
    {
        using var h = DevelopTestHarness.WithPaintedSource(768, 768);
        var p = WithClarity(50);
        // The harness builds its provider lazily; build it here, or racing threads could each build
        // their own and hide a double coarse build.
        _ = h.Provider;

        Parallel.For(0, 9, i => Render(h, p, 0, new TileIndex(i % 3, i / 3)));

        Assert.Equal(1, h.Provider.CoarseBuildCount);
    }

    [Fact]
    public void TextureAndTheSubSliders_RebuildNoCoarseResult()
    {
        using var h = DevelopTestHarness.WithPaintedSource(512, 512);
        var tile = new TileIndex(0, 0);
        Render(h, WithClarity(30), 0, tile);
        Assert.Equal(1, h.Provider.CoarseBuildCount);

        var textured = WithClarity(30) with
        {
            Presence = new PresenceSettings { Clarity = 30, Texture = 60 },
            Detail = new DetailSettings
            {
                NoiseReduction = new NoiseReductionSettings
                {
                    Luminance = 20,
                    LuminanceDetail = 10,
                    ColorSmoothness = 90,
                },
            },
        };
        Render(h, textured, 0, tile);

        Assert.Equal(1, h.Provider.CoarseBuildCount);
    }
}
