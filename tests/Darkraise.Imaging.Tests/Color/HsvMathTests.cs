using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class HsvMathTests
{
    [Theory]
    [InlineData(1f, 0f, 0f, 0f, 1f, 1f)]
    [InlineData(0f, 1f, 0f, 120f, 1f, 1f)]
    [InlineData(0f, 0f, 1f, 240f, 1f, 1f)]
    [InlineData(0f, 1f, 1f, 180f, 1f, 1f)]
    [InlineData(0.5f, 0.5f, 0.5f, 0f, 0f, 0.5f)]
    public void RgbToHsv_MatchesTheStandardDefinition(
        float r,
        float g,
        float b,
        float h,
        float s,
        float v
    )
    {
        HsvMath.RgbToHsv(r, g, b, out float ah, out float @as, out float av);
        Assert.Equal(h, ah, 4);
        Assert.Equal(s, @as, 4);
        Assert.Equal(v, av, 4);
    }

    // The develop pipeline carries highlight headroom above 1.0 into this conversion (spec D53), so
    // V must pass through unclamped and the round trip must reproduce it.
    [Fact]
    public void AValueAboveOne_SurvivesTheRoundTrip()
    {
        HsvMath.RgbToHsv(3.5f, 1.75f, 0f, out float h, out float s, out float v);
        Assert.Equal(3.5f, v, 4);
        Assert.Equal(1f, s, 4);
        HsvMath.HsvToRgb(h, s, v, out float r, out float g, out float b);
        Assert.Equal(3.5f, r, 4);
        Assert.Equal(1.75f, g, 4);
        Assert.Equal(0f, b, 4);
    }

    // Saturation is (max - min) / max, which is undefined when max is at or below zero. The table
    // code guards on this (spec D55), but the conversion must not produce a NaN of its own either.
    [Theory]
    [InlineData(0f, 0f, 0f)]
    [InlineData(-0.25f, -0.5f, -0.75f)]
    public void ANonPositiveMaximum_YieldsZeroSaturationAndNoNaN(float r, float g, float b)
    {
        HsvMath.RgbToHsv(r, g, b, out float h, out float s, out float v);
        Assert.False(float.IsNaN(h));
        Assert.False(float.IsNaN(s));
        Assert.False(float.IsNaN(v));
        Assert.Equal(0f, s);
    }

    [Theory]
    [InlineData(17f, 0.6f, 0.8f)]
    [InlineData(200f, 0.1f, 0.05f)]
    [InlineData(359.9f, 1f, 1f)]
    [InlineData(0f, 0f, 0.42f)]
    [InlineData(90f, 0.6f, 0.8f)]
    [InlineData(150f, 0.3f, 0.9f)]
    [InlineData(270f, 0.7f, 0.5f)]
    public void TheRoundTrip_ReturnsWhatItWasGiven(float h, float s, float v)
    {
        HsvMath.HsvToRgb(h, s, v, out float r, out float g, out float b);
        HsvMath.RgbToHsv(r, g, b, out float ah, out float @as, out float av);
        if (s > 0f)
            Assert.Equal(h, ah, 3);
        Assert.Equal(s, @as, 4);
        Assert.Equal(v, av, 4);
    }
}
