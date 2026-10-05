using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Xunit;

namespace Darkraise.Imaging.Tests.Compositing;

public sealed class BlendMathTests
{
    private static float Ch(BlendMode m, float cb, float cs)
    {
        BlendMath.OverPixel(m, cb, cb, cb, 1f, cs, cs, cs, 1f, 1f, out var o, out _, out _, out _);
        return o; // opaque over opaque: result = B(cb,cs)
    }

    [Theory]
    [InlineData(BlendMode.Multiply, 0.5f, 0.5f, 0.25f)]
    [InlineData(BlendMode.Screen, 0.5f, 0.5f, 0.75f)]
    [InlineData(BlendMode.LinearDodge, 0.6f, 0.6f, 1.0f)] // clamps at 1
    [InlineData(BlendMode.Darken, 0.3f, 0.7f, 0.3f)]
    [InlineData(BlendMode.Lighten, 0.3f, 0.7f, 0.7f)]
    [InlineData(BlendMode.Difference, 0.9f, 0.4f, 0.5f)]
    [InlineData(BlendMode.ColorDodge, 0f, 1f, 0f)] // cannot dodge pure black (W3C Cb==0 first)
    [InlineData(BlendMode.ColorBurn, 1f, 0f, 1f)] // cannot burn pure white (W3C Cb==1 first)
    public void Separable_MatchesReference(BlendMode m, float cb, float cs, float expected) =>
        Assert.Equal(expected, Ch(m, cb, cs), 3);

    [Fact]
    public void Normal_HalfCoverageOverOpaque_Lerps()
    {
        BlendMath.OverPixel(
            BlendMode.Normal,
            0f,
            0f,
            0f,
            1f,
            1f,
            1f,
            1f,
            1f,
            0.5f,
            out var o,
            out _,
            out _,
            out var a
        );
        Assert.Equal(0.5f, o, 3);
        Assert.Equal(1f, a, 3);
    }

    [Fact]
    public void Luminosity_TransfersSourceLuma_KeepsBackdropChroma()
    {
        // gray source over a red backdrop → red hue retained, lightness from source
        BlendMath.OverPixel(
            BlendMode.Luminosity,
            0.8f,
            0.1f,
            0.1f,
            1f,
            0.5f,
            0.5f,
            0.5f,
            1f,
            1f,
            out var r,
            out var g,
            out var b,
            out _
        );
        Assert.True(r > g && r > b); // still reddish
    }
}
