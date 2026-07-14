namespace Darkraise.Tests.Win32UI;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 7.1 (A-17): the ButtonGroup fused-segment rebuild — per-corner outer radius, the -1px
/// divider-overlap arrangement, the border-pin/disabled-BorderSubtle rule, and the hover/press/
/// focus-visible z-order bump. Covers acceptance tests (a)-(i) from
/// docs/superpowers/specs/2026-07-13-buttongroup-fused-design.md §Tests; (h) is the pre-existing
/// RovingGroupKeyboardTests ButtonGroup_* suite, left untouched and verified by the full run.
/// </summary>
[Collection("ThemeManager")]
public class ButtonGroupFusedSegmentTests
{
    public ButtonGroupFusedSegmentTests() => ThemeManager.Initialize();

    private static ButtonGroup BuildGroup(params Button[] buttons)
    {
        var group = new ButtonGroup { IsVisualNode = true };
        foreach (var b in buttons)
            group.Add(b);
        return group;
    }

    private static void Arrange(ButtonGroup group)
    {
        var size = group.Measure(new Size(2000, 2000));
        group.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
    }

    // ── (a) -1px overlap: group width = Σ children − (n−1), adjacent borders coincide ──

    [Fact]
    public void ThreeSegments_OverlapBy1px_GroupWidthIsSumMinusTwo()
    {
        var b1 = new Button { Text = "Copy", Variant = ButtonVariant.Secondary };
        var b2 = new Button { Text = "Cut", Variant = ButtonVariant.Secondary };
        var b3 = new Button { Text = "Paste", Variant = ButtonVariant.Secondary };
        var group = BuildGroup(b1, b2, b3);
        Arrange(group);

        Assert.Equal(b1.Width + b2.Width + b3.Width - 2, group.Width);
        Assert.Equal(b1.X + b1.Width - 1, b2.X); // seam 1: shared hairline column
        Assert.Equal(b2.X + b2.Width - 1, b3.X); // seam 2
    }

    // ── (b) per-corner radii: First left-rounded, Last right-rounded, Middle square ──

    [Fact]
    public void ThreeSegments_EndsRoundOuterCornersOnly_MiddleIsSquare()
    {
        var b1 = new Button { Text = "A" };
        var b2 = new Button { Text = "B" };
        var b3 = new Button { Text = "C" };
        BuildGroup(b1, b2, b3);

        float r = ThemeManager.Current.RadiusButton;
        Assert.Equal(new CornerRadius(r, 0, 0, r), b1.CurrentBoxStyle.Radius);
        Assert.Equal(CornerRadius.Zero, b2.CurrentBoxStyle.Radius);
        Assert.Equal(new CornerRadius(0, r, r, 0), b3.CurrentBoxStyle.Radius);
    }

    // ── (c) hovered middle segment paints AFTER its neighbors; its fill stays inside its own seam ──

    [Fact]
    public void HoveredMiddleSegment_PaintsAfterNeighbors_FillStaysWithinItsOwnBounds()
    {
        var b1 = new Button { Text = "A", Variant = ButtonVariant.Secondary };
        var b2 = new Button { Text = "B", Variant = ButtonVariant.Secondary };
        var b3 = new Button { Text = "C", Variant = ButtonVariant.Secondary };
        var group = BuildGroup(b1, b2, b3);
        Arrange(group);

        b2.IsHovered = true;
        b2.OnMouseEnter();
        Assert.True(b2.PaintOnTop);
        Assert.False(b1.PaintOnTop);
        Assert.False(b3.PaintOnTop);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(group, ctx, group.Width, group.Height);

        int siblingMaxSeq = ctx.Rects.Where(r => r.X == b1.X || r.X == b3.X).Max(r => r.Sequence);
        int middleMinSeq = ctx.Rects.Where(r => r.X == b2.X).Min(r => r.Sequence);
        Assert.True(middleMinSeq > siblingMaxSeq);

        // Its own inset background fill (uniquely identified by the Secondary hover color — the
        // host-relative step above the Surface1 rest fill on this base-hosted group, so Surface2;
        // neither resting sibling uses it) never crosses into a neighbor's territory.
        var b2Fill = ctx.Rects.First(r => r.Color == ThemeManager.Current.Surface2);
        Assert.True(b2Fill.X >= b2.X);
        Assert.True(b2Fill.X + b2Fill.W <= b2.X + b2.Width);
    }

