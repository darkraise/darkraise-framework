namespace Darkraise.Win32UI.Tests;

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

    // ══ T-3.1: painted seam hairlines for the solid-fill, border-free variants ══════════════════
    //
    // The -1px overlap only produces a divider for variants that HAVE a border to collapse. Primary,
    // Destructive and Warning have none, so the group paints the hairline itself. Every geometry
    // assertion below is absolute: segments are pinned to SegW x SegH so the seams land at fixed x
    // positions computed from those constants alone, never read back off the code under test.

    private const int SegW = 80;
    private const int SegH = 32;

    /// <summary>The documented on-fill seam alpha (25% of the variant's own on-color).</summary>
    private const byte SeamAlpha = 64;

    // Three 80px segments overlapping by 1px: [0,80) [79,159) [158,238). Interior seams are the
    // shared columns 79 and 158; a 1px stroke centres on x + 0.5.
    private const float FirstSeamX = SegW - 1 + 0.5f;
    private const float SecondSeamX = SegW * 2 - 2 + 0.5f;

    private static Button Seg(ButtonVariant variant, bool enabled = true) =>
        new()
        {
            Text = "X",
            Variant = variant,
            Enabled = enabled,
        };

    private static ButtonGroup SizedGroup(params Button[] segments)
    {
        var group = new ButtonGroup { IsVisualNode = true };
        foreach (var b in segments)
        {
            b.Width = SegW;
            b.Height = SegH;
            group.Add(b);
        }
        Arrange(group);
        return group;
    }

    private static RecordingDrawingContext Render(ButtonGroup group)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(group, ctx, group.Width, group.Height);
        return ctx;
    }

    private static List<RecordingDrawingContext.RecordedRect> Seams(ButtonGroup group) =>
        Render(group).Rects.Where(r => r.Op == "DrawLine").ToList();

    [Fact]
    public void PrimaryGroup_PaintsOneHairlineAtEveryInteriorSeam()
    {
        var group = SizedGroup(Seg(ButtonVariant.Primary), Seg(ButtonVariant.Primary), Seg(ButtonVariant.Primary));
        Assert.Equal(SegW * 3 - 2, group.Width); // 238 — the -1px overlap the seams sit on

        var seams = Seams(group);
        var expected = ThemeManager.Current.Primary.Foreground.WithAlpha(SeamAlpha);

        Assert.Equal(2, seams.Count);
        Assert.Equal(FirstSeamX, seams[0].X); // 79.5
        Assert.Equal(SecondSeamX, seams[1].X); // 158.5
        Assert.All(
            seams,
            s =>
            {
                Assert.Equal(expected, s.Color);
                Assert.Equal(1f, s.Thickness);
                Assert.Equal(0f, s.W); // vertical
                Assert.Equal(0f, s.Y);
                Assert.Equal(SegH, s.H); // full segment height
            }
        );
    }

    [Fact]
    public void DestructiveAndWarningGroups_PaintTheirOwnOnColorHairline()
    {
        var destructive = Assert.Single(Seams(SizedGroup(Seg(ButtonVariant.Destructive), Seg(ButtonVariant.Destructive))));
        Assert.Equal(ThemeManager.Current.Destructive.Foreground.WithAlpha(SeamAlpha), destructive.Color);
        Assert.Equal(FirstSeamX, destructive.X);

        var warning = Assert.Single(Seams(SizedGroup(Seg(ButtonVariant.Warning), Seg(ButtonVariant.Warning))));
        Assert.Equal(ThemeManager.Current.Warning.Foreground.WithAlpha(SeamAlpha), warning.Color);
        Assert.Equal(FirstSeamX, warning.X);
    }

    [Fact]
    public void BorderedAndGhostGroups_PaintNoHairline()
    {
        // Secondary/Outline already own a real border that the -1px overlap collapses into the
        // divider — painting a second one would double the seam. Ghost has no fill for a hairline
        // to sit on, so it stays seamless.
        Assert.Empty(Seams(SizedGroup(Seg(ButtonVariant.Secondary), Seg(ButtonVariant.Secondary))));
        Assert.Empty(Seams(SizedGroup(Seg(ButtonVariant.Outline), Seg(ButtonVariant.Outline))));
        Assert.Empty(Seams(SizedGroup(Seg(ButtonVariant.Ghost), Seg(ButtonVariant.Ghost))));
    }

    [Fact]
    public void MixedGroup_PaintsAHairlineOnlyBetweenTwoSolidFillSegments()
    {
        var group = SizedGroup(Seg(ButtonVariant.Primary), Seg(ButtonVariant.Primary), Seg(ButtonVariant.Secondary));

        // Seam 1 (Primary|Primary) is painted; seam 2 (Primary|Secondary) is not — Secondary brings
        // its own border to that seam, so a painted hairline would double it.
        var seam = Assert.Single(Seams(group));
        Assert.Equal(FirstSeamX, seam.X);
    }

    [Fact]
    public void PrimaryGroup_DisabledSegment_DimsBothOfItsHairlines()
    {
        var group = SizedGroup(
            Seg(ButtonVariant.Primary),
            Seg(ButtonVariant.Primary, enabled: false),
            Seg(ButtonVariant.Primary)
        );

        // The disabled segment's own 45% dim lives in an opacity layer the group's foreground pass
        // sits outside of, so the hairline has to fold the dim into its alpha itself.
        byte dimmed = (byte)(SeamAlpha * ThemeTokens.DisabledOpacity);
        Assert.Equal(28, dimmed); // 64 x 0.45
        var expected = ThemeManager.Current.Primary.Foreground.WithAlpha(dimmed);

        var seams = Seams(group);
        Assert.Equal(2, seams.Count);
        Assert.All(seams, s => Assert.Equal(expected, s.Color));
    }

    [Fact]
    public void MixedSolidFillGroup_SeamTakesTheRightNeighboursOnColor()
    {
        // The seam column belongs to the RIGHT segment: layout parks segment n+1 at x-1 so the two
        // share a column, and n+1 paints second, so that column shows the RIGHT fill. A hairline
        // derived from the left neighbour's on-color would be painted onto a fill it was never
        // contrast-matched against — near-white over dark-theme Warning amber, which is the very
        // invisible-seam defect this feature exists to fix.
        // Light theme: with the 4.5:1 rule every dark-theme solid fill takes dark text, so only the
        // light theme gives the two variants different on-colors (Teal-600 dark, Warning white).
        ThemeManager.Initialize(AppTheme.Light);
        var tokens = ThemeManager.Current;
        Assert.NotEqual(tokens.Primary.Foreground, tokens.Warning.Foreground); // else this pins nothing

        var group = SizedGroup(Seg(ButtonVariant.Primary), Seg(ButtonVariant.Warning));

        var seam = Assert.Single(Seams(group));
        Assert.Equal(FirstSeamX, seam.X);
        Assert.Equal(tokens.Warning.Foreground.WithAlpha(SeamAlpha), seam.Color);
    }

    [Fact]
    public void CustomColorsSegment_GetsNoPaintedSeam_ItAlreadyCarriesABorder()
    {
        // GetColors hands any CustomColors segment Tokens.Border before it ever reaches the variant
        // switch, so the -1px overlap already collapses a hairline at that seam. Painting a second
        // one would stack two on the same column.
        var custom = Seg(ButtonVariant.Primary);
        custom.CustomColors = new ColorSet(
            ThemeManager.Current.Primary.Base,
            ThemeManager.Current.Primary.Hover,
            ThemeManager.Current.Primary.Pressed,
            ThemeManager.Current.Primary.Foreground
        );

        Assert.Equal(1f, SizedGroup(Seg(ButtonVariant.Primary), custom).Children[1].CurrentBoxStyle.BorderWidth);
        Assert.Empty(Seams(SizedGroup(Seg(ButtonVariant.Primary), custom)));
        Assert.Empty(Seams(SizedGroup(custom, Seg(ButtonVariant.Primary)))); // neither side, either way round
    }

    [Fact]
    public void FocusedSegment_KeepsItsRing_SeamCompositesOverItRatherThanClippingIt()
    {
        var b1 = Seg(ButtonVariant.Primary);
        var b2 = Seg(ButtonVariant.Primary);
        var b3 = Seg(ButtonVariant.Primary);
        var group = SizedGroup(b1, b2, b3);

        b2.IsFocusVisible = true;
        b2.OnGotFocus();

        var ctx = Render(group);

        // actions.md §States requires only that a neighbour not CLIP the halo. The seam runs in the
        // group's foreground pass, i.e. after the focused segment's whole box including its ring, so
        // a 25%-alpha hairline tints one column of that ring instead of removing it.
        var ring = FocusRing.Default(ThemeManager.Current);
        var ringOps = ctx.Rects.Where(r => r.Color == ring.Color).ToList();
        Assert.NotEmpty(ringOps);

        var seams = ctx.Rects.Where(r => r.Op == "DrawLine").ToList();
        Assert.Equal(2, seams.Count);
        Assert.All(seams, s => Assert.True(s.Sequence > ringOps.Max(r => r.Sequence)));
    }

    [Fact]
    public void PrimaryGroup_HoverFillStopsAtTheHairline()
    {
        var b1 = Seg(ButtonVariant.Primary);
        var b2 = Seg(ButtonVariant.Primary);
        var b3 = Seg(ButtonVariant.Primary);
        var group = SizedGroup(b1, b2, b3);

        b2.IsHovered = true;
        b2.OnMouseEnter();

        var ctx = Render(group);

        // The hovered middle segment spans [79, 159) — its fill covers column 158, which belongs to
        // its right-hand neighbour. The hairline painted on top at 158.5 is what makes the fill read
        // as stopping at the seam, so it must come after every segment op, hover bump included.
        var fill = ctx.Rects.First(r => r.Color == ThemeManager.Current.Primary.Hover);
        Assert.Equal(SegW - 1f, fill.X); // 79
        Assert.Equal(SegW, fill.W); // 80 — one column into the neighbour

        var seams = ctx.Rects.Where(r => r.Op == "DrawLine").ToList();
        Assert.Equal(2, seams.Count);
        int lastSegmentOp = ctx.Rects.Where(r => r.Op != "DrawLine").Max(r => r.Sequence);
        Assert.All(seams, s => Assert.True(s.Sequence > lastSegmentOp));
    }
}
