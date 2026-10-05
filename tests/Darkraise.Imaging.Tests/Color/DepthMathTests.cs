using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class DepthMathTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(255, 65535)]
    [InlineData(128, 32896)]
    public void Expand8To16_MatchesTimes257(byte v, int expected) =>
        Assert.Equal(expected, DepthMath.Expand8To16(v));

    [Fact]
    public void RoundTrip_8To16To8_IsLossless()
    {
        for (int v = 0; v <= 255; v++)
            Assert.Equal(v, DepthMath.Reduce16To8(DepthMath.Expand8To16((byte)v)));
    }

    [Fact]
    public void Depth16_FromUnit_ClampsAndRounds() =>
        Assert.Equal((ushort)65535, Depth16.FromUnit(1.5f));
}
