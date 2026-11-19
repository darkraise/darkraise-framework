namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabStripOverflowTests
{
    public TabStripOverflowTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    static TabStripLayoutResult Layout(int tabs, int stripWidth, int scrollOffset) =>
        TabStripLayout.ComputeBounds(
            tabs: Enumerable
                .Range(0, tabs)
                .Select(i => new TabItem($"Flow name that is long {i}") { IsClosable = true })
                .ToArray(),
            sizing: TabSizing.Auto,
            overflow: TabOverflowMode.Scroll,
            stripBounds: new Rectangle(0, 0, stripWidth, 32),
            scrollOffset: scrollOffset,
            position: TabPosition.Top,
            measureWidth: _ => 160,
            variant: TabVariant.Elevated,
            fixedWidth: 160,
            minTabWidth: 80,
            maxTabWidth: 240,
            dragState: null
        );

    [Theory]
    [InlineData(8, 1200, 0)]
    [InlineData(9, 1200, 0)]
    [InlineData(9, 1200, 70)]
    public void AnOverflowingStrip_ShowsOnlyWholeTabs(int tabs, int width, int scrollOffset)
    {
        var result = Layout(tabs, width, scrollOffset);

        Assert.True(result.OverflowAmount > 0);
        for (var i = result.FirstVisibleIndex; i <= result.LastVisibleIndex; i++)
            Assert.InRange(result.TabBounds[i].X, 0, width - result.TabBounds[i].Width);
    }

    [Fact]
    public void AClosableTabsLabel_KeepsEightCharacters()
    {
        var tab = new TabItem("Quarterly invoice export") { IsClosable = true };

        var (text, trimmed) = TabControl.FitHeader(tab, room: 10f, measure: s => s.Length * 7f);

        Assert.Equal("Quarterl…", text);
        Assert.True(trimmed);
    }

    [Fact]
    public void ATrimmedTabWithoutATooltip_ShowsItsHeaderAsTheTooltip()
    {
        var tabs = new TabControl();
        tabs.AddTab(new TabItem("Quarterly invoice export"));
        tabs.AddTab(new TabItem("Two"));
        tabs.ForceStripLayoutForTest();
        tabs.SetTrimmedForTest(0, true);
        var bounds = tabs.TabBoundsForTest[0];

        tabs.OnMouseMoveForTest(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);

        Assert.True(tabs.IsHeaderTrimmed(0));
        Assert.Equal("Quarterly invoice export", tabs.TooltipForTest?.Text);
    }
}
