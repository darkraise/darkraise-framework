using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class ProPhotoPrimariesTests
{
    // sRGB linear -> XYZ -> ProPhoto linear, both matrices D65-referenced (Matrix3.cs:80).
    private static Matrix3 SRgbToProPhoto() =>
        Matrix3.ProPhotoToXyz.Inverse().Multiply(Matrix3.SRgbToXyz);

    [Fact]
    public void SRgbWhite_LandsOnProPhotoWhite()
    {
        SRgbToProPhoto().Apply(1f, 1f, 1f, out float r, out float g, out float b);
        Assert.Equal(1.0, r, 4);
        Assert.Equal(1.0, g, 4);
        Assert.Equal(1.0, b, 4);
    }

    [Theory]
    [InlineData(0.5f, 0.5f, 0.5f)]
    [InlineData(0.2f, 0.7f, 0.4f)]
    [InlineData(1.0f, 0.0f, 0.0f)]
    public void RoundTripThroughProPhoto_ReturnsTheOriginal(float r0, float g0, float b0)
    {
        var fwd = SRgbToProPhoto();
        var back = fwd.Inverse();
        fwd.Apply(r0, g0, b0, out float r1, out float g1, out float b1);
        back.Apply(r1, g1, b1, out float r2, out float g2, out float b2);
        Assert.Equal(r0, r2, 4);
        Assert.Equal(g0, g2, 4);
        Assert.Equal(b0, b2, 4);
    }

    [Fact]
    public void ProPhotoGamut_ContainsSRgb()
    {
        // Every sRGB primary must sit inside ProPhoto's much wider gamut, i.e. land in [0,1] with no
        // negative component. A backwards adaptation typically pushes one channel negative here.
        var fwd = SRgbToProPhoto();
        foreach (var (r0, g0, b0) in new[] { (1f, 0f, 0f), (0f, 1f, 0f), (0f, 0f, 1f) })
        {
            fwd.Apply(r0, g0, b0, out float r, out float g, out float b);
            Assert.True(
                r >= -0.0001f && g >= -0.0001f && b >= -0.0001f,
                $"({r},{g},{b}) left the gamut"
            );
            Assert.True(
                r <= 1.0001f && g <= 1.0001f && b <= 1.0001f,
                $"({r},{g},{b}) exceeded unity"
            );
        }
    }
}
