namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class ToolBarTests
{
    public ToolBarTests() => ThemeManager.Initialize();

    private static ToolBar Arranged(ToolBar tb, int w, int h)
    {
        tb.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(tb);
        tb.Width = w;
        tb.Height = h;
        tb.PerformLayout();
        return tb;
    }

    // ── Back-compat ──

    [Fact]
    public void CardVariantBordersEveryEdgeAtTheThemeRadius()
    {
        var bar = new ToolBar { Variant = ToolBarVariant.Card };
        var style = bar.CurrentBoxStyle;

        Assert.True(style.BorderThickness is { } edges && edges.IsUniform && edges.Left == 1);
        Assert.Equal(ThemeManager.Current.RadiusMd, style.Radius.TopLeft);

        // Paired positive: the SHARP axis gives a different number, so the check above is not passing
        // because both sides read one constant whatever the theme says.
        var restore = ThemeManager.RadiusAxis;
        try
        {
            ThemeManager.SetRadius(Radius.Sharp);
            Assert.Equal(
                0f,
                new ToolBar { Variant = ToolBarVariant.Card }
                    .CurrentBoxStyle
                    .Radius
                    .TopLeft
            );
        }
        finally
        {
            ThemeManager.SetRadius(restore);
        }
    }

    [Fact]
    public void Has_a_non_null_layout_by_default() => Assert.NotNull(new ToolBar().Layout);

    [Fact]
    public void Accepts_arbitrary_child_controls()
    {
        var tb = new ToolBar();
        var raw = new Button { Text = "Raw" };
        tb.Add(raw);
        Assert.Contains(raw, tb.Children);
    }

    // ── Structured item API ──

    [Fact]
    public void AddButton_creates_a_ghost_button_wired_to_a_command()
    {
        var tb = new ToolBar();
        bool clicked = false;
        var button = tb.AddButton("Save", onClick: () => clicked = true);
        Assert.Equal("Save", button.Text);
        Assert.Equal(ButtonVariant.Ghost, button.Variant);
        Assert.Contains(button, tb.Children);
        button.Command!.Execute(null);
        Assert.True(clicked);
    }

    [Fact]
    public void AddIconButton_creates_an_icon_only_ghost_button()
    {
        var button = new ToolBar().AddIconButton(IconKind.Bold);
        Assert.Equal(IconKind.Bold, button.Icon);
        Assert.Equal("", button.Text);
        Assert.Equal(ButtonVariant.Ghost, button.Variant);
    }

    [Fact]
    public void AddToggle_supports_text_and_icon_variants()
    {
        var tb = new ToolBar();
        var text = tb.AddToggle("B", isOn: true);
        Assert.True(text.IsOn);
        Assert.Equal("B", text.Text);
        var icon = tb.AddToggle(IconKind.Italic);
        Assert.Equal(IconKind.Italic, icon.Icon);
    }

    [Fact]
    public void AddSeparator_uses_the_cross_axis_and_is_inset()
    {
        var divider = new ToolBar().AddSeparator(); // horizontal bar → vertical separator
        Assert.Equal(Orientation.Vertical, divider.Orientation);
        Assert.True(divider.Margin.Horizontal > 0);
    }

    [Fact]
    public void AddSpacer_is_fixed_for_a_size_and_flexible_for_zero()
    {
        var tb = new ToolBar();
        Assert.IsType<SpacerControl>(tb.AddSpacer(10));
        Assert.IsType<ToolBarSpacer>(tb.AddSpacer());
    }

    [Fact]
    public void AddToggleGroup_builds_a_segmented_control()
    {
        var group = new ToolBar().AddToggleGroup("Left", "Center", "Right");
        Assert.Equal(3, group.Items.Count);
    }

    [Fact]
    public void TrailingHairline_UsesBorder_NotBorderSubtle()
    {
        var tb = new ToolBar();
        Assert.Equal(ThemeManager.Current.Border, tb.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Orientation_flips_separators_and_the_border_edge()
    {
        var tb = new ToolBar();
        var divider = tb.AddSeparator();
        Assert.Equal(Orientation.Vertical, divider.Orientation);
        Assert.Equal(1f, tb.CurrentBoxStyle.EffectiveBorderThickness.Bottom);
        Assert.Equal(0f, tb.CurrentBoxStyle.EffectiveBorderThickness.Right);

        tb.Orientation = Orientation.Vertical;
        Assert.Equal(Orientation.Horizontal, divider.Orientation); // re-oriented to the new cross axis
        Assert.Equal(1f, tb.CurrentBoxStyle.EffectiveBorderThickness.Right);
        Assert.Equal(0f, tb.CurrentBoxStyle.EffectiveBorderThickness.Bottom);
    }

    // ── Layout (flexible spacer, centering, fixed gap, vertical) ──

    [Fact]
    public void Flexible_spacer_pushes_trailing_items_to_the_end()
    {
        var tb = new ToolBar();
        var left = new Panel { Width = 40, Height = 30 };
        var right = new Panel { Width = 40, Height = 30 };
        tb.Add(left);
        tb.AddSpacer(); // flexible
        tb.Add(right);
        Arranged(tb, 300, 40);
        Assert.Equal(0, left.X);
        Assert.InRange(right.X + right.Width, 298, 300); // pinned to the far edge
    }

    [Fact]
    public void Items_are_centred_on_the_cross_axis()
    {
        var tb = new ToolBar();
        var item = new Panel { Width = 40, Height = 30 };
        tb.Add(item);
        Arranged(tb, 300, 40);
        Assert.Equal(5, item.Y); // (40 - 30) / 2
    }

    [Fact]
    public void Fixed_spacer_reserves_a_gap()
    {
        var tb = new ToolBar();
        var a = new Panel { Width = 20, Height = 20 };
        var b = new Panel { Width = 20, Height = 20 };
        tb.Add(a);
        tb.AddSpacer(50);
        tb.Add(b);
        Arranged(tb, 300, 40);
        Assert.Equal(78, b.X); // 20 + 4 + 50 + 4
    }

    [Fact]
    public void Vertical_toolbar_stacks_items_top_to_bottom()
    {
        var tb = new ToolBar { Orientation = Orientation.Vertical };
        var a = new Panel { Width = 30, Height = 30 };
        var b = new Panel { Width = 30, Height = 30 };
        tb.Add(a);
        tb.Add(b);
        Arranged(tb, 40, 300);
        Assert.Equal(0, a.Y);
        Assert.Equal(34, b.Y); // 30 + spacing 4
    }

    // ── Fluent builder ──

    [Fact]
    public void Builder_chains_all_item_kinds()
    {
        ToolBar tb = new ToolBarBuilder().Button("New").Separator().IconButton(IconKind.Save).Spacer().Toggle("B").Build();
        Assert.Equal(5, tb.Children.Count);
    }

    // ── Hug honesty (§13.1, Task 6.6): guard-only main-axis width/height (cross is content-derived) ──

    [Fact]
    public void Horizontal_Unbounded_FallsBackToFiniteDefaultWidth()
    {
        var tb = new ToolBar();
        var size = tb.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Width < int.MaxValue / 2, $"width must be finite, was {size.Width}");
        Assert.Equal(240, size.Width); // ToolBar.DefaultMainExtent
    }

    [Fact]
    public void Vertical_Unbounded_FallsBackToFiniteDefaultHeight()
    {
        var tb = new ToolBar { Orientation = Orientation.Vertical };
        var size = tb.MeasureOverride(new Size(int.MaxValue, int.MaxValue));
        Assert.True(size.Height < int.MaxValue / 2, $"height must be finite, was {size.Height}");
        Assert.Equal(240, size.Height); // ToolBar.DefaultMainExtent
    }

    [Fact]
    public void Horizontal_Bounded_ReportsAvailableWidth()
    {
        var tb = new ToolBar();
        Assert.Equal(500, tb.MeasureOverride(new Size(500, 200)).Width);
    }

    [Fact]
    public void Vertical_Bounded_ReportsAvailableHeight()
    {
        var tb = new ToolBar { Orientation = Orientation.Vertical };
        Assert.Equal(500, tb.MeasureOverride(new Size(200, 500)).Height);
    }

    // ── Variant ──

    [Fact]
    public void Variant_defaults_to_Default() => Assert.Equal(ToolBarVariant.Default, new ToolBar().Variant);

    [Fact]
    public void Default_variant_thickness_is_ControlHeight_plus_8()
    {
        var tb = new ToolBar();
        Assert.Equal(ThemeManager.Current.ControlHeight + 8, tb.MeasureOverride(new Size(500, 200)).Height);
    }

    [Fact]
    public void Flat_variant_has_no_background_or_border()
    {
        var tb = new ToolBar { Variant = ToolBarVariant.Flat };
        Assert.Null(tb.CurrentBoxStyle.Background);
        Assert.Null(tb.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Elevated_variant_has_a_shadow_and_rounded_corners_and_no_border()
    {
        var tb = new ToolBar { Variant = ToolBarVariant.Elevated };
        Assert.Equal(ThemeManager.Current.Raise1.Length, tb.CurrentBoxStyle.Shadows.Length);
        Assert.Equal(new CornerRadius(ThemeManager.Current.RadiusMd), tb.CurrentBoxStyle.Radius);
        Assert.Null(tb.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void Ide_variant_draws_hairlines_on_both_cross_edges()
    {
        var tb = new ToolBar { Variant = ToolBarVariant.Ide };
        Assert.Equal(ThemeManager.Current.Surface2, tb.CurrentBoxStyle.Background);
        Assert.Equal(1f, tb.CurrentBoxStyle.EffectiveBorderThickness.Top);
        Assert.Equal(1f, tb.CurrentBoxStyle.EffectiveBorderThickness.Bottom);

        tb.Orientation = Orientation.Vertical;
        Assert.Equal(1f, tb.CurrentBoxStyle.EffectiveBorderThickness.Left);
        Assert.Equal(1f, tb.CurrentBoxStyle.EffectiveBorderThickness.Right);
    }

    [Fact]
    public void Ide_variant_reduces_thickness_to_ControlHeightSm_plus_SpacingXs()
    {
        int expected = ThemeManager.Current.ControlHeightSm + ThemeManager.Current.SpacingXs;

        var horizontal = new ToolBar { Variant = ToolBarVariant.Ide };
        Assert.Equal(expected, horizontal.MeasureOverride(new Size(500, 200)).Height);

        var vertical = new ToolBar { Variant = ToolBarVariant.Ide, Orientation = Orientation.Vertical };
        Assert.Equal(expected, vertical.MeasureOverride(new Size(200, 500)).Width);
    }

    [Fact]
    public void AddToggleGroup_size_follows_the_variant()
    {
        Assert.Equal(FontSize.Sm, new ToolBar().AddToggleGroup("A").SizeVariant);
        Assert.Equal(
            FontSize.Sm,
            new ToolBar { Variant = ToolBarVariant.Ide }
                .AddToggleGroup("A")
                .SizeVariant
        );
        Assert.Equal(
            FontSize.Md,
            new ToolBar { Variant = ToolBarVariant.Flat }
                .AddToggleGroup("A")
                .SizeVariant
        );
        Assert.Equal(
            FontSize.Md,
            new ToolBar { Variant = ToolBarVariant.Elevated }
                .AddToggleGroup("A")
                .SizeVariant
        );
    }

    [Fact]
    public void Ide_thickness_tracks_the_live_density_axis_not_a_cached_value()
    {
        var tb = new ToolBar { Variant = ToolBarVariant.Ide };
        try
        {
            int comfortable = tb.MeasureOverride(new Size(500, 200)).Height;

            ThemeManager.SetDensity(Density.Compact);
            int compact = tb.MeasureOverride(new Size(500, 200)).Height;

            Assert.NotEqual(comfortable, compact);
            Assert.Equal(ThemeManager.Current.ControlHeightSm + ThemeManager.Current.SpacingXs, compact);
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void Builder_sets_the_Variant()
    {
        ToolBar tb = new ToolBarBuilder().Variant(ToolBarVariant.Elevated).Build();
        Assert.Equal(ToolBarVariant.Elevated, tb.Variant);
    }

    [Fact]
    public void Setting_Variant_after_AddToggleGroup_still_resizes_the_group()
    {
        var tb = new ToolBar();
        var group = tb.AddToggleGroup("Debug", "Release");
        tb.Variant = ToolBarVariant.Elevated;
        Assert.Equal(FontSize.Md, group.SizeVariant);
    }

    [Fact]
    public void Builder_ToggleGroup_then_Variant_matches_Variant_then_ToggleGroup()
    {
        ToolBar first = new ToolBarBuilder().ToggleGroup("Debug", "Release").Variant(ToolBarVariant.Elevated).Build();
        ToolBar second = new ToolBarBuilder().Variant(ToolBarVariant.Elevated).ToggleGroup("Debug", "Release").Build();

        var firstGroup = Assert.IsType<SegmentedControl>(first.Children[0]);
        var secondGroup = Assert.IsType<SegmentedControl>(second.Children[0]);
        Assert.Equal(secondGroup.SizeVariant, firstGroup.SizeVariant);
        Assert.Equal(FontSize.Md, firstGroup.SizeVariant);
    }
}
