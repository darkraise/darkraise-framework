using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class CoarseResultTests
{
    private static void Near(float expected, float actual, float tolerance) =>
        Assert.True(
            MathF.Abs(expected - actual) <= tolerance,
            $"{actual} is not within {tolerance} of {expected}"
        );

    [Theory]
    [InlineData(6000, 4000, 3)]
    [InlineData(600, 400, 0)]
    [InlineData(768, 500, 0)]
    [InlineData(769, 10, 1)]
    [InlineData(1536, 1000, 1)]
    [InlineData(1537, 10, 2)]
    [InlineData(3072, 10, 2)]
    [InlineData(3073, 10, 3)]
    [InlineData(10, 6000, 3)]
    public void TheCoarseLevel_IsTheFirstWhoseLongEdgeFits(int width, int height, int level) =>
        Assert.Equal(level, CoarseLevel.For(new SizeI(width, height)));

    private static DevelopParameters Base =>
        DevelopParameters.Defaults with
        {
            Presence = new PresenceSettings { Clarity = 20 },
        };

    private static DevelopParameters Changed(string what) =>
        what switch
        {
            "white-balance" => Base with
            {
                WhiteBalance = new WhiteBalanceSettings
                {
                    Mode = WhiteBalanceMode.Custom,
                    TemperatureK = 5000,
                },
            },
            "exposure" => Base with { Tone = new ToneSettings { ExposureEv = 1 } },
            "profile" => Base with { CameraProfileId = "abc" },
            "clarity" => Base with { Presence = new PresenceSettings { Clarity = 30 } },
            "dehaze" => Base with
            {
                Presence = new PresenceSettings { Clarity = 20, Dehaze = 10 },
            },
            "contrast" => Base with { Tone = new ToneSettings { Contrast = 40 } },
            "curve" => Base with { ToneCurve = new ToneCurveSettings { Lights = 10 } },
            "hsl" => Base with { Hsl = new HslSettings { Red = new HslBand { Hue = 5 } } },
            "vibrance" => Base with
            {
                Presence = new PresenceSettings { Clarity = 20, Vibrance = 30 },
            },
            "detail" => Base with
            {
                Detail = new DetailSettings { Sharpening = new SharpeningSettings { Amount = 50 } },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        };

    [Theory]
    [InlineData("white-balance", true)]
    [InlineData("exposure", true)]
    [InlineData("profile", true)]
    [InlineData("clarity", true)]
    [InlineData("dehaze", true)]
    [InlineData("contrast", false)]
    [InlineData("curve", false)]
    [InlineData("hsl", false)]
    [InlineData("vibrance", false)]
    [InlineData("detail", false)]
    public void TheCoarseKey_ChangesOnlyWithWhatTheCoarsePassReads(string what, bool changes) =>
        Assert.Equal(
            changes,
            CoarseKey.For(Base, PixelDepth.Unorm8)
                != CoarseKey.For(Changed(what), PixelDepth.Unorm8)
        );

    [Fact]
    public void TheCoarseKey_ChangesWithDepth() =>
        Assert.NotEqual(
            CoarseKey.For(Base, PixelDepth.Unorm8),
            CoarseKey.For(Base, PixelDepth.Unorm16)
        );

    [Fact]
    public void AtItsOwnLevel_AMapReadsItsPixel()
    {
        var map = new CoefficientMap(2, 3, 2, [0, 1, 2, 3, 4, 5], [5, 4, 3, 2, 1, 0]);
        map.Sample(2, 1, 1, out float a, out float b);
        Assert.Equal(4f, a);
        Assert.Equal(1f, b);
        map.Sample(2, 9, -3, out a, out _);
        Assert.Equal(2f, a);
    }

    [Fact]
    public void AFinerLevel_InterpolatesBetweenPixelCentres()
    {
        var map = new CoefficientMap(1, 2, 1, [0, 1], [0, 0]);
        float[] expected = [0f, 0.25f, 0.75f, 1f];
        for (int x = 0; x < 4; x++)
        {
            map.Sample(0, x, 0, out float a, out _);
            Near(expected[x], a, 1e-6f);
        }
    }

    [Fact]
    public void ACoarserLevel_AveragesTheBlockItCovers()
    {
        var map = new CoefficientMap(0, 3, 1, [1, 2, 6], [0, 0, 0]);
        var coarser = map.Downsampled(1);
        Assert.Equal(1, coarser.Level);
        Assert.Equal(2, coarser.Width);
        Assert.Equal([1.5f, 6f], coarser.A);
    }

    [Fact]
    public void MapsFor_BuildsEachCoarserLevelOnce()
    {
        var map = new CoefficientMap(0, 4, 4, new float[16], new float[16]);
        var result = new CoarseResult(0, (0.5f, 0.5f, 0.5f), map, null);

        Assert.Same(map, result.MapsFor(0).Dehaze);
        var first = result.MapsFor(2).Dehaze;
        Assert.Same(first, result.MapsFor(2).Dehaze);
        Assert.Equal(2, first!.Level);
        Assert.Null(result.MapsFor(2).Clarity);
    }

    [Fact]
    public void ConcurrentCallers_ShareOneCoarserMap()
    {
        var map = new CoefficientMap(0, 64, 64, new float[64 * 64], new float[64 * 64]);
        var result = new CoarseResult(0, (0.5f, 0.5f, 0.5f), map, map);
        var seen = new CoefficientMap?[16];

        Parallel.For(0, seen.Length, i => seen[i] = result.MapsFor(3).Clarity);

        Assert.All(seen, m => Assert.Same(seen[0], m));
    }

    [Fact]
    public void FullTransmission_LeavesAPixelAlone()
    {
        float r = 0.3f,
            g = 0.4f,
            b = 0.5f;
        DehazeOp.Apply(ref r, ref g, ref b, 0f, 1f, (0.8f, 0.8f, 0.8f), positive: true);
        Assert.Equal((0.3f, 0.4f, 0.5f), (r, g, b));
    }

    [Fact]
    public void PositiveDehaze_RemovesTheHaze_NegativeAddsIt()
    {
        var haze = (0.8f, 0.8f, 0.8f);
        float r = 0.6f,
            g = 0.6f,
            b = 0.6f;
        DehazeOp.Apply(ref r, ref g, ref b, 0f, 0.5f, haze, positive: true);
        Near((0.6f - 0.8f) * 2f + 0.8f, r, 1e-6f);

        float r2 = 0.6f,
            g2 = 0.6f,
            b2 = 0.6f;
        DehazeOp.Apply(ref r2, ref g2, ref b2, 0f, 0.5f, haze, positive: false);
        Near(0.6f * 0.5f + 0.8f * 0.5f, r2, 1e-6f);
    }

    [Fact]
    public void Dehaze_NeverGoesNegative()
    {
        float r = 0.05f,
            g = 0.05f,
            b = 0.05f;
        DehazeOp.Apply(ref r, ref g, ref b, 0f, 0.1f, (0.9f, 0.9f, 0.9f), positive: true);
        Assert.Equal(0f, r);
    }

    [Fact]
    public void ClarityWithNoDetail_LeavesAPixelAlone()
    {
        float r = 0.2f,
            g = 0.3f,
            b = 0.1f;
        ClarityOp.Apply(ref r, ref g, ref b, 1f, 0f, ClarityOp.Gain(100));
        Near(0.2f, r, 1e-6f);
        Near(0.3f, g, 1e-6f);
    }

    [Fact]
    public void PositiveClarity_LiftsAPixelAboveItsBase_AndKeepsItsHue()
    {
        float r = 0.2f,
            g = 0.3f,
            b = 0.1f;
        float baseLog = ClarityOp.Log(r, g, b) - 1f;
        ClarityOp.Apply(ref r, ref g, ref b, 0f, baseLog, ClarityOp.Gain(100));
        Assert.True(g > 0.3f);
        Near(0.2f / 0.3f, r / g, 1e-5f);
        Near(0.1f / 0.3f, b / g, 1e-5f);
    }

    [Fact]
    public void NegativeClarity_LowersIt()
    {
        float r = 0.2f,
            g = 0.3f,
            b = 0.1f;
        float baseLog = ClarityOp.Log(r, g, b) - 1f;
        ClarityOp.Apply(ref r, ref g, ref b, 0f, baseLog, ClarityOp.Gain(-100));
        Assert.True(g < 0.3f);
    }
}
