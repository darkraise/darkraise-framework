namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabControlTooltipTests
{
    public TabControlTooltipTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    static (TabControl Tabs, TabItem First, TabItem Second) Strip()
    {
        var tabs = new TabControl();
        var first = new TabItem("One") { Tooltip = "The first tab" };
        var second = new TabItem("Two");
        tabs.AddTab(first);
        tabs.AddTab(second);
        tabs.ForceStripLayoutForTest();
        return (tabs, first, second);
    }

    static void HoverTab(TabControl tabs, int index)
    {
        var bounds = tabs.TabBoundsForTest[index];
        tabs.OnMouseMoveForTest(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
    }

    [Fact]
    public void HoveringATab_ShowsItsTooltip_AndATabWithoutOneShowsNone()
    {
        var (tabs, _, _) = Strip();

        HoverTab(tabs, 0);
        Assert.Equal("The first tab", tabs.TooltipForTest?.Text);
        Assert.Same(tabs, tabs.TooltipForTest!.Target);
        Assert.True(
            tabs.TooltipForTest.IsHoverPendingForTest || tabs.TooltipForTest.IsOpen,
            "the pointer is already in the strip, so the dwell must start now"
        );

        HoverTab(tabs, 1);
        Assert.Null(tabs.TooltipForTest.Target);
    }

    [Fact]
    public void AfterAClickDismissesTheTip_HoveringAnotherTabStartsItsDwell()
    {
        Tooltip.ResetWarmChainForTest();
        var tabs = new TabControl();
        tabs.AddTab(new TabItem("One") { Tooltip = "The first tab" });
        tabs.AddTab(new TabItem("Two") { Tooltip = "The second tab" });
        tabs.ForceStripLayoutForTest();

        HoverTab(tabs, 0);
        tabs.OnClick();
        Assert.False(tabs.TooltipForTest!.IsHoverPendingForTest, "a click dismisses the tip");

        HoverTab(tabs, 1);
        Assert.Equal("The second tab", tabs.TooltipForTest.Text);
        Assert.True(tabs.TooltipForTest.IsHoverPendingForTest, "a newly hovered tab starts its own dwell");
    }

    [Fact]
    public void ASettableTooltip_IsReadOnTheNextHover_AndLeavingDetachesIt()
    {
        var (tabs, _, second) = Strip();
        second.Tooltip = "Renamed";

        HoverTab(tabs, 1);
        Assert.Equal("Renamed", tabs.TooltipForTest?.Text);

        tabs.OnMouseLeave();
        Assert.Null(tabs.TooltipForTest!.Target);
    }
}
