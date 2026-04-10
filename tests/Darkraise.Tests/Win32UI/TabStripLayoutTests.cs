namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;

public class TabStripLayoutTests
{
    private static Func<TabItem, int> IntrinsicWidth(int width) => _ => width;

    [Fact]
    public void Auto_ThreeTabs_UsesIntrinsicWidths()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };
        var widths = new[] { 60, 80, 100 };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Auto,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 400, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: i => widths[i],
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null);

        Assert.Equal(3, result.TabBounds.Count);
        Assert.Equal(60, result.TabBounds[0].Width);
        Assert.Equal(80, result.TabBounds[1].Width);
        Assert.Equal(100, result.TabBounds[2].Width);
        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(60, result.TabBounds[1].X);
        Assert.Equal(140, result.TabBounds[2].X);
    }

    [Fact]
    public void Fixed_AllTabsSameWidth()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fixed,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 600, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 999,
            variant: TabVariant.Elevated,
            fixedWidth: 150,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null);

        Assert.Equal(150, result.TabBounds[0].Width);
        Assert.Equal(150, result.TabBounds[1].Width);
        Assert.Equal(150, result.TabBounds[2].Width);
        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(150, result.TabBounds[1].X);
        Assert.Equal(300, result.TabBounds[2].X);
    }

    [Fact]
    public void Fill_EvenDivision_AllTabsSameWidth()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C"), new TabItem("D") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 400, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 80,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null);

        Assert.All(result.TabBounds, r => Assert.Equal(100, r.Width));
    }

    [Fact]
    public void Fill_UnevenDivision_RemainderDistributedLeftToRight()
    {
        var tabs = new[] { new TabItem("A"), new TabItem("B"), new TabItem("C") };

        var result = TabStripLayout.ComputeBounds(
            tabs: tabs,
            sizing: TabSizing.Fill,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, 101, 40),
            scrollOffset: 0,
            position: TabPosition.Top,
            measureWidth: _ => 80,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null);

        Assert.Equal(34, result.TabBounds[0].Width);
        Assert.Equal(34, result.TabBounds[1].Width);
        Assert.Equal(33, result.TabBounds[2].Width);
        Assert.Equal(0, result.TabBounds[0].X);
        Assert.Equal(34, result.TabBounds[1].X);
        Assert.Equal(68, result.TabBounds[2].X);
    }
}
