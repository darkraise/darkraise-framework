using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class WhiteBalanceMathTests
{
    [Fact]
    public void AtTheReferenceTemperature_TheAdaptationIsIdentity()
    {
        // 6500 K with no tint names D65, which IS the working space's white, so there is nothing to
        // correct. If this drifts, every Custom white balance carries a constant cast.
        var m = WhiteBalanceMath.AdaptationFor(6500, 0);
        m.Apply(0.5f, 0.5f, 0.5f, out float r, out float g, out float b);
        Assert.Equal(0.5, r, 3);
        Assert.Equal(0.5, g, 3);
        Assert.Equal(0.5, b, 3);
    }

    [Fact]
    public void TheReferenceWhite_IsD65()
    {
        // The test above is identity BY CONSTRUCTION - source and destination both come from the locus
        // at the same temperature - so it cannot notice the reference white drifting off the D65 that
        // every matrix in Matrix3 is built on. This is the assertion that can. Its other half, that the
        // working space's own white is D65, is ProPhotoPrimariesTests.SRgbWhite_LandsOnProPhotoWhite.
        WhiteBalanceMath.ReferenceWhiteXy(out double x, out double y);
        Assert.InRange(x, 0.31270 - 5e-4, 0.31270 + 5e-4);
        Assert.InRange(y, 0.32903 - 5e-4, 0.32903 + 5e-4);
    }

    [Fact]
    public void ARaisedTemperature_WarmsTheResult()
    {
        var warm = WhiteBalanceMath.AdaptationFor(9000, 0);
        warm.Apply(0.5f, 0.5f, 0.5f, out float r, out float g, out float b);
        Assert.True(r > 0.5f, $"9000 K should lift red, got {r}");
        Assert.True(b < 0.5f, $"9000 K should cut blue, got {b}");
    }

    [Fact]
    public void ALoweredTemperature_CoolsTheResult()
    {
        var cool = WhiteBalanceMath.AdaptationFor(4000, 0);
        cool.Apply(0.5f, 0.5f, 0.5f, out float r, out float g, out float b);
        Assert.True(r < 0.5f, $"4000 K should cut red, got {r}");
        Assert.True(b > 0.5f, $"4000 K should lift blue, got {b}");
    }

    [Fact]
    public void PositiveTint_MovesTowardMagenta()
    {
        var m = WhiteBalanceMath.AdaptationFor(6500, 60);
        m.Apply(0.5f, 0.5f, 0.5f, out float r, out float g, out float b);
        Assert.True(g < 0.5f, $"positive tint should cut green, got {g}");
        Assert.True(r > g && b > g, $"positive tint should leave green lowest: {r},{g},{b}");
    }

    [Fact]
    public void TheLocusIsContinuousAcrossTheFourThousandKelvinSplit()
    {
        // Two closed forms meet at 4000 K. A discontinuity there is a visible jump under the slider.
        var below = WhiteBalanceMath.AdaptationFor(3999, 0);
        var above = WhiteBalanceMath.AdaptationFor(4001, 0);
        below.Apply(0.5f, 0.5f, 0.5f, out float r0, out float g0, out float b0);
        above.Apply(0.5f, 0.5f, 0.5f, out float r1, out float g1, out float b1);
        Assert.Equal(r0, r1, 2);
        Assert.Equal(g0, g1, 2);
        Assert.Equal(b0, b1, 2);
    }

    [Fact]
    public void TheCrossfadeBandEdgesAreContinuousToo()
    {
        // The band that hides the 4000 K step has two edges of its own, and the test above samples
        // only its interior. What this pins is that the crossfade weight really does reach 0 and 1 at
        // the bounds, so the fade introduces no step of its own where it starts and stops. It does NOT
        // pin the bounds: these temperatures are written out, so moving BlendLowK/BlendHighK moves the
        // edges away from where this samples and quietly weakens the guard.
        AssertContinuousAcross(3800);
        AssertContinuousAcross(4200);
    }

    private static void AssertContinuousAcross(double joinK)
    {
        var below = WhiteBalanceMath.AdaptationFor(joinK - 1, 0);
        var above = WhiteBalanceMath.AdaptationFor(joinK + 1, 0);
        below.Apply(0.5f, 0.5f, 0.5f, out float r0, out float g0, out float b0);
        above.Apply(0.5f, 0.5f, 0.5f, out float r1, out float g1, out float b1);
        Assert.Equal(r0, r1, 2);
        Assert.Equal(g0, g1, 2);
        Assert.Equal(b0, b1, 2);
    }
}
