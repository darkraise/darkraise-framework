namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Controls.Tabs.Rendering;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public sealed class TabFlatRenderingTests
{
    private static readonly Rectangle[] Bounds = [new(0, 0, 150, 28), new(150, 0, 150, 28), new(300, 0, 150, 28)];

    public TabFlatRenderingTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static TabItem[] Tabs() =>
        [new("Alpha") { IsClosable = true }, new("Beta") { IsClosable = true }, new("Gamma") { IsClosable = true }];

    private static RecordingDrawingContext Paint(
        int active,
        int hover,
        CloseGlyphVisibility glyph,
        TabItem[]? tabs = null,
        int focus = -1
    )
    {
        var ctx = new RecordingDrawingContext();
        new FlatTabStripRenderer().PaintStrip(
            ctx,
            new TabStripRenderContext
            {
                Position = TabPosition.Top,
                StripBounds = new Rectangle(0, 0, 450, 28),
                Tabs = tabs ?? Tabs(),
                TabBounds = Bounds,
                ActiveIndex = active,
                HoverIndex = hover,
                FocusIndex = focus,
                HasKeyboardFocus = focus >= 0,
                PressedCloseIndex = -1,
                CloseHoverIndex = -1,
                Tokens = ThemeManager.Current,
                CloseGlyph = glyph,
            }
        );
        return ctx;
    }

    // The close glyph sits CloseRightMargin from the tab's right edge and is CloseSize wide.
    private static bool CloseGlyphPainted(RecordingDrawingContext ctx, Rectangle tab)
    {
        float left = tab.X + tab.Width - TabGlyphLayout.CloseRightMargin - TabGlyphLayout.CloseSize;
        float right = tab.X + tab.Width - TabGlyphLayout.CloseRightMargin;
        return ctx.Rects.Any(r => r.X >= left - 0.5f && r.X + r.W <= right + 0.5f && r.W <= TabGlyphLayout.CloseSize);
    }

    [Fact]
    public void Keyboard_focus_rings_the_focused_tab_only()
    {
        var ctx = Paint(active: 0, hover: -1, CloseGlyphVisibility.Always, focus: 1);

        var rings = ctx.Rects.Where(r => r.Op == "DrawRectangle").ToArray();
        Assert.NotEmpty(rings);
        Assert.All(rings, r => Assert.True(r.X >= 140 && r.X + r.W <= 310, $"ring at {r.X}..{r.X + r.W}"));
        Assert.DoesNotContain(Paint(active: 0, hover: -1, CloseGlyphVisibility.Always).Rects, r => r.Op == "DrawRectangle");
    }

    [Fact]
    public void A_disabled_tab_paints_its_label_in_the_subtle_foreground()
    {
        TabItem[] tabs = [new("Alpha"), new("Beta"), new("Gamma") { IsEnabled = false }];

        var ctx = Paint(active: 0, hover: -1, CloseGlyphVisibility.Always, tabs);

        Assert.Equal(ThemeManager.Current.ForegroundSubtle, Assert.Single(ctx.Texts, x => x.Text == "Gamma").Color);
    }

    [Fact]
    public void The_active_tab_is_raised_with_a_top_accent_line_and_the_others_are_sunken()
    {
        var t = ThemeManager.Current;

        var ctx = Paint(active: 1, hover: -1, CloseGlyphVisibility.Always);

        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && r.Color == t.SurfaceRaised && r.X == 150 && r.W == 150 && r.H == 28
        );
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && r.Color == t.Primary.Base && r.X == 150 && r.Y == 0 && r.W == 150 && r.H == 2
        );
        foreach (var x in new[] { 0f, 300f })
            Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == t.SurfaceSunken && r.X == x && r.W == 150);
        Assert.DoesNotContain(ctx.Rects, r => r.Color == t.Primary.Base && r.X != 150);
    }

    [Fact]
    public void Neighbouring_tabs_are_separated_by_one_pixel_lines()
    {
        var t = ThemeManager.Current;

        var ctx = Paint(active: 0, hover: -1, CloseGlyphVisibility.Always);

        var separators = ctx
            .Rects.Where(r => r.Op == "FillRectangle" && r.Color == t.BorderSubtle && r.W == 1)
            .Select(r => r.X)
            .Order()
            .ToArray();
        Assert.Equal([149f, 299f], separators);
    }

    [Theory]
    [InlineData(CloseGlyphVisibility.Always, true, true, true)]
    [InlineData(CloseGlyphVisibility.ActiveOrHovered, true, true, false)]
    [InlineData(CloseGlyphVisibility.Hovered, false, true, false)]
    public void The_close_glyph_follows_its_visibility(CloseGlyphVisibility glyph, bool onActive, bool onHovered, bool onOther)
    {
        var ctx = Paint(active: 0, hover: 1, glyph);

        Assert.Equal(onActive, CloseGlyphPainted(ctx, Bounds[0]));
        Assert.Equal(onHovered, CloseGlyphPainted(ctx, Bounds[1]));
        Assert.Equal(onOther, CloseGlyphPainted(ctx, Bounds[2]));
    }

    [Fact]
    public void Templated_tabs_keep_the_strip_background_and_the_gated_close_glyph()
    {
        TabItem[] templated =
        [
            .. Tabs().Select(tab => new TabItem(tab.Header) { IsClosable = true, HeaderTemplate = _ => new Panel() }),
        ];

        var ctx = Paint(active: 0, hover: -1, CloseGlyphVisibility.ActiveOrHovered, templated);

        Assert.Contains(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == ThemeManager.Current.SurfaceRaised && r.X == 0);
        Assert.True(CloseGlyphPainted(ctx, Bounds[0]));
        Assert.False(CloseGlyphPainted(ctx, Bounds[1]));
        Assert.DoesNotContain(ctx.Texts, text => text.Text == "Alpha");
    }

    [Fact]
    public void The_control_hands_its_variant_and_close_glyph_option_to_the_strip()
    {
        var tc = new TabControl
        {
            Width = 450,
            Height = 200,
            Variant = TabVariant.Flat,
            Sizing = TabSizing.Fixed,
            FixedTabWidth = 150,
            CloseGlyph = CloseGlyphVisibility.Hovered,
        };
        tc.IsVisualNode = true;
        foreach (var tab in Tabs())
            tc.AddTab(tab);
        var ctx = new RecordingDrawingContext();

        tc.PaintContentForTest(ctx, new Rectangle(0, 0, 450, 200));

        Assert.Equal(CloseGlyphVisibility.Always, new TabControl().CloseGlyph);
        Assert.Contains(ctx.Rects, r => r.Color == ThemeManager.Current.SurfaceSunken);
        Assert.All(tc.TabBoundsForTest, b => Assert.False(CloseGlyphPainted(ctx, b)));
    }
}
