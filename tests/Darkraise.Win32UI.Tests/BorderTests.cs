namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

public class BorderThicknessTests
{
    [Fact]
    public void Uniform_ctor_sets_all_edges()
    {
        var t = new BorderThickness(3);
        Assert.Equal(3, t.Left);
        Assert.Equal(3, t.Top);
        Assert.Equal(3, t.Right);
        Assert.Equal(3, t.Bottom);
        Assert.True(t.IsUniform);
        Assert.Equal(3, t.Uniform);
        Assert.True(t.HasBorder);
        Assert.False(t.IsZero);
        Assert.Equal(6, t.Horizontal);
        Assert.Equal(6, t.Vertical);
    }

    [Fact]
    public void Symmetric_ctor_sets_horizontal_and_vertical()
    {
        var t = new BorderThickness(2, 5);
        Assert.Equal(2, t.Left);
        Assert.Equal(5, t.Top);
        Assert.Equal(2, t.Right);
        Assert.Equal(5, t.Bottom);
    }

    [Fact]
    public void Nonuniform_is_not_uniform_but_has_border()
    {
        var t = new BorderThickness(0, 0, 0, 1);
        Assert.False(t.IsUniform);
        Assert.True(t.HasBorder);
    }

    [Fact]
    public void Zero_has_no_border()
    {
        Assert.True(BorderThickness.Zero.IsZero);
        Assert.False(BorderThickness.Zero.HasBorder);
        Assert.True(BorderThickness.Zero.IsUniform);
    }
}

public class BoxStyleBorderThicknessTests
{
    [Fact]
    public void Effective_falls_back_to_uniform_border_width()
    {
        var e = new BoxStyle { BorderWidth = 2f }.EffectiveBorderThickness;
        Assert.True(e.IsUniform);
        Assert.Equal(2f, e.Uniform);
    }

    [Fact]
    public void Effective_uses_explicit_thickness_when_set()
    {
        var e = new BoxStyle { BorderWidth = 2f, BorderThickness = new BorderThickness(0, 0, 0, 4) }.EffectiveBorderThickness;
        Assert.Equal(4f, e.Bottom);
        Assert.Equal(0f, e.Top);
        Assert.False(e.IsUniform);
    }

    [Fact]
    public void Default_box_has_zero_effective_thickness()
    {
        Assert.True(BoxStyle.Default.EffectiveBorderThickness.IsZero);
    }
}

[Collection("ThemeManager")]
public class BorderControlTests
{
    public BorderControlTests() => ThemeManager.Initialize();

    [Fact]
    public void Default_thickness_is_uniform_1px()
    {
        // No override set → the border defaults to a uniform 1px edge via ComputeBoxStyle.
        var effective = new Border().CurrentBoxStyle.EffectiveBorderThickness;
        Assert.True(effective.IsUniform);
        Assert.Equal(1f, effective.Uniform);
    }

    [Fact]
    public void Border_color_defaults_to_theme_border()
    {
        Assert.Equal(ThemeManager.Current.Border, new Border().CurrentBoxStyle.BorderColor!.Value);
    }

    [Fact]
    public void Radius_defaults_to_theme_radius_when_unset()
    {
        var initial = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Rounded);
            Assert.Equal(ThemeManager.Current.RadiusLg, (int)new Border().CurrentBoxStyle.Radius.TopLeft);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }

    [Fact]
    public void Explicit_radius_overrides_theme_default()
    {
        Assert.Equal(
            3,
            (int)
                new Border { CornerRadius = 3 }
                    .CurrentBoxStyle
                    .Radius
                    .TopLeft
        );
    }

    [Fact]
    public void Thickness_threads_into_box_style()
    {
        var b = new Border { BorderThickness = new BorderThickness(0, 0, 0, 4) };
        Assert.Equal(new BorderThickness(0, 0, 0, 4), b.CurrentBoxStyle.BorderThickness);
    }

    [Fact]
    public void Measure_adds_border_and_padding_to_child()
    {
        var b = new Border
        {
            BorderThickness = new BorderThickness(2),
            Padding = new Padding(5),
            Child = new Panel { Width = 100, Height = 40 },
        };
        var size = b.MeasureOverride(new Size(1000, 1000));
        Assert.Equal(100 + 2 * 2 + 2 * 5, size.Width);
        Assert.Equal(40 + 2 * 2 + 2 * 5, size.Height);
    }

    [Fact]
    public void Layout_insets_child_by_border_and_padding()
    {
        var child = new Panel();
        var b = new Border
        {
            BorderThickness = new BorderThickness(2),
            Padding = new Padding(5),
            Child = child,
        };
        b.IsVisualNode = true;
        b.Width = 200;
        b.Height = 100;
        b.PerformLayout();
        Assert.Equal(7, child.X); // 2px border + 5px padding
        Assert.Equal(7, child.Y);
        Assert.Equal(200 - 14, child.Width);
        Assert.Equal(100 - 14, child.Height);
    }
}

