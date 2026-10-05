using System.Collections.Immutable;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Develop;

public sealed class DevelopCurveTests
{
    private static DevelopCurve Curve(params (double X, double Y)[] points) =>
        new([.. points.Select(p => new PointD(p.X, p.Y))]);

    private static DevelopParameters WithToneCurve(ToneCurveSettings t) =>
        DevelopParameters.Defaults with
        {
            ToneCurve = t,
        };

    private static DevelopParameters WithHsl(HslSettings h) =>
        DevelopParameters.Defaults with
        {
            Hsl = h,
        };

    [Fact]
    public void TwoCurvesBuiltSeparately_AreEqualAndHashEqual()
    {
        var a = Curve((0, 0), (0.4, 0.55), (1, 1));
        var b = Curve((0, 0), (0.4, 0.55), (1, 1));

        Assert.NotSame(a, b);
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(
            WithToneCurve(new ToneCurveSettings { Red = a }),
            WithToneCurve(new ToneCurveSettings { Red = b })
        );
    }

    [Fact]
    public void OneMovedPoint_BreaksEquality() =>
        Assert.NotEqual(Curve((0, 0), (0.4, 0.55), (1, 1)), Curve((0, 0), (0.4, 0.56), (1, 1)));

    [Fact]
    public void Defaults_RemainIdentity()
    {
        Assert.True(DevelopParameters.Defaults.IsIdentity);
        Assert.True(DevelopParameters.Defaults.ToneCurve.IsIdentity);
        Assert.True(DevelopParameters.Defaults.Hsl.IsIdentity);
    }

    [Fact]
    public void ADiagonalCurveAndAMovedSplit_AreStillIdentity()
    {
        var p = WithToneCurve(
            new ToneCurveSettings { ShadowSplit = 40, Composite = Curve((0, 0), (1, 1)) }
        );
        Assert.True(p.IsIdentity);
    }

    [Fact]
    public void ACurveWithAnExtraPointOnTheDiagonal_IsNotIdentity() =>
        Assert.False(
            WithToneCurve(
                new ToneCurveSettings { Composite = Curve((0, 0), (0.5, 0.5), (1, 1)) }
            ).IsIdentity
        );

    [Fact]
    public void AParametricSlider_IsNotIdentity() =>
        Assert.False(WithToneCurve(new ToneCurveSettings { Darks = 1 }).IsIdentity);

    [Fact]
    public void AnHslSlider_IsNotIdentity() =>
        Assert.False(WithHsl(new HslSettings { Aqua = new HslBand { Luminance = -1 } }).IsIdentity);

    [Fact]
    public void BandAndWith_AddressEveryBand()
    {
        foreach (var id in Enum.GetValues<HslBandId>())
        {
            var band = new HslBand { Hue = (int)id + 1 };
            var settings = new HslSettings().With(id, band);
            Assert.Equal(band, settings.Band(id));
            foreach (var other in Enum.GetValues<HslBandId>().Where(o => o != id))
                Assert.Equal(new HslBand(), settings.Band(other));
        }
    }

    public static TheoryData<string, DevelopParameters> Invalid =>
        new()
        {
            { "highlights", WithToneCurve(new ToneCurveSettings { Highlights = 100.5 }) },
            { "shadows NaN", WithToneCurve(new ToneCurveSettings { Shadows = double.NaN }) },
            { "split below min", WithToneCurve(new ToneCurveSettings { ShadowSplit = 5 }) },
            { "split above max", WithToneCurve(new ToneCurveSettings { HighlightSplit = 95 }) },
            {
                "splits out of order",
                WithToneCurve(new ToneCurveSettings { ShadowSplit = 55, MidtoneSplit = 50 })
            },
            {
                "splits too close",
                WithToneCurve(new ToneCurveSettings { ShadowSplit = 47, MidtoneSplit = 50 })
            },
            { "one point", WithToneCurve(new ToneCurveSettings { Composite = Curve((0, 0)) }) },
            {
                "seventeen points",
                WithToneCurve(
                    new ToneCurveSettings
                    {
                        Red = new DevelopCurve([
                            .. Enumerable.Range(0, 17).Select(i => new PointD(i / 16.0, i / 16.0)),
                        ]),
                    }
                )
            },
            {
                "x not increasing",
                WithToneCurve(
                    new ToneCurveSettings { Green = Curve((0, 0), (0.5, 0.4), (0.5, 0.6), (1, 1)) }
                )
            },
            {
                "y above one",
                WithToneCurve(new ToneCurveSettings { Blue = Curve((0, 0), (0.5, 1.2), (1, 1)) })
            },
            {
                "x infinite",
                WithToneCurve(
                    new ToneCurveSettings
                    {
                        Composite = Curve((0, 0), (double.PositiveInfinity, 0.5), (1, 1)),
                    }
                )
            },
            {
                "default point array",
                WithToneCurve(new ToneCurveSettings { Composite = new DevelopCurve() })
            },
            { "hsl hue", WithHsl(new HslSettings { Red = new HslBand { Hue = 101 } }) },
            {
                "hsl luminance NaN",
                WithHsl(new HslSettings { Magenta = new HslBand { Luminance = double.NaN } })
            },
        };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Validate_RefusesEachInvalidValue(string why, DevelopParameters p)
    {
        var ex = Assert.Throws<DevelopParameterException>(p.Validate);
        Assert.False(string.IsNullOrEmpty(ex.Message), why);
    }

    [Fact]
    public void Validate_AcceptsTheExtremesOfEveryRange()
    {
        var p = DevelopParameters.Defaults with
        {
            ToneCurve = new ToneCurveSettings
            {
                Highlights = 100,
                Lights = -100,
                Darks = 100,
                Shadows = -100,
                ShadowSplit = 10,
                MidtoneSplit = 15,
                HighlightSplit = 90,
                Composite = new DevelopCurve([
                    .. Enumerable.Range(0, 16).Select(i => new PointD(i / 15.0, 1 - i / 15.0)),
                ]),
            },
            Hsl = new HslSettings
            {
                Purple = new HslBand { Hue = -100, Saturation = 100 },
            },
        };
        p.Validate();
    }
}
