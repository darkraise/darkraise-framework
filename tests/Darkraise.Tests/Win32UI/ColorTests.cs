using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Tests.Win32UI;

public class ColorTests
{
    [Fact]
    public void Constructor_SetsRGBA()
    {
        var c = new Color(255, 128, 0, 200);
        Assert.Equal(255, c.R);
        Assert.Equal(128, c.G);
        Assert.Equal(0, c.B);
        Assert.Equal(200, c.A);
    }

    [Fact]
    public void DefaultAlpha_Is255()
    {
        var c = new Color(100, 100, 100);
        Assert.Equal(255, c.A);
    }

    [Fact]
    public void ToColorRef_ReturnsCorrectFormat()
    {
        var c = new Color(0xFF, 0x80, 0x40);
        // COLORREF = 0x004080FF
        Assert.Equal(0xFF | (0x80 << 8) | (0x40 << 16), c.ToColorRef());
    }

    [Fact]
    public void ToArgb_ReturnsCorrectFormat()
    {
        var c = new Color(0xFF, 0x80, 0x40, 0xCC);
        Assert.Equal(unchecked((int)0xCCFF8040), c.ToArgb());
    }

    [Fact]
    public void FromArgb_Int_RoundTrips()
    {
        int argb = unchecked((int)0xCCFF8040);
        var c = Color.FromArgb(argb);
        Assert.Equal(argb, c.ToArgb());
    }

    [Fact]
    public void FromArgb_RGB_DefaultsAlpha255()
    {
        var c = Color.FromArgb(100, 200, 50);
        Assert.Equal(255, c.A);
        Assert.Equal(100, c.R);
        Assert.Equal(200, c.G);
        Assert.Equal(50, c.B);
    }

    [Fact]
    public void Transparent_HasZeroAlpha()
    {
        Assert.Equal(0, Color.Transparent.A);
    }
}