// The universal BorderColor / BorderThickness / CornerRadius knobs on Control apply to ANY box-model
// control without per-control code — proven here against Card and Panel.
[Collection("ThemeManager")]
public class UniversalBorderOverrideTests
{
    public UniversalBorderOverrideTests() => ThemeManager.Initialize();

    [Fact]
    public void Border_color_override_applies_to_any_control()
    {
        var red = ThemeManager.Current.Destructive.Base;
        Assert.Equal(
            red,
            new Card { BorderColor = red }
                .CurrentBoxStyle
                .BorderColor!
                .Value
        );
    }

    [Fact]
    public void Border_color_override_gives_a_borderless_control_a_1px_edge()
    {
        var red = ThemeManager.Current.Destructive.Base;
        var panel = new Panel { BorderColor = red }; // no ShowBorder
        Assert.Equal(red, panel.CurrentBoxStyle.BorderColor!.Value);
        Assert.Equal(1f, panel.CurrentBoxStyle.EffectiveBorderThickness.Uniform);
    }

    [Fact]
    public void Thickness_override_defaults_colour_to_theme_border()
    {
        var panel = new Panel { BorderThickness = new BorderThickness(0, 0, 0, 2) };
        Assert.Equal(ThemeManager.Current.Border, panel.CurrentBoxStyle.BorderColor!.Value);
        Assert.Equal(2f, panel.CurrentBoxStyle.EffectiveBorderThickness.Bottom);
    }

    [Fact]
    public void Corner_radius_override_applies_to_any_control()
    {
        Assert.Equal(
            2,
            (int)
                new Card { CornerRadius = 2 }
                    .CurrentBoxStyle
                    .Radius
                    .TopLeft
        );
    }

    [Fact]
    public void No_overrides_leaves_the_control_unchanged()
    {
        var panel = new Panel();
        Assert.Null(panel.CurrentBoxStyle.BorderColor);
        Assert.True(panel.CurrentBoxStyle.EffectiveBorderThickness.IsZero);
    }

    [Fact]
    public void Token_radius_controls_are_not_pinned_by_a_stale_override()
    {
        // Regression: Alert/SidebarItem set their radius from theme tokens in ComputeBoxStyle. They must
        // NOT carry a hardcoded CornerRadius override that would pin the radius and break axis tracking.
        var initial = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Rounded);
            Assert.Equal(ThemeManager.Current.RadiusLg, (int)new Alert().CurrentBoxStyle.Radius.TopLeft);
            Assert.Equal(ThemeManager.Current.RadiusMd, (int)new SidebarItem(IconKind.Bell, "x").CurrentBoxStyle.Radius.TopLeft);

            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(0, (int)new Alert().CurrentBoxStyle.Radius.TopLeft);
        }
        finally
        {
            ThemeManager.SetRadius(initial);
        }
    }
}

[Collection("ThemeManager")]
public class PanelBorderThicknessTests
{
    public PanelBorderThicknessTests() => ThemeManager.Initialize();

    [Fact]
    public void Per_edge_border_insets_children_in_layout()
    {
        var child = new Panel();
        var panel = new Panel { ShowBorder = true, BorderThickness = new BorderThickness(0, 0, 0, 3) };
        panel.Add(child);
        panel.IsVisualNode = true;
        panel.Width = 100;
        panel.Height = 50;
        panel.PerformLayout();
        // Auto-fill: child fills the bounds minus the 3px bottom border, not over it.
        Assert.Equal(0, child.X);
        Assert.Equal(0, child.Y);
        Assert.Equal(100, child.Width);
        Assert.Equal(50 - 3, child.Height);
    }

    [Fact]
    public void Uniform_border_without_explicit_thickness_insets_children_by_its_width()
    {
        var child = new Panel();
        var panel = new Panel { ShowBorder = true }; // uniform 1px, BorderThickness null
        panel.Add(child);
        panel.IsVisualNode = true;
        panel.Width = 100;
        panel.Height = 50;
        panel.PerformLayout();
        Assert.Equal(new Rectangle(1, 1, 98, 48), child.Bounds);
    }

