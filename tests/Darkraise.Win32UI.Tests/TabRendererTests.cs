namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Input;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class TabRendererTests
{
    public TabRendererTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    [Fact]
    public void TabControlBoxFollowsTheThemeRadius()
    {
        // The strip renderers round their own top corners with Tokens.RadiusMd, but they paint onto
        // the control's box. A square box behind them showed through at exactly those two corners.
        var tabs = new TabControl();
        float expected = ThemeManager.Current.RadiusMd;

        Assert.Equal(expected, tabs.CurrentBoxStyle.Radius.TopLeft);
        Assert.Equal(expected, tabs.CurrentBoxStyle.Radius.TopRight);

        // Paired positive: the SHARP axis gives a different number, so the check above is not passing
        // because both sides read one constant whatever the theme says.
        var restore = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(0f, new TabControl().CurrentBoxStyle.Radius.TopLeft);
        }
        finally
        {
            ThemeManager.SetRadius(restore);
        }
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
    public void Segmented_SupportsTopAndLeft()
    {
        var r = new SegmentedTabStripRenderer();
        Assert.True(r.SupportsPosition(TabPosition.Top));
        Assert.True(r.SupportsPosition(TabPosition.Left));
    }

    [Fact]
    public void TabGlyphLayout_IconRectIsLeftAlignedAt16Px()
    {
        var item = new TabItem("A") { Icon = IconKind.Settings };
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 0);
        Assert.True(parts.HasIcon);
        Assert.Equal(16, parts.IconRect.Width);
        Assert.Equal(16, parts.IconRect.X);
        Assert.True(parts.TextRect.X > parts.IconRect.X);
    }

    [Fact]
    public void TabGlyphLayout_CloseRectIsRightAligned()
    {
        var item = new TabItem("A") { IsClosable = true };
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 0);
        Assert.True(parts.HasClose);
        Assert.Equal(200 - TabGlyphLayout.CloseRightMargin - TabGlyphLayout.CloseSize, parts.CloseRect.X);
    }

    [Fact]
    public void TabGlyphLayout_BadgeLeftOfClose_WhenBothPresent()
    {
        var item = new TabItem("A") { IsClosable = true, Badge = "12" };
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 20);
        Assert.True(parts.HasBadge);
        Assert.True(parts.HasClose);
        Assert.True(parts.BadgeRect.X + parts.BadgeRect.Width < parts.CloseRect.X);
    }

    [Fact]
    public void TabGlyphLayout_NoGlyphs_GivesFullWidthTextRect()
    {
        var item = new TabItem("Hello");
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 0);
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
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 0);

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
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 0);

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
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 300, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 20);

        // Order along the header: [pad] [icon] [gap] [text...] [gap] [badge] [gap] [close] [pad]
        Assert.True(parts.IconRect.X < parts.TextRect.X);
        Assert.True(parts.TextRect.X + parts.TextRect.Width <= parts.BadgeRect.X);
        Assert.True(parts.BadgeRect.X + parts.BadgeRect.Width <= parts.CloseRect.X);
        Assert.True(parts.CloseRect.X + parts.CloseRect.Width <= 300 - TabGlyphLayout.CloseRightMargin);
    }

    [Fact]
    public void TabGlyphLayout_VeryNarrowTab_TextRectCanBeZero()
    {
        var item = new TabItem("Text") { Icon = IconKind.Settings, IsClosable = true };
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, 50, 40), // too narrow
            item,
            horizontalPadding: 16,
            measuredBadgeTextWidth: 0
        );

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
            measuredBadgeTextWidth: 0
        );

        int expectedCenterY = 50 + 40 / 2;
        Assert.Equal(expectedCenterY - TabGlyphLayout.IconSize / 2, parts.IconRect.Y);
        Assert.Equal(expectedCenterY - TabGlyphLayout.CloseSize / 2, parts.CloseRect.Y);
    }

    // Regression: renderers used to pass pad.Horizontal (the total left+right value) as the
    // single-side `horizontalPadding` argument to TabGlyphLayout.Compute. The paint path therefore
    // inset the text rectangle by twice the padding that the measure step reserved, shrinking the
    // visible text area to zero and clipping single-word tab headers like "Billing". Hold the
    // single-side / total convention with explicit assertions so that contract stays honest.
    [Fact]
    public void TabHeaderPadding_HorizontalIsSumOfLeftAndRight()
    {
        var pad = new TabHeaderPadding(horizontal: 16, vertical: 8);
        Assert.Equal(16, pad.Left);
        Assert.Equal(16, pad.Right);
        Assert.Equal(32, pad.Horizontal);
    }

    [Fact]
    public void TabGlyphLayout_TextRectMatchesRendererPaddingOnBothSides()
    {
        // With single-side padding of 16, a 200-wide tab must leave 200 - 32 = 168 for text.
        var item = new TabItem("Overview");
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 0);

        Assert.Equal(16, parts.TextRect.X);
        Assert.Equal(168, parts.TextRect.Width);
    }

    [Theory]
    [InlineData("Overview")]
    [InlineData("Billing")]
    [InlineData("Details")]
    public void ElevatedRenderer_MeasuredWidthLeavesRoomForText(string header)
    {
        // Spec the invariant the rendering pipeline must maintain:
        // measured tab width >= single-side padding * 2 + text width. If this breaks, paint-time
        // padding and measure-time padding have gone out of sync again and headers will clip.
        var r = new ElevatedTabStripRenderer();
        var pad = r.GetHeaderPadding(TabPosition.Top);
        // pad.Horizontal IS the total (left + right) — assert that convention explicitly so the
        // test catches anyone who flips it back to returning a single-side value.
        Assert.Equal(pad.Left + pad.Right, pad.Horizontal);

        // Simulate a tab that was measured by summing pad.Horizontal + text width. The paint path
        // must be able to compute a text rect that's wide enough to contain the measured text.
        const int textWidth = 60;
        int measuredTabWidth = pad.Horizontal + textWidth;
        Assert.True(header.Length > 0); // use the parameter so xUnit doesn't warn
        var parts = TabGlyphLayout.Compute(
            new Rectangle(0, 0, measuredTabWidth, 40),
            new TabItem(header),
            horizontalPadding: pad.Left,
            measuredBadgeTextWidth: 0
        );

        Assert.True(
            parts.TextRect.Width >= textWidth,
            $"TextRect.Width={parts.TextRect.Width} must fit text of width {textWidth}"
        );
    }

    [Theory]
    [InlineData(AppTheme.Light, AccentPreset.Orange)]
    [InlineData(AppTheme.Light, AccentPreset.Blue)]
    [InlineData(AppTheme.Dark, AccentPreset.Orange)]
    [InlineData(AppTheme.Dark, AccentPreset.Blue)]
    public void Underline_ActiveLabel_ClearsTextContrastOnThePage(AppTheme theme, AccentPreset accent)
    {
        ThemeManager.Initialize(theme, accent, SurfacePalette.Neutral);
        var tabs = new[] { new TabItem("Animation"), new TabItem("Element") };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1));

        var label = ctx.Texts.Single(t => t.Text == "Animation");
        var page = ThemeManager.Current.SurfaceBase;
        double ratio = ColorHelper.GetContrastRatio(ColorHelper.GetLuminance(label.Color), ColorHelper.GetLuminance(page));
        Assert.True(ratio >= 4.5, $"the active label is {ratio:0.00}:1 on the page in {theme} {accent}");
    }

    private static TabStripRenderContext MakeRc(
        TabItem[] tabs,
        Rectangle[] bounds,
        int activeIndex,
        int hoverIndex,
        int closeHoverIndex = -1,
        int focusIndex = -1,
        SurfaceLevel host = SurfaceLevel.None
    ) =>
        new()
        {
            Position = TabPosition.Top,
            StripBounds = new Rectangle(0, 0, 300, 40),
            Tabs = tabs,
            TabBounds = bounds,
            ActiveIndex = activeIndex,
            HoverIndex = hoverIndex,
            FocusIndex = focusIndex,
            PressedCloseIndex = -1,
            CloseHoverIndex = closeHoverIndex,
            HasKeyboardFocus = focusIndex >= 0,
            Tokens = ThemeManager.Current,
            HostSurface = host,
        };

    private static TabItem[] TwoTabs(bool secondEnabled = true) =>
        new[]
        {
            new TabItem("A") { HeaderTemplate = _ => new Label() },
            new TabItem("B") { IsEnabled = secondEnabled, HeaderTemplate = _ => new Label() },
        };

    private static Rectangle[] TwoBounds() => new[] { new Rectangle(0, 0, 150, 40), new Rectangle(150, 0, 150, 40) };

    [Fact]
    public void Underline_Hover_FillsTheWholeTab_RoundedTopSquareBottom()
    {
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeRc(TwoTabs(), TwoBounds(), activeIndex: 0, hoverIndex: 1));

        // ON-18: Surface1 on the page host (navigation.md Underline hover), not the fixed Surface2.
        var surface1 = ThemeManager.Current.Surface1;
        // Rounded top / square bottom fill covering the whole tab cell.
        var hover = ctx.Rects.Single(r => r.Op == "FillRoundedRectTopBottom" && r.Color.Equals(surface1));
        var tab = TwoBounds()[1]; // the hovered tab (150, 0, 150, 40)
        Assert.Equal(tab.X, hover.X);
        Assert.Equal(tab.Y, hover.Y);
        Assert.Equal(tab.Width, hover.W);
        Assert.Equal(tab.Height, hover.H);
    }

    [Fact]
    public void Underline_Hover_OnOverlayHost_StepsToSurface3()
    {
        // The same fill resolved host-relatively (§3.1): an overlay-hosted strip steps to Surface3.
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(
            ctx,
            MakeRc(TwoTabs(), TwoBounds(), activeIndex: 0, hoverIndex: 1, host: SurfaceLevel.Overlay)
        );

        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom" && r.Color.Equals(ThemeManager.Current.Surface3));
    }

    [Fact]
    public void Underline_LeftHover_RoundsTheLeftCorners()
    {
        var bounds = new[] { new Rectangle(0, 0, 160, 32), new Rectangle(0, 32, 160, 32) };
        var rc = new TabStripRenderContext
        {
            Position = TabPosition.Left,
            StripBounds = new Rectangle(0, 0, 160, 200),
            Tabs = TwoTabs(),
            TabBounds = bounds,
            ActiveIndex = 0,
            HoverIndex = 1,
            FocusIndex = -1,
            PressedCloseIndex = -1,
            HasKeyboardFocus = false,
            Tokens = ThemeManager.Current,
        };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, rc);

        var surface1 = ThemeManager.Current.Surface1; // ON-18: page-host step
        // Left strip rounds the outer (left) corners, not the top corners.
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectSides" && r.Color.Equals(surface1));
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectTopBottom" && r.Color.Equals(surface1));
    }

    [Fact]
    public void Underline_DisabledTab_PaintsNoHover()
    {
        var ctx = new RecordingDrawingContext();
        // Hover the disabled second tab — it must not paint a hover highlight.
        new UnderlineTabStripRenderer().PaintStrip(
            ctx,
            MakeRc(TwoTabs(secondEnabled: false), TwoBounds(), activeIndex: 0, hoverIndex: 1)
        );

        // No hover-shaped fill at all — regardless of which step the host would resolve.
        Assert.DoesNotContain(ctx.Rects, r => r.Op is "FillRoundedRectTopBottom" or "FillRoundedRectSides");
    }

    [Fact]
    public void ActiveTabLabel_IsBold_InactiveIsRegular()
    {
        var tabs = new[] { new TabItem("Overview"), new TabItem("Details") };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1));

        // FontStyle bit 1 = bold (ThemeRenderer maps weight >= 600). Active is bold, inactive is not.
        Assert.Contains(ctx.Texts, t => t.Text == "Overview" && t.FontStyle == 1);
        Assert.Contains(ctx.Texts, t => t.Text == "Details" && t.FontStyle == 0);
    }

    [Fact]
    public void ScrollChevron_IsRaisedWithDivider_DistinctFromTabs()
    {
        var c = new TabOverflowController();
        c.Configure(overflowAmount: 200, stripWidth: 300); // overflow -> a forward chevron exists
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();

        c.PaintChevrons(ctx, new Rectangle(0, 0, 300, 40), TabPosition.Top, tokens);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color.Equals(tokens.SurfaceBase)); // raised button surface
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.Color.Equals(tokens.Border)); // divider facing the tabs
    }

    [Fact]
    public void CloseButton_PinnedNearRightEdge()
    {
        var item = new TabItem("A") { IsClosable = true };
        var parts = TabGlyphLayout.Compute(new Rectangle(0, 0, 200, 40), item, horizontalPadding: 16, measuredBadgeTextWidth: 0);
        // The close button's right edge sits a small margin from the tab's right edge, not the full padding.
        Assert.Equal(200 - TabGlyphLayout.CloseRightMargin, parts.CloseRect.X + parts.CloseRect.Width);
    }

    [Fact]
    public void Close_Hovered_DrawsHoverBackground()
    {
        var tabs = new[]
        {
            new TabItem("Overview") { IsClosable = true },
            new TabItem("Details") { IsClosable = true },
        };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(
            ctx,
            MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1, closeHoverIndex: 0)
        );

        var hoverFill = ThemeManager.Current.OnColorHoverOverlay;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.Equals(hoverFill)); // close hover background
    }

    [Fact]
    public void Close_Hovered_ChipUsesRadiusSm()
    {
        // A hardcoded literal wouldn't move with the axis — assert at a non-default
        // setting so the test only passes when the radius genuinely tracks the token.
        var initial = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Pill);
            var tabs = new[]
            {
                new TabItem("Overview") { IsClosable = true },
                new TabItem("Details") { IsClosable = true },
            };
            var ctx = new RecordingDrawingContext();
            new UnderlineTabStripRenderer().PaintStrip(
                ctx,
                MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1, closeHoverIndex: 0)
            );

            var hoverFill = ThemeManager.Current.OnColorHoverOverlay;
            var chip = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color.Equals(hoverFill));
            Assert.Equal(ThemeManager.Current.RadiusSm, chip.Radius);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    [Fact]
    public void Close_NotHovered_NoHoverBackground()
    {
        var tabs = new[]
        {
            new TabItem("Overview") { IsClosable = true },
            new TabItem("Details") { IsClosable = true },
        };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1));

        var hoverFill = ThemeManager.Current.OnColorHoverOverlay;
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.Equals(hoverFill));
    }

    [Fact]
    public void Underline_ActiveTabText_IsAccentColored()
    {
        var tabs = new[] { new TabItem("Overview"), new TabItem("Details") };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1));

        var accent = ThemeManager.Current.Primary.Base;
        Assert.Contains(ctx.Texts, t => t.Text == "Overview" && t.Color.Equals(accent)); // active label accent
        Assert.DoesNotContain(ctx.Texts, t => t.Text == "Details" && t.Color.Equals(accent)); // inactive not accent
    }

    [Fact]
    public void ActiveTabBadge_MatchesBoldWeight()
    {
        var tabs = new[]
        {
            new TabItem { Header = "Inbox", Badge = "12" },
            new TabItem("Details"),
        };
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(ctx, MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1));

        // The active label and its badge both draw at FontWeightBold (design-system.md §4 retires
        // weight 500 — the badge no longer has a separate "medium" weight to fall back to).
        Assert.Contains(ctx.Texts, t => t.Text == "Inbox" && t.FontStyle == 1);
        Assert.Contains(ctx.Texts, t => t.Text == "12" && t.FontStyle == 1);
    }

    [Fact]
    public void Segmented_ActiveSegment_HasAccentBorderAndText()
    {
        var tabs = new[] { new TabItem("Overview"), new TabItem("Details") }; // no template -> text is drawn
        var ctx = new RecordingDrawingContext();
        new SegmentedTabStripRenderer().PaintStrip(ctx, MakeRc(tabs, TwoBounds(), activeIndex: 0, hoverIndex: -1));

        var accent = ThemeManager.Current.Primary.Base;
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color.Equals(accent)); // accent border base
        Assert.Contains(ctx.Texts, t => t.Color.Equals(accent)); // accent text on the active segment
    }

    [Fact]
    public void Segmented_DisabledTab_PaintsNoHover()
    {
        var ctx = new RecordingDrawingContext();
        new SegmentedTabStripRenderer().PaintStrip(
            ctx,
            MakeRc(TwoTabs(secondEnabled: false), TwoBounds(), activeIndex: 0, hoverIndex: 1)
        );

        var surface2 = ThemeManager.Current.Surface2;
        Assert.DoesNotContain(ctx.Rects, r => r.Color.Equals(surface2));
    }

    // Regression coverage for the design-system.md §6 two-part focus treatment (design/2026-07-10 focus-ring
    // follow-up): all three tab-strip renderers hand-roll their own focus paint outside the central
    // VisualTreeRenderer.PaintFocusRing pipeline, so tokenizing FocusRing.Default's halo down to 25% alpha
    // silently regressed keyboard-focus visibility here unless each renderer also paints the compensating
    // 1px opaque BorderFocus inner ring. Assert both strokes are present, distinguished by thickness
    // (InnerWidth=1f vs Width=3f) since that's stable regardless of which CornerRadius/path branch a given
    // renderer's rounding takes.
    [Fact]
    public void Elevated_Focused_PaintsInnerOpaqueRingAndTranslucentHalo()
    {
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();
        new ElevatedTabStripRenderer().PaintStrip(
            ctx,
            MakeRc(TwoTabs(), TwoBounds(), activeIndex: 0, hoverIndex: -1, focusIndex: 1)
        );

        var halo = tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        Assert.Contains(ctx.Rects, r => r.Color.Equals(tokens.BorderFocus) && r.Thickness == 1f);
        Assert.Contains(ctx.Rects, r => r.Color.Equals(halo) && r.Thickness == 3f);
    }

    [Fact]
    public void Underline_Focused_PaintsInnerOpaqueRingAndTranslucentHalo()
    {
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();
        new UnderlineTabStripRenderer().PaintStrip(
            ctx,
            MakeRc(TwoTabs(), TwoBounds(), activeIndex: 0, hoverIndex: -1, focusIndex: 1)
        );

        var halo = tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && r.Color.Equals(tokens.BorderFocus) && r.Thickness == 1f);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRectangle" && r.Color.Equals(halo) && r.Thickness == 3f);
    }

    [Fact]
    public void Segmented_Focused_PaintsInnerOpaqueRingAndTranslucentHalo()
    {
        var tokens = ThemeManager.Current;
        var ctx = new RecordingDrawingContext();
        new SegmentedTabStripRenderer().PaintStrip(
            ctx,
            MakeRc(TwoTabs(), TwoBounds(), activeIndex: 0, hoverIndex: -1, focusIndex: 1)
        );

        var halo = tokens.Primary.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(tokens.BorderFocus) && r.Thickness == 1f);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && r.Color.Equals(halo) && r.Thickness == 3f);
    }
}
