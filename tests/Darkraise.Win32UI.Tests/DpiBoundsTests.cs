namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Core;
using Xunit;

/// <summary>
/// The visual tree, layout and input all run in logical units; conversion to physical pixels
/// happens only at the HWND boundary. These cover <see cref="DpiUtil"/>, the primitive that
/// boundary depends on.
/// </summary>
public class DpiBoundsTests
{
    [Fact]
    public void ToPhysicalBounds_AtUnitScale_IsIdentity()
    {
        var (x, y, w, h) = DpiUtil.ToPhysicalBounds(10, 20, 300, 40, 1f);

        Assert.Equal((10, 20, 300, 40), (x, y, w, h));
    }

    [Fact]
    public void ToPhysicalBounds_ScalesOffsetAndSize()
    {
        var (x, y, w, h) = DpiUtil.ToPhysicalBounds(40, 80, 200, 100, 1.25f);

        Assert.Equal((50, 100, 250, 125), (x, y, w, h));
    }

    // Teeth: rounding the offset and the size independently lets a child overflow its parent —
    // at 1.25 two 6-unit children would each round to 8px (16px total) inside a 15px parent.
    // Rounding the edges instead keeps siblings flush and inside the parent.
    [Fact]
    public void ToPhysicalBounds_AdjacentRects_TileExactlyWithinParent()
    {
        const float scale = 1.25f;
        int parentWidth = DpiUtil.ToPhysical(12, scale);

        var first = DpiUtil.ToPhysicalBounds(0, 0, 6, 10, scale);
        var second = DpiUtil.ToPhysicalBounds(6, 0, 6, 10, scale);

        Assert.Equal(first.X + first.Width, second.X); // no seam, no overlap
        Assert.Equal(parentWidth, first.Width + second.Width); // and no overflow
    }

    [Fact]
    public void ToLogical_RoundTripsToPhysical()
    {
        Assert.Equal(1200, DpiUtil.ToLogical(DpiUtil.ToPhysical(1200, 1.25f), 1.25f));
    }
}