    [Fact]
    public void Border_colour_override_alone_insets_children_by_the_border_it_turns_on()
    {
        var child = new Panel();
        var panel = new Panel { BorderColor = ThemeManager.Current.Destructive.Base };
        panel.Add(child);
        panel.IsVisualNode = true;
        panel.Width = 100;
        panel.Height = 50;
        panel.PerformLayout();
        Assert.Equal(new Rectangle(1, 1, 98, 48), child.Bounds);
    }

    [Fact]
    public void Uniform_border_is_measured_around_the_children()
    {
        var panel = new Panel { ShowBorder = true, Padding = new Padding(2, 3, 4, 5) };
        panel.Add(new Darkraise.Win32UI.Tests.Layout.LayoutProbe(20, 30));
        Assert.Equal(new Size(20 + 6 + 2, 30 + 8 + 2), panel.Measure(new Size(300, 300)));

        var stacked = new Panel { ShowBorder = true, Layout = new StackLayout(Orientation.Vertical) };
        stacked.Add(new Darkraise.Win32UI.Tests.Layout.LayoutProbe(20, 30));
        Assert.Equal(new Size(22, 32), stacked.Measure(new Size(300, 300)));
    }

    [Fact]
    public void Without_a_layout_children_start_inside_the_left_and_top_border_and_the_padding()
    {
        var child = new Panel();
        var panel = new Panel { BorderThickness = new BorderThickness(2, 3, 0, 0), Padding = new Padding(5, 7, 0, 0) };
        panel.Add(child);
        panel.IsVisualNode = true;
        panel.Width = 100;
        panel.Height = 50;
        panel.PerformLayout();
        Assert.Equal(new Rectangle(7, 10, 93, 40), child.Bounds);
    }

    [Theory]
    [InlineData("AdornedInput")]
    [InlineData("NumberInput")]
    [InlineData("PasswordInput")]
    [InlineData("DateInput")]
    [InlineData("TimePicker")]
    [InlineData("DatePicker")]
    public void A_field_composite_spans_its_border_and_keeps_the_control_height(string kind)
    {
        Panel field = kind switch
        {
            "AdornedInput" => new AdornedInput(),
            "NumberInput" => new NumberInput(),
            "PasswordInput" => new PasswordInput(),
            "DateInput" => new DateInput(),
            "TimePicker" => new TimePicker(),
            "DatePicker" => new DatePicker(),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        Assert.Equal(ThemeManager.Current.ControlHeight, field.Measure(new Size(300, 300)).Height);
    }

    [Fact]
    public void With_a_layout_children_start_inside_the_left_and_top_border_and_the_padding()
    {
        var child = new Panel();
        var panel = new Panel
        {
            BorderThickness = new BorderThickness(2, 3, 0, 0),
            Padding = new Padding(5, 7, 0, 0),
            Layout = new StackLayout(Orientation.Vertical),
        };
        panel.Add(child);
        panel.IsVisualNode = true;
        panel.Width = 100;
        panel.Height = 50;
        panel.PerformLayout();
        Assert.Equal(7, child.X);
        Assert.Equal(10, child.Y);
        Assert.Equal(93, child.Width);
    }
}

[Collection("ThemeManager")]
public class BorderRenderTests
{
    public BorderRenderTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Render(Control c, int w, int h)
    {
        c.Width = w;
        c.Height = h;
        c.IsVisualNode = true;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(c, ctx, w, h);
        return ctx;
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

    [Fact]
    public void Uniform_border_strokes_a_rounded_rect()
    {
        var red = ThemeManager.Current.Destructive.Base;
        var b = new Border { BorderColor = red, CornerRadius = 8 }; // default uniform 1px
        var ctx = Render(b, 120, 60);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, red));
    }

    [Fact]
    public void Per_edge_border_paints_edge_rects_with_square_corners()
    {
        var red = ThemeManager.Current.Destructive.Base;
        var b = new Border { BorderColor = red, BorderThickness = new BorderThickness(0, 0, 0, 4) };
        var ctx = Render(b, 120, 60);

        // Per-edge borders render as filled edge rectangles (square corners), never a rounded/rect stroke.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, red));
        // A single bottom edge: full width, 4px tall, at the bottom.
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && SameRgb(r.Color, red) && r.Y >= 55 && r.W >= 119 && System.Math.Abs(r.H - 4) < 0.5f
        );
        // No top edge (top thickness is zero).
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, red) && r.Y < 1);
    }

    [Fact]
    public void Thick_opaque_bordered_rounded_uses_concentric_fill_not_a_stroke()
    {
        // A thick rounded border over an OPAQUE background renders as two concentric fills (CSS border-box):
        // the border colour spanning the full bounds, the surface on the inner rounded rect. A centred
        // stroke would leave a wedge gap at each inner corner of a thick rounded border.
        var red = ThemeManager.Current.Destructive.Base;
        var b = new Border
        {
            BorderColor = red,
            Background = ThemeManager.Current.Surface2,
            BorderThickness = new BorderThickness(4),
            CornerRadius = 12,
        };
        var ctx = Render(b, 120, 60);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && SameRgb(r.Color, red) && r.X < 0.6f && r.W >= 119);
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, red));
    }
}

