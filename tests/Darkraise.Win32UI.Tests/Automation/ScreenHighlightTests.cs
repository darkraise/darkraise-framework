using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class ScreenHighlightTests
{
    [Theory]
    [InlineData(1.0, 10, 20, 30, 40, 7, 17, 36, 46)]
    [InlineData(2.0, 10, 20, 30, 40, 4, 14, 42, 52)]
    public void FrameRect_GrowsByTheScaledBorderOnEverySide(
        double scale,
        int x,
        int y,
        int width,
        int height,
        int fx,
        int fy,
        int fw,
        int fh
    )
    {
        var frame = ScreenHighlight.FrameRect(AutoRect.FromXYWH(x, y, width, height), scale);

        Assert.Equal(AutoRect.FromXYWH(fx, fy, fw, fh), frame);
    }

    [Theory]
    [InlineData(1.0, 10, 20, 30, 40, 4, 14, 42, 52)]
    [InlineData(2.0, 10, 20, 30, 40, -2, 8, 54, 64)]
    public void FrameRect_WithAGlow_GrowsByTheBorderAndTheGlow(
        double scale,
        int x,
        int y,
        int width,
        int height,
        int fx,
        int fy,
        int fw,
        int fh
    )
    {
        var frame = ScreenHighlight.FrameRect(AutoRect.FromXYWH(x, y, width, height), scale, glow: true);

        Assert.Equal(AutoRect.FromXYWH(fx, fy, fw, fh), frame);
    }

    // Outermost first: the glow ring, then the opaque border, then nothing over the framed rectangle.
    [Fact]
    public void FramePixels_GlowOutsideTheBorder_AndLeaveTheInsideClear()
    {
        var red = new Color(0xC4, 0x2B, 0x1C);
        const int width = 12;
        var pixels = ScreenHighlight.FramePixels(width, 14, border: 3, glow: 2, red);
        uint At(int px, int py) => pixels[py * width + px];
        static uint Premultiplied(Color c, uint a) => (a << 24) | (c.R * a / 255 << 16) | (c.G * a / 255 << 8) | (c.B * a / 255);

        Assert.Equal(Premultiplied(red, 51), At(0, 5));
        Assert.Equal(Premultiplied(red, 51), At(6, 1));
        Assert.Equal(Premultiplied(red, 51), At(11, 13));
        Assert.Equal(Premultiplied(red, 255), At(2, 5));
        Assert.Equal(Premultiplied(red, 255), At(4, 4));
        Assert.Equal(Premultiplied(red, 255), At(7, 7));
        Assert.Equal(0u, At(5, 5));
        Assert.Equal(0u, At(6, 6));
    }

    [Fact]
    public void FramePixels_WithNoGlow_AreTheBorderAlone()
    {
        var blue = new Color(0x00, 0x78, 0xD4);
        var pixels = ScreenHighlight.FramePixels(8, 8, border: 3, glow: 0, blue);

        Assert.Equal(0xFF0078D4u, pixels[0]);
        Assert.Equal(0xFF0078D4u, pixels[2 * 8 + 4]);
        Assert.Equal(0u, pixels[3 * 8 + 3]);
    }
}
