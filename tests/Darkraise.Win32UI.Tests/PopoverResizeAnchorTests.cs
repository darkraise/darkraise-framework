namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

// T-4.13: a popover the positioner auto-flipped ABOVE its trigger must keep its BOTTOM edge
// anchored when its content resizes while open (CascadeSelect's Unfold drill). SWP_NOMOVE pins the
// top-left and grows downward over the trigger — the settle jump. The live resize path early-returns
// with no real HWND, so the placement-aware Y math is factored out as a pure helper and pinned here.
public class PopoverResizeAnchorTests
{
    [Theory]
    [InlineData(PopoverPlacement.Top)]
    [InlineData(PopoverPlacement.TopStart)]
    [InlineData(PopoverPlacement.TopEnd)]
    public void AbovePlacement_PinsBottomEdge_GrowsUpward(PopoverPlacement placement)
    {
        const int top = 500;
        const int oldHeight = 120;
        const int bottom = top + oldHeight; // 620 — the fixed anchor point just above the trigger
        const int newHeight = 200; // drilled into a level with more rows

        int newTop = Popover.ResizeAnchoredTop(placement, top, bottom, newHeight);

        // Bottom edge unchanged; the extra height (newHeight - oldHeight) is taken off the TOP.
        Assert.Equal(bottom - newHeight, newTop);
        Assert.Equal(bottom, newTop + newHeight);
        Assert.Equal(top - (newHeight - oldHeight), newTop);
    }

    [Theory]
    [InlineData(PopoverPlacement.Bottom)]
    [InlineData(PopoverPlacement.BottomStart)]
    [InlineData(PopoverPlacement.BottomEnd)]
    [InlineData(PopoverPlacement.Left)]
    [InlineData(PopoverPlacement.Right)]
    public void BelowAndSidePlacements_KeepTopAnchored(PopoverPlacement placement)
    {
        const int top = 500;
        const int bottom = 620;
        const int newHeight = 200;

        // SWP_NOMOVE semantics preserved: the top-left is untouched regardless of the new height.
        Assert.Equal(top, Popover.ResizeAnchoredTop(placement, top, bottom, newHeight));
    }

    // A 400x100 popup in a 1366x728 work area: the size it grows to decides whether it keeps its place.
    [Theory]
    [InlineData(PopoverPlacement.BottomEnd, 400, 400, 328, true)] // to the last pixel above the taskbar
    [InlineData(PopoverPlacement.BottomEnd, 400, 400, 329, false)]
    [InlineData(PopoverPlacement.TopEnd, 400, 400, 500, true)] // flipped: it grows up from its bottom edge at 500
    [InlineData(PopoverPlacement.TopEnd, 400, 400, 501, false)]
    [InlineData(PopoverPlacement.TopEnd, 400, 400, 40, true)] // and stays flipped when it shrinks
    [InlineData(PopoverPlacement.BottomEnd, 400, 966, 100, true)]
    [InlineData(PopoverPlacement.BottomEnd, 401, 966, 100, false)] // wider than the room to its right
    public void ResizedStaysInside_IsFalseOnlyPastTheWorkArea(
        PopoverPlacement placement,
        int width,
        int left,
        int height,
        bool stays
    )
    {
        var work = new RECT
        {
            Left = 0,
            Top = 0,
            Right = 1366,
            Bottom = 728,
        };
        var current = new RECT
        {
            Left = left,
            Top = 400,
            Right = left + 400,
            Bottom = 500,
        };

        int top = Popover.ResizeAnchoredTop(placement, current.Top, current.Bottom, height);
        Assert.Equal(stays, PopoverPositioner.FitsOnScreen(current.Left, top, width, height, work));
    }

    [Fact]
    public void IsAbovePlacement_ClassifiesOnlyTopVariants()
    {
        Assert.True(Popover.IsAbovePlacement(PopoverPlacement.Top));
        Assert.True(Popover.IsAbovePlacement(PopoverPlacement.TopStart));
        Assert.True(Popover.IsAbovePlacement(PopoverPlacement.TopEnd));
        Assert.False(Popover.IsAbovePlacement(PopoverPlacement.Bottom));
        Assert.False(Popover.IsAbovePlacement(PopoverPlacement.BottomStart));
        Assert.False(Popover.IsAbovePlacement(PopoverPlacement.Right));
    }
}
