namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class TabRendererTests
{
    public TabRendererTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    [Fact]
    public void Elevated_SupportsTopAndLeft()
    {
        var r = new ElevatedTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.True(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void Elevated_HeaderPadding_IsReasonable()
    {
        var r = new ElevatedTabStripRenderer();
        var pad = r.GetHeaderPadding(TabPosition.Top);
        Assert.True(pad.Horizontal >= 16);
        Assert.True(pad.Vertical >= 4);
    }

    [Fact]
    public void Underline_SupportsTopAndLeft()
    {
        var r = new UnderlineTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.True(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void Segmented_DoesNotSupportLeft()
    {
        var r = new SegmentedTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.False(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void Pills_SupportsTopAndLeft()
    {
        var r = new PillsTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.True(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void TabGlyphLayout_IconRectIsLeftAlignedAt16Px()
    {
        var item = new TabItem("A") { Icon = IconKind.Settings };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 200, 40),
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0);
        Assert.True(parts.HasIcon);
        Assert.Equal(16, parts.IconRect.Width);
        Assert.Equal(16, parts.IconRect.X);
        Assert.True(parts.TextRect.X > parts.IconRect.X);
    }

    [Fact]
    public void TabGlyphLayout_CloseRectIsRightAligned()
    {
        var item = new TabItem("A") { IsClosable = true };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 200, 40),
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0);
        Assert.True(parts.HasClose);
        Assert.Equal(200 - 16 - TabGlyphLayout.CloseSize, parts.CloseRect.X);
    }

    [Fact]
    public void TabGlyphLayout_BadgeLeftOfClose_WhenBothPresent()
    {
        var item = new TabItem("A") { IsClosable = true, Badge = "12" };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 200, 40),
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 20);
        Assert.True(parts.HasBadge);
        Assert.True(parts.HasClose);
        Assert.True(parts.BadgeRect.X + parts.BadgeRect.Width < parts.CloseRect.X);
    }

    [Fact]
    public void TabGlyphLayout_NoGlyphs_GivesFullWidthTextRect()
    {
        var item = new TabItem("Hello");
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 200, 40),
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0);
        Assert.False(parts.HasIcon);
        Assert.False(parts.HasBadge);
        Assert.False(parts.HasClose);
        Assert.Equal(16, parts.TextRect.X);
        Assert.Equal(200 - 32, parts.TextRect.Width);
    }
}
