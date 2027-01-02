using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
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

    [Fact]
    public void New_limits_have_their_defaults()
    {
        Assert.Equal(16_777_216L, DecodeLimits.Default.MaxMetadataBytes);
        Assert.Equal(1_000, DecodeLimits.Default.MaxScans);
    }

    [Fact]
    public void ImageInfo_warnings_default_empty()
    {
        var info = new ImageInfo
        {
            FormatId = "x",
            Width = 1,
            Height = 1,
            PixelFormat = PixelFormat.Rgba8,
            BitsPerSample = 8,
        };

        Assert.NotNull(info.Warnings);
        Assert.Empty(info.Warnings);
        Assert.Equal(new DecodeWarning("jpeg.truncated", "m"), new DecodeWarning("jpeg.truncated", "m"));
        Assert.NotEqual(new DecodeWarning("jpeg.truncated", "m"), new DecodeWarning("jpeg.corrupt-data", "m"));
    }

    [Theory]
    [InlineData(65_536, 1)]
    [InlineData(1, 65_536)]
    [InlineData(16_385, 16_385)]
    public void CheckImage_RefusesEachLimit(int width, int height)
    {
        Assert.Throws<LimitExceededException>(() => DecodeLimits.Default.CheckImage(width, height));

        DecodeLimits.Default.CheckImage(16_384, 16_384);
    }
}
