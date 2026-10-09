namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;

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
