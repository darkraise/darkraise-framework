using Darkraise.Automation.Screen;

namespace Darkraise.Tests.Automation;

public class ImageDataTests
{
    [Fact]
    public void Constructor_SetsProperties()
    {
        var pixels = new uint[6];
        var img = new ImageData(pixels, 3, 2);
        Assert.Equal(3, img.Width);
        Assert.Equal(2, img.Height);
    }

    [Fact]
    public void Constructor_ThrowsOnSizeMismatch()
    {
        var pixels = new uint[5];
        Assert.Throws<ArgumentException>(() => new ImageData(pixels, 3, 2));
    }

    [Fact]
    public void Indexer_ReturnsCorrectPixel()
    {
        var pixels = new uint[] { 1, 2, 3, 4, 5, 6 };
        var img = new ImageData(pixels, 3, 2);
        Assert.Equal(1u, img[0, 0]);
        Assert.Equal(2u, img[1, 0]);
        Assert.Equal(4u, img[0, 1]);
        Assert.Equal(6u, img[2, 1]);
    }

    [Fact]
    public void FromBgra_ConvertsCorrectly()
    {
        // B=0xFF, G=0x80, R=0x40, A=0xC0
        var bgra = new byte[] { 0xFF, 0x80, 0x40, 0xC0 };
        var img = ImageData.FromBgra(bgra, 1, 1);
        // Expected: A=0xC0, R=0x40, G=0x80, B=0xFF = 0xC04080FF
        Assert.Equal(0xC04080FFu, img[0, 0]);
    }

    [Fact]
    public void SubImage_ExtractsRegion()
    {
        var pixels = new uint[]
        {
            1, 2, 3, 4,
            5, 6, 7, 8,
            9, 10, 11, 12,
        };
        var img = new ImageData(pixels, 4, 3);
        var sub = img.SubImage(1, 1, 2, 2);

        Assert.Equal(2, sub.Width);
        Assert.Equal(2, sub.Height);
        Assert.Equal(6u, sub[0, 0]);
        Assert.Equal(7u, sub[1, 0]);
        Assert.Equal(10u, sub[0, 1]);
        Assert.Equal(11u, sub[1, 1]);
    }
}
