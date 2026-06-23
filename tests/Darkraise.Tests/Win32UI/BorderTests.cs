namespace Darkraise.Tests.Win32UI;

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
    public void Uniform_border_without_explicit_thickness_keeps_historical_layout()
    {
        var child = new Panel();
        var panel = new Panel { ShowBorder = true }; // uniform 1px, BorderThickness null
        panel.Add(child);
        panel.IsVisualNode = true;
        panel.Width = 100;
        panel.Height = 50;
        panel.PerformLayout();
        // No regression: the historical uniform-border case still fills the full bounds.
        Assert.Equal(0, child.X);
        Assert.Equal(0, child.Y);
        Assert.Equal(100, child.Width);
        Assert.Equal(50, child.Height);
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
