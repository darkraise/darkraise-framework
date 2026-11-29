using Darkraise.Imaging.Formats.Clipboard;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class DibV5EncodeTests
{
    [Theory]
    [InlineData(0, 4)]
    [InlineData(4, 0)]
    [InlineData(-1, 4)]
    public void Encode_AnEmptySize_IsRefused(int width, int height)
    {
        Assert.Equal(
            "size",
            Assert.Throws<ArgumentOutOfRangeException>(() => DibV5.Encode(new byte[64], new SizeI(width, height))).ParamName
        );
        Assert.Equal(
            "size",
            Assert
                .Throws<ArgumentOutOfRangeException>(() => DibV5.EncodeLegacyDib(new byte[64], new SizeI(width, height)))
                .ParamName
        );
    }

    [Fact]
    public void Encode_ABufferShorterThanTheImage_IsRefused()
    {
        Assert.Equal(
            "pixelsBgra8",
            Assert.Throws<ArgumentException>(() => DibV5.Encode(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4))).ParamName
        );
        Assert.Equal(
            "pixelsBgra8",
            Assert.Throws<ArgumentException>(() => DibV5.EncodeLegacyDib(new byte[(4 * 4 * 4) - 1], new SizeI(4, 4))).ParamName
        );
    }
}
