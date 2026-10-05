using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class HslMathTests
{
    [Theory]
    [InlineData(1f, 0f, 0f)] // pure red
    [InlineData(1f, 1f, 1f)] // white
    [InlineData(0f, 0f, 0f)] // black
    [InlineData(0.5f, 0.5f, 0.5f)] // mid-gray
    [InlineData(0f, 1f, 1f)] // cyan
    [InlineData(0.3f, 0.7f, 0.2f)] // arbitrary
    public void RgbToHsl_ThenHslToRgb_RoundTripsToOriginal(float r, float g, float b)
    {
        HslMath.RgbToHsl(r, g, b, out float h, out float s, out float l);
        HslMath.HslToRgb(h, s, l, out float r2, out float g2, out float b2);
        Assert.True(System.Math.Abs(r - r2) < 1e-5);
        Assert.True(System.Math.Abs(g - g2) < 1e-5);
        Assert.True(System.Math.Abs(b - b2) < 1e-5);
    }

    [Fact]
    public void RgbToHsl_PureRed_PinsHueSaturationLightness()
    {
        HslMath.RgbToHsl(1f, 0f, 0f, out float h, out float s, out float l);
        Assert.Equal(0f, h);
        Assert.Equal(1f, s);
        Assert.Equal(0.5f, l);
    }
}