// Pure-struct tests for the CENTRAL border/focus-ring geometry on BoxStyle — the single source of truth
// every painter (the render pass and HWND controls like TextBox) consumes.
public class EffectiveGeometryTests
{
    private static readonly Color C = new(200, 50, 50);

    [Fact]
    public void Effective_radius_keeps_radius_for_a_uniform_border()
    {
        var s = new BoxStyle
        {
            BorderColor = C,
            BorderWidth = 2f,
            Radius = new CornerRadius(8),
        };
        Assert.Equal(8f, s.EffectiveRadius.TopLeft);
    }

    [Fact]
    public void Effective_radius_is_square_for_a_per_edge_border()
    {
        // A per-edge (non-uniform) border renders square corners, so the effective radius collapses to zero.
        var s = new BoxStyle
        {
            BorderColor = C,
            BorderThickness = new BorderThickness(0, 0, 0, 3),
            Radius = new CornerRadius(8),
        };
        Assert.Equal(CornerRadius.Zero, s.EffectiveRadius);
    }

    [Fact]
    public void Effective_radius_keeps_radius_when_there_is_no_border()
    {
        var s = new BoxStyle { Background = C, Radius = new CornerRadius(8) };
        Assert.Equal(8f, s.EffectiveRadius.TopLeft);
    }

    [Fact]
    public void Focus_ring_width_grows_to_a_uniform_border()
    {
        var s = new BoxStyle
        {
            BorderColor = C,
            BorderWidth = 3f,
            FocusRing = new FocusRing(C, 2f, 0f),
        };
        Assert.Equal(3f, s.EffectiveFocusRingWidth);
    }

    [Fact]
    public void Focus_ring_width_keeps_designed_width_for_a_per_edge_border()
    {
        // No single thickness to match, so the ring keeps its designed width (and renders square).
        var s = new BoxStyle
        {
            BorderColor = C,
            BorderThickness = new BorderThickness(0, 0, 0, 3),
            FocusRing = new FocusRing(C, 2f, 0f),
        };
        Assert.Equal(2f, s.EffectiveFocusRingWidth);
    }

    [Fact]
    public void Focus_ring_width_keeps_designed_width_when_border_is_thinner()
    {
        var s = new BoxStyle
        {
            BorderColor = C,
            BorderWidth = 1f,
            FocusRing = new FocusRing(C, 2f, 0f),
        };
        Assert.Equal(2f, s.EffectiveFocusRingWidth);
    }

    [Fact]
    public void Focus_ring_width_is_zero_without_a_ring()
    {
        Assert.Equal(0f, new BoxStyle { BorderColor = C, BorderWidth = 3f }.EffectiveFocusRingWidth);
    }
}

// The focus/highlight outline tracks the control's PAINTED border via the central BoxStyle geometry: a thick
// uniform border yields an equally thick ring at the same radius; a per-edge border yields a square ring at
// the designed width; a borderless control keeps its designed ring so focus never becomes invisible.
[Collection("ThemeManager")]
public class FocusRingBorderMatchTests
{
    public FocusRingBorderMatchTests() => ThemeManager.Initialize();

    [Fact]
    public void Focus_ring_grows_to_match_a_thick_uniform_border()
    {
        // Order matters: the BorderThickness setter caches the box style, so focus is set first (production
        // sets IsFocusVisible then invalidates via OnGotFocus, so the recompute order is equivalent).
        var btn = new Button { IsFocusVisible = true, BorderThickness = new BorderThickness(3) };
        Assert.Equal(3f, btn.CurrentBoxStyle.EffectiveFocusRingWidth);
    }

    [Fact]
    public void Focus_ring_keeps_its_width_when_the_border_is_thinner()
    {
        // A 1px border is thinner than the button's 3px default halo → the halo width is unchanged.
        var btn = new Button { IsFocusVisible = true, BorderThickness = new BorderThickness(1) };
        Assert.Equal(3f, btn.CurrentBoxStyle.EffectiveFocusRingWidth);
    }