    // ── (d) focus-visible segment's halo paints above its neighbors ──

    [Fact]
    public void FocusVisibleSegment_HaloPaintsAboveNeighbors()
    {
        var b1 = new Button { Text = "A", Variant = ButtonVariant.Secondary };
        var b2 = new Button { Text = "B", Variant = ButtonVariant.Secondary };
        var b3 = new Button { Text = "C", Variant = ButtonVariant.Secondary };
        var group = BuildGroup(b1, b2, b3);
        Arrange(group);

        b2.IsFocusVisible = true;
        b2.OnGotFocus();
        Assert.True(b2.PaintOnTop);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(group, ctx, group.Width, group.Height);

        var ring = FocusRing.Default(ThemeManager.Current);
        var haloOps = ctx.Rects.Where(r => r.Color == ring.Color).ToList();
        Assert.NotEmpty(haloOps);

        int siblingMaxSeq = ctx.Rects.Where(r => r.X == b1.X || r.X == b3.X).Max(r => r.Sequence);
        Assert.True(haloOps.Min(r => r.Sequence) > siblingMaxSeq);
    }

    // ── (e) grouped hover does NOT change border color (Outline variant divider pin) ──

    [Fact]
    public void GroupedOutlineSegment_HoverDoesNotChangeBorderColor()
    {
        var b1 = new Button { Text = "A", Variant = ButtonVariant.Outline };
        var b2 = new Button { Text = "B", Variant = ButtonVariant.Outline };
        BuildGroup(b1, b2);

        var restBorder = ThemeManager.Current.Primary.Base.WithAlpha(153);
        Assert.Equal(restBorder, b1.CurrentBoxStyle.BorderColor);

        b1.IsHovered = true;
        b1.OnMouseEnter();

        Assert.Equal(restBorder, b1.CurrentBoxStyle.BorderColor); // pinned — no hover-alpha bump
    }

    // ── (f) disabled segment's divider drops to BorderSubtle ──

    [Fact]
    public void GroupedSegment_Disabled_BorderDropsToBorderSubtle()
    {
        var b1 = new Button { Text = "A", Variant = ButtonVariant.Secondary };
        var b2 = new Button { Text = "B", Variant = ButtonVariant.Secondary };
        var b3 = new Button { Text = "C", Variant = ButtonVariant.Secondary };
        BuildGroup(b1, b2, b3);

        b2.Enabled = false;

        Assert.Equal(ThemeManager.Current.BorderSubtle, b2.CurrentBoxStyle.BorderColor);
        Assert.Equal(ThemeManager.Current.Border, b1.CurrentBoxStyle.BorderColor); // untouched sibling
    }

    // ── (g) standalone Button (GroupPosition None) box style is bit-identical to today ──

    [Fact]
    public void StandaloneButton_BoxStyleUnaffectedByGrouping_RegressionPin()
    {
        var button = new Button { Text = "Solo", Variant = ButtonVariant.Outline };
        var tokens = ThemeManager.Current;

        // FULL struct equality against the pre-7.1 Outline rest recipe, not just spot-checked
        // fields — any grouped-path leak into the standalone style (radius, border pin, focus
        // ring, clip, opacity, shadows) fails this pin.
        var expected = new BoxStyle
        {
            Background = null, // Outline at rest is transparent, which ComputeBoxStyle maps to null
            BorderColor = tokens.Primary.Base.WithAlpha(153),
            BorderWidth = 1f,
            Radius = new CornerRadius(tokens.RadiusButton),
            FocusRing = null,
        };
        Assert.Equal(expected, button.CurrentBoxStyle);

        button.IsHovered = true;
        button.OnMouseEnter();

        // Standalone Outline still shifts its border on hover — the pin is group-scoped only.
        Assert.Equal(tokens.Primary.Base.WithAlpha(230), button.CurrentBoxStyle.BorderColor);
        Assert.False(button.PaintOnTop); // no z-order churn outside a group
    }

    // ── (i) single-child group rounds all corners (Sole) ──

    [Fact]
    public void SingleChildGroup_RoundsAllCorners_Sole()
    {
        var b1 = new Button { Text = "Only" };
        BuildGroup(b1);

        float r = ThemeManager.Current.RadiusButton;
        Assert.Equal(new CornerRadius(r), b1.CurrentBoxStyle.Radius);
        Assert.True(b1.CurrentBoxStyle.Radius.IsUniform);
    }
}
