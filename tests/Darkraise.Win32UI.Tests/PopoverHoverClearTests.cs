namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 4.6 (§M #15): Popover.LogicalClose already releases the pressed child and focus, but never
/// cleared the hovered child — so a reopened popover painted a stale hover on whatever child the pointer
/// last sat over. HWND-free: the popover is constructed (never Opened) and the hovered child is set via
/// a test seam, mirroring what a WM_MOUSEMOVE into the child does.
/// </summary>
[Collection("ThemeManager")]
public class PopoverHoverClearTests
{
    public PopoverHoverClearTests() => ThemeManager.Initialize();

    private sealed class HoverProbe : Control
    {
        public int MouseLeaves;

        protected internal override void OnMouseLeave()
        {
            base.OnMouseLeave();
            MouseLeaves++;
        }
    }

    [Fact]
    public void LogicalClose_ClearsHoveredChild_AndFiresLeave()
    {
        var pop = new Popover();
        var child = new HoverProbe();
        pop.SetHoveredChildForTest(child);
        Assert.True(child.IsHovered);
        Assert.Same(child, pop.HoveredChildForTest);

        pop.LogicalCloseForTest();

        Assert.Null(pop.HoveredChildForTest); // no stale hover survives to a reopen
        Assert.False(child.IsHovered);
        Assert.Equal(1, child.MouseLeaves);
    }

    [Fact]
    public void LogicalClose_NoHoveredChild_IsSafe()
    {
        var pop = new Popover();

        var ex = Record.Exception(() => pop.LogicalCloseForTest());

        Assert.Null(ex);
        Assert.Null(pop.HoveredChildForTest);
    }
}
