using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Tests.Win32UI;

public class GdiPlusRendererGeometryTests
{
    [Fact]
    public void TryGetFillBounds_PreservesFullRect()
    {
        var ok = GdiPlusRenderer.TryGetFillBounds(2, 3, 10, 12, out var rect);

        Assert.True(ok);
        Assert.Equal(2f, rect.X);
        Assert.Equal(3f, rect.Y);
        Assert.Equal(10f, rect.Width);
        Assert.Equal(12f, rect.Height);
    }

    [Fact]
    public void TryInsetFillBounds_RejectsCollapsedInnerRect()
    {
        var outer = new GpRectF { X = 0, Y = 0, Width = 4, Height = 4 };

        var ok = GdiPlusRenderer.TryInsetFillBounds(outer, 2, out _);

        Assert.False(ok);
    }

    [Fact]
    public void TryInsetFillBounds_ComputesInnerRectFromBorderWidth()
    {
        var outer = new GpRectF { X = 5, Y = 7, Width = 20, Height = 12 };

        var ok = GdiPlusRenderer.TryInsetFillBounds(outer, 2, out var inner);

        Assert.True(ok);
        Assert.Equal(7f, inner.X);
        Assert.Equal(9f, inner.Y);
        Assert.Equal(16f, inner.Width);
        Assert.Equal(8f, inner.Height);
    }

    [Fact]
    public void TryInsetFillBounds_UsesBorderWidthAsCssStyleInnerInset()
    {
        var outer = new GpRectF { X = 0, Y = 0, Width = 10, Height = 10 };
        var ok = GdiPlusRenderer.TryInsetFillBounds(outer, 2, out var inner);

        Assert.True(ok);
        Assert.Equal(2f, inner.X);
        Assert.Equal(2f, inner.Y);
        Assert.Equal(6f, inner.Width);
        Assert.Equal(6f, inner.Height);
    }

    [Fact]
    public void TryInsetFillBounds_UsesOnePixelInnerInsetForThinBorder()
    {
        var outer = new GpRectF { X = 0, Y = 0, Width = 10, Height = 10 };
        var ok = GdiPlusRenderer.TryInsetFillBounds(outer, 1, out var inner);

        Assert.True(ok);
        Assert.Equal(1f, inner.X);
        Assert.Equal(1f, inner.Y);
        Assert.Equal(8f, inner.Width);
        Assert.Equal(8f, inner.Height);
    }

    [Theory]
    [InlineData(-4, 20, 12, 0)]
    [InlineData(3, 20, 12, 3)]
    [InlineData(50, 20, 12, 6)]
    public void ClampCornerRadius_ClampsToRectHalfExtents(float radius, float width, float height, float expected)
    {
        var actual = GdiPlusRenderer.ClampCornerRadius(radius, width, height);

        Assert.Equal(expected, actual);
    }
}
