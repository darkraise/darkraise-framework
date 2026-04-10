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

    [Fact]
    public void TabGlyphLayout_NoDecorations_TextFillsEntireArea()
    {
        var item = new TabItem("Plain");
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 200, 40),
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0);

        Assert.False(parts.HasIcon);
        Assert.False(parts.HasBadge);
        Assert.False(parts.HasClose);
        Assert.Equal(16, parts.TextRect.X);
        Assert.Equal(200 - 32, parts.TextRect.Width); // full width minus both paddings
    }

    [Fact]
    public void TabGlyphLayout_IconOnly_TextShiftedRight()
    {
        var item = new TabItem("Text") { Icon = IconKind.Settings };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 200, 40),
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0);

        Assert.True(parts.HasIcon);
        Assert.Equal(16, parts.IconRect.X); // icon at left padding
        Assert.Equal(16, parts.IconRect.Width);
        Assert.True(parts.TextRect.X > parts.IconRect.X);
        Assert.Equal(parts.IconRect.X + TabGlyphLayout.IconSize + TabGlyphLayout.IconGap, parts.TextRect.X);
    }

    [Fact]
    public void TabGlyphLayout_AllDecorations_OrderIsLeftToRight()
    {
        var item = new TabItem("Text")
        {
            Icon = IconKind.Settings,
            Badge = "99",
            IsClosable = true,
        };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 300, 40),
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 20);

        // Order along the header: [pad] [icon] [gap] [text...] [gap] [badge] [gap] [close] [pad]
        Assert.True(parts.IconRect.X < parts.TextRect.X);
        Assert.True(parts.TextRect.X + parts.TextRect.Width <= parts.BadgeRect.X);
        Assert.True(parts.BadgeRect.X + parts.BadgeRect.Width <= parts.CloseRect.X);
        Assert.True(parts.CloseRect.X + parts.CloseRect.Width <= 300 - 16);
    }

    [Fact]
    public void TabGlyphLayout_VeryNarrowTab_TextRectCanBeZero()
    {
        var item = new TabItem("Text") { Icon = IconKind.Settings, IsClosable = true };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 50, 40), // too narrow
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0);

        // Layout should not crash; text rect width clamped to >= 0
        Assert.True(parts.TextRect.Width >= 0);
    }

    [Fact]
    public void TabGlyphLayout_CenterY_Consistent()
    {
        var item = new TabItem("Text") { Icon = IconKind.Settings, IsClosable = true };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(100, 50, 200, 40), // non-zero origin
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0);

        int expectedCenterY = 50 + 40 / 2;
        Assert.Equal(expectedCenterY - TabGlyphLayout.IconSize / 2, parts.IconRect.Y);
        Assert.Equal(expectedCenterY - TabGlyphLayout.CloseSize / 2, parts.CloseRect.Y);
    }
}
