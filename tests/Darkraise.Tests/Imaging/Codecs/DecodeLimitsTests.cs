using Darkraise.Imaging.Codecs;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class DecodeLimitsTests
{
    [Fact]
    public void Default_HoldsTheSpecValues()
    {
        DecodeLimits limits = DecodeLimits.Default;

        Assert.Equal(65_535, limits.MaxWidth);
        Assert.Equal(65_535, limits.MaxHeight);
        Assert.Equal(268_435_456L, limits.MaxPixels);
        Assert.Equal(10_000, limits.MaxFrames);
        Assert.Equal(2_147_483_648L, limits.MaxDecompressedBytes);
        Assert.Equal(64, limits.MaxNestingDepth);
        Assert.Equal(2_147_483_648L, limits.MaxInputBytes);
    }

    [Theory]
    [InlineData(65_536, 1)]
    [InlineData(1, 65_536)]
    [InlineData(16_385, 16_385)]
    public void CheckImage_RefusesEachLimit(int width, int height)
    {
        Assert.Throws<ImageLimitExceededException>(() => DecodeLimits.Default.CheckImage(width, height));

        DecodeLimits.Default.CheckImage(16_384, 16_384);
    }
}
