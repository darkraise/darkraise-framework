using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Tests;

public class ColorLerpTests
{
    [Fact]
    public void WithAlpha_ReturnsNewColorWithSpecifiedAlpha()
    {
        var c = new Color(100, 150, 200, 255);
        var result = c.WithAlpha(128);
        Assert.Equal(100, result.R);
        Assert.Equal(150, result.G);
        Assert.Equal(200, result.B);
        Assert.Equal(128, result.A);
    }

    [Fact]
    public void Lerp_AtZero_ReturnsFrom()
    {
        var from = new Color(0, 0, 0);
        var to = new Color(255, 255, 255);
        var result = Color.Lerp(from, to, 0f);
        Assert.Equal(from, result);
    }

    [Fact]
    public void Lerp_AtOne_ReturnsTo()
    {
        var from = new Color(0, 0, 0);
        var to = new Color(255, 255, 255);
        var result = Color.Lerp(from, to, 1f);
        Assert.Equal(to, result);
    }

    [Fact]
    public void Lerp_AtHalf_ReturnsMidpoint()
    {
        var from = new Color(0, 0, 0, 0);
        var to = new Color(200, 100, 50, 254);
        var result = Color.Lerp(from, to, 0.5f);
        Assert.Equal(100, result.R);
        Assert.Equal(50, result.G);
        Assert.Equal(25, result.B);
        Assert.Equal(127, result.A);
    }

    [Fact]
    public void Lerp_ClampsAboveOne()
    {
        var from = new Color(0, 0, 0);
        var to = new Color(200, 200, 200);
        var result = Color.Lerp(from, to, 1.5f);
        Assert.Equal(to, result);
    }

    [Fact]
    public void Lerp_ClampsBelowZero()
    {
        var from = new Color(100, 100, 100);
        var to = new Color(200, 200, 200);
        var result = Color.Lerp(from, to, -0.5f);
        Assert.Equal(from, result);
    }
}