    [Fact]
    public void Per_edge_bordered_control_paints_square_corners()
    {
        var btn = new Button { IsFocusVisible = true, BorderThickness = new BorderThickness(0, 0, 0, 3) };
        Assert.Equal(CornerRadius.Zero, btn.CurrentBoxStyle.EffectiveRadius);
    }

    [Fact]
    public void Borderless_focused_control_keeps_a_visible_ring()
    {
        // No border → the ring must NOT collapse to zero width (focus would become invisible).
        var btn = new Button { IsFocusVisible = true };
        Assert.NotNull(btn.CurrentBoxStyle.FocusRing);
        Assert.True(btn.CurrentBoxStyle.EffectiveFocusRingWidth >= 2f);
    }

    [Fact]
    public void Ring_is_painted_rounded_at_the_matched_thickness_for_a_uniform_border()
    {
        var btn = new Button { IsFocusVisible = true, BorderThickness = new BorderThickness(3) };
        btn.Width = 120;
        btn.Height = 40;
        btn.IsVisualNode = true;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(btn, ctx, 120, 40);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawRoundedRect" && System.Math.Abs(r.Thickness - 3f) < 0.5f);
    }

    [Fact]
    public void Focus_indicator_mirrors_a_per_edge_border()
    {
        // The core requirement: a bottom-only 3px border focuses ONLY the bottom edge (full width, 3px), in
        // the ring colour — never a 4-edge ring, and never any stroke on the unbordered edges.
        var btn = new Button { IsFocusVisible = true, BorderThickness = new BorderThickness(0, 0, 0, 3) };
        btn.Width = 120;
        btn.Height = 40;
        btn.IsVisualNode = true;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(btn, ctx, 120, 40);
        // Per-edge focus recolors the painted edge with the opaque inner-ring colour (BorderFocus), not the
        // translucent outer halo — a 25%-alpha edge would barely read as focused.
        var ringColor = FocusRing.Default(ThemeManager.Current).InnerColor!.Value;
        bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;
        // Bottom edge focused: a full-width 3px band at the bottom, in the ring colour.
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "FillRectangle"
                && SameRgb(r.Color, ringColor)
                && r.Y >= 36
                && r.W >= 119
                && System.Math.Abs(r.H - 3f) < 0.5f
        );
        // No top-edge focus stroke (top thickness is zero) and no 4-edge ring outline.
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRectangle" && SameRgb(r.Color, ringColor) && r.Y < 1f);
        Assert.DoesNotContain(
            ctx.Rects,
            r => (r.Op == "DrawRectangle" || r.Op == "DrawRoundedRect") && SameRgb(r.Color, ringColor)
        );
    }

    [Fact]
    public void TextBox_consumes_central_chrome_for_a_per_edge_border()
    {
        // Regression: TextBox.OnPaint used to hand-draw with style.Radius.Uniform (asserts on a non-uniform
        // radius) and style.BorderWidth (ignored per-edge thickness). It now calls the central PaintBoxChrome
        // + PaintFocusRing, so a per-edge border paints a square full-width bottom edge, never a rounded stroke.
        var tb = new TextBox { IsFocused = true, BorderThickness = new BorderThickness(0, 0, 0, 3) };
        var ctx = new RecordingDrawingContext();
        tb.OnPaint(new PaintEventArgs(ctx, new Rectangle(0, 0, 200, 36)));
        var border = tb.CurrentBoxStyle.BorderColor!.Value;
        bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && SameRgb(r.Color, border) && System.Math.Abs(r.H - 3f) < 0.5f && r.W >= 199
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawRoundedRect" && SameRgb(r.Color, border));
    }

    [Fact]
    public void Uniform_thickness_override_threads_into_border_width()
    {
        // Single-stroke paint paths (TextBox.OnPaint, FillRoundedRectWithBorder) read BorderWidth, so a
        // uniform thickness override must update it — not only EffectiveBorderThickness.
        Assert.Equal(
            3f,
            new Border { BorderThickness = new BorderThickness(3) }
                .CurrentBoxStyle
                .BorderWidth
        );
    }

    [Fact]
    public void Per_edge_thickness_override_leaves_border_width_alone()
    {
        var s = new Border { BorderThickness = new BorderThickness(0, 0, 0, 4) }.CurrentBoxStyle;
        Assert.Equal(1f, s.BorderWidth); // Border's own uniform 1px default, untouched
        Assert.Equal(4f, s.EffectiveBorderThickness.Bottom);
    }
}
