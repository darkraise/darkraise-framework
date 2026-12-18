namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

[Collection("ThemeManager")]
public class BadgeTests
{
    public BadgeTests() => ThemeManager.Initialize();

    // ── Inline mode unchanged ──

    [Fact]
    public void InlineMode_EmptyText_MeasuresPlaceholderPill()
    {
        var badge = new Badge();
        // Md: padX 10 → width 20; fontSize 12 + padY 2*2 → height 16 (no DWrite needed)
        Assert.Equal(new Size(20, 16), badge.MeasureOverride(new Size(500, 500)));
    }

    [Fact]
    public void InlineMode_KeepsPillBoxStyle()
    {
        var badge = new Badge { Text = "New" };
        var style = badge.CurrentBoxStyle;
        Assert.Equal(ThemeManager.Current.Primary.Base, style.Background);
        Assert.True(style.Radius.HasRounding);
        Assert.True(style.ClipChildren);
    }

    // ── Child bookkeeping ──

    [Fact]
    public void Child_SetReplaceClear_UpdatesChildren()
    {
        var badge = new Badge();
        var a = new Panel();
        var b = new Panel();

        badge.Child = a;
        Assert.Same(a, badge.Child);
        Assert.Single(badge.Children);

        badge.Child = b;
        Assert.Same(b, badge.Child);
        Assert.Single(badge.Children);

        badge.Child = null;
        Assert.Null(badge.Child);
        Assert.Empty(badge.Children);
    }

    // ── Box style: overlay mode + cache invalidation ──

    [Fact]
    public void OverlayMode_BoxStyle_IsPlainWithNoChildClip()
    {
        var badge = new Badge { Text = "5", Child = new Panel() };
        var style = badge.CurrentBoxStyle;
        Assert.False(style.ClipChildren);
        Assert.Null(style.Background);
        Assert.False(style.Radius.HasRounding);
        Assert.Equal(1f, style.Opacity);
    }

    [Fact]
    public void Child_Toggle_RecomputesCachedBoxStyle()
    {
        var badge = new Badge { Text = "5" };
        _ = badge.CurrentBoxStyle; // prime the lazy cache with the inline pill style

        badge.Child = new Panel();
        Assert.False(badge.CurrentBoxStyle.ClipChildren);
        Assert.Null(badge.CurrentBoxStyle.Background);

        badge.Child = null;
        Assert.Equal(ThemeManager.Current.Primary.Base, badge.CurrentBoxStyle.Background);
    }

    [Fact]
    public void Variant_Setter_RefreshesCachedBoxStyle()
    {
        var badge = new Badge { Text = "5" };
        _ = badge.CurrentBoxStyle; // prime — fails on a stale cache if the setter only repaints
        badge.Variant = Badge.BadgeVariant.Destructive;
        Assert.Equal(ThemeManager.Current.Destructive.Base, badge.CurrentBoxStyle.Background);
    }

    // ── Text setter: host relayout, guarded ──

    private sealed class CountingHost : Panel
    {
        public int Layouts;

        public override void PerformLayout()
        {
            Layouts++;
            base.PerformLayout();
        }
    }

    [Fact]
    public void Text_Change_RequestsHostLayout_SameValueDoesNot()
    {
        // Non-visual host without an HWND: PerformLayout body no-ops, but the
        // call itself is the observable RequestHostLayout contract.
        var host = new CountingHost();
        var badge = new Badge { Text = "1" };
        host.Add(badge);

        int baseline = host.Layouts;
        badge.Text = "1"; // same value — guarded setter must not relayout
        Assert.Equal(baseline, host.Layouts);

        badge.Text = "22"; // changed value re-measures via the host
        Assert.Equal(baseline + 1, host.Layouts);
    }

    // ── Overlay measure & layout ──

    [Fact]
    public void OverlayMeasure_TracksChildDesiredSize()
    {
        var badge = new Badge
        {
            Child = new Panel { Width = 40, Height = 30 },
        };
        Assert.Equal(new Size(40, 30), badge.MeasureOverride(new Size(500, 500)));
    }

    [Fact]
    public void OverlayMeasure_ExplicitSizeWinsPerAxis()
    {
        var wide = new Badge
        {
            Child = new Panel { Width = 40, Height = 30 },
            Width = 100,
        };
        Assert.Equal(new Size(100, 30), wide.MeasureOverride(new Size(500, 500)));

        var tall = new Badge
        {
            Child = new Panel { Width = 40, Height = 30 },
            Height = 50,
        };
        Assert.Equal(new Size(40, 50), tall.MeasureOverride(new Size(500, 500)));
    }

    [Fact]
    public void StretchingParent_CannotInflateBadge_ChildArrangedAtOriginAtDesiredSize()
    {
        var child = new Panel { Width = 40, Height = 30 };
        var badge = new Badge { Child = child };
        var host = new Panel();
        host.Add(badge);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 150)); // default fill layout offers the full slot

        Assert.Equal(40, badge.Width); // ArrangeOverride caps to measured size
        Assert.Equal(30, badge.Height);
        Assert.Equal(0, child.X); // PerformLayout pins the child at the origin
        Assert.Equal(0, child.Y);
        Assert.Equal(40, child.Width);
        Assert.Equal(30, child.Height);
    }

    // ── Overlay space reservation (opt-in, off by default) ──

    [Fact]
    public void ReserveOverlaySpace_Off_LeavesFootprintUnchanged()
    {
        // Off is the default — must match the plain OverlayMeasure_TracksChildDesiredSize pin exactly.
        var badge = new Badge
        {
            Child = new Panel { Width = 40, Height = 30 },
            Dot = true,
            Position = Badge.BadgePosition.TopRight,
        };
        Assert.Equal(new Size(40, 30), badge.MeasureOverride(new Size(500, 500)));
    }

    [Theory]
    [InlineData(Badge.BadgePosition.TopRight, 0, 7, 7, 0)]
    [InlineData(Badge.BadgePosition.BottomLeft, 7, 0, 0, 7)]
    [InlineData(Badge.BadgePosition.Top, 0, 7, 0, 0)]
    public void ReserveOverlaySpace_GrowsMeasureAndShiftsChild(
        Badge.BadgePosition position,
        int expectedLeft,
        int expectedTop,
        int expectedRight,
        int expectedBottom
    )
    {
        // Md dot (10) + 2px ring, no offset → 7px overhang on each touched side.
        var child = new Panel { Width = 40, Height = 30 };
        var badge = new Badge
        {
            Child = child,
            Dot = true,
            Position = position,
            ReserveOverlaySpace = true,
        };

        var measured = badge.MeasureOverride(new Size(500, 500));
        Assert.Equal(new Size(40 + expectedLeft + expectedRight, 30 + expectedTop + expectedBottom), measured);

        var host = new Panel();
        host.Add(badge);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 150)); // default fill layout offers the full slot

        Assert.Equal(expectedLeft, child.X); // PerformLayout shifts the child by the reserved left/top overhang
        Assert.Equal(expectedTop, child.Y);
    }

    [Fact]
    public void ReserveOverlaySpace_ReservedOverhang_MatchesPaintedOverlayExtent()
    {
        // Reservation and paint both derive from the same OverlaySize/ring/offset formula — if they
        // ever diverged, the dot's outer ring would either overshoot the reserved bounds (clobbering
        // a sibling) or fall short of them (wasted, unreserved space).
        var child = new Panel { Width = 40, Height = 40 };
        var badge = new Badge
        {
            Child = child,
            Dot = true,
            Position = Badge.BadgePosition.TopRight,
            ReserveOverlaySpace = true,
        };

        var size = badge.MeasureOverride(new Size(500, 500));
        badge.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(badge);
        badge.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(badge, ctx, size.Width, size.Height);

        var dot = OverlayShape(ctx, "FillEllipse");
        const float ring = 2f;
        Assert.Equal(0f, dot.Y - ring); // top ring edge flush with the reserved top
        Assert.Equal((float)size.Width, dot.X + dot.W + ring); // right ring edge flush with the reserved right
    }

    [Fact]
    public void Constructor_SetsPaintOnTop()
    {
        // An unreserved overlay still bleeds outside the wrapper's own bounds, so it must win
        // z-order against later siblings painted after it in the same parent.
        Assert.True(new Badge().PaintOnTop);
    }

    // ── Overlay painting ──

    private static RecordingDrawingContext RenderOverlay(Action<Badge> configure)
    {
        var badge = new Badge
        {
            Child = new Panel { Width = 40, Height = 40 },
        };
        configure(badge);
        badge.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(badge);
        badge.ArrangeOverride(new Rectangle(0, 0, 40, 40));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(badge, ctx, 40, 40);
        return ctx;
    }

    // Overlay shapes paint as a pair: the separating ring (inherited background) first,
    // then the badge shape on top of it.
    private static RecordingDrawingContext.RecordedRect OverlayShape(RecordingDrawingContext ctx, string op)
    {
        var shapes = ctx.Rects.Where(r => r.Op == op).ToList();
        Assert.Equal(2, shapes.Count);
        return shapes[1];
    }

    [Fact]
    public void OverlayShapes_PaintSeparatingRing_UnderTheBadge()
    {
        var ctx = RenderOverlay(b => b.Dot = true);
        var shapes = ctx.Rects.Where(r => r.Op == "FillEllipse").ToList();
        Assert.Equal(2, shapes.Count);
        var (ring, dot) = (shapes[0], shapes[1]);
        Assert.Equal(ThemeManager.Current.Background, ring.Color);
        Assert.Equal(dot.W + 4, ring.W); // 2px ring on every side
        Assert.Equal(dot.X - 2, ring.X);
        Assert.Equal(dot.Y - 2, ring.Y);
    }

    [Theory]
    [InlineData(Badge.BadgePosition.TopLeft, 0, 0)]
    [InlineData(Badge.BadgePosition.Top, 20, 0)]
    [InlineData(Badge.BadgePosition.TopRight, 40, 0)]
    [InlineData(Badge.BadgePosition.Right, 40, 20)]
    [InlineData(Badge.BadgePosition.BottomRight, 40, 40)]
    [InlineData(Badge.BadgePosition.Bottom, 20, 40)]
    [InlineData(Badge.BadgePosition.BottomLeft, 0, 40)]
    [InlineData(Badge.BadgePosition.Left, 0, 20)]
    public void DotOverlay_CentersOnAnchor(Badge.BadgePosition position, float anchorX, float anchorY)
    {
        var ctx = RenderOverlay(b =>
        {
            b.Dot = true;
            b.Position = position;
        });

        var dot = OverlayShape(ctx, "FillEllipse");
        Assert.Equal(10, dot.W); // Md dot diameter
        Assert.Equal(anchorX, dot.X + dot.W / 2);
        Assert.Equal(anchorY, dot.Y + dot.H / 2);
    }

    [Theory]
    [InlineData(Badge.BadgeSize.Sm, 8)]
    [InlineData(Badge.BadgeSize.Md, 10)]
    [InlineData(Badge.BadgeSize.Lg, 12)]
    public void DotDiameter_ScalesWithSize(Badge.BadgeSize size, float diameter)
    {
        var ctx = RenderOverlay(b =>
        {
            b.Dot = true;
            b.Size = size;
        });
        var dot = OverlayShape(ctx, "FillEllipse");
        Assert.Equal(diameter, dot.W);
        Assert.Equal(diameter, dot.H);
    }

    [Fact]
    public void Dot_UsesVariantColor()
    {
        var ctx = RenderOverlay(b =>
        {
            b.Dot = true;
            b.Variant = Badge.BadgeVariant.Green;
        });
        var dot = OverlayShape(ctx, "FillEllipse");
        Assert.Equal(AccentPalette.Shade(AccentPreset.Green, 500), dot.Color);
    }

    [Fact]
    public void Offsets_ShiftTheOverlay()
    {
        var ctx = RenderOverlay(b =>
        {
            b.Dot = true; // default Position = TopRight → anchor (40, 0)
            b.OffsetX = -4;
            b.OffsetY = 3;
        });
        var dot = OverlayShape(ctx, "FillEllipse");
        Assert.Equal(36, dot.X + dot.W / 2);
        Assert.Equal(3, dot.Y + dot.H / 2);
    }

    [Fact]
    public void CountPill_PaintsCapsule_CenteredOnAnchor()
    {
        var ctx = RenderOverlay(b => b.Text = "5"); // default TopRight → anchor (40, 0)
        var pill = OverlayShape(ctx, "FillRoundedRect");
        Assert.Equal(ThemeManager.Current.Primary.Base, pill.Color);
        Assert.Equal(40, pill.X + pill.W / 2);
        Assert.Equal(0, pill.Y + pill.H / 2);
    }

    [Fact]
    public void SingleCharLgPill_IsCircular_MultiCharGrowsWider()
    {
        // Real DWrite measures the text (paint reads the ctx-less OverlaySize), so this pins the
        // shape invariant, not exact pixels: a single glyph clamps to min-width == height (a circle).
        var ctx = RenderOverlay(b =>
        {
            b.Text = "5";
            b.Size = Badge.BadgeSize.Lg;
        });
        var pill = OverlayShape(ctx, "FillRoundedRect");
        Assert.Equal(pill.H, pill.W);

        // Two glyphs exceed the min-width clamp, so the pill grows wider than tall.
        var ctx2 = RenderOverlay(b => b.Text = "42");
        var pill2 = OverlayShape(ctx2, "FillRoundedRect");
        Assert.True(pill2.W > pill2.H);
    }

    [Fact]
    public void EmptyTextWithoutDot_PaintsNoOverlay()
    {
        var ctx = RenderOverlay(b => b.Text = "");
        Assert.DoesNotContain(ctx.Rects, r => r.Op is "FillRoundedRect" or "FillEllipse");
    }

    [Fact]
    public void BadgeVisible_False_PaintsNoOverlay()
    {
        var ctx = RenderOverlay(b =>
        {
            b.Text = "5";
            b.Dot = true;
            b.BadgeVisible = false;
        });
        Assert.DoesNotContain(ctx.Rects, r => r.Op is "FillRoundedRect" or "FillEllipse");
    }

    [Fact]
    public void AnchorTracksChildRect_WhenBadgeIsArrangedLargerThanChild()
    {
        // Explicit Badge size 100x40 over a 40x40 child: TopRight must anchor at
        // the child's corner (40, 0), not the Badge's own corner (100, 0).
        var badge = new Badge
        {
            Child = new Panel { Width = 40, Height = 40 },
            Dot = true,
            Width = 100,
            Height = 40,
        };
        badge.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(badge);
        badge.ArrangeOverride(new Rectangle(0, 0, 100, 40));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(badge, ctx, 100, 40);

        var dot = OverlayShape(ctx, "FillEllipse");
        Assert.Equal(40, dot.X + dot.W / 2);
        Assert.Equal(0, dot.Y + dot.H / 2);
    }

    [Fact]
    public void OutlineDot_PaintsBorderRingOnly()
    {
        var ctx = RenderOverlay(b =>
        {
            b.Dot = true;
            b.Variant = Badge.BadgeVariant.Outline;
        });

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillEllipse");
        var ring = Assert.Single(ctx.Rects, r => r.Op == "DrawEllipse");
        Assert.Equal(10, ring.W); // Md dot diameter
        Assert.Equal(ThemeManager.Current.Border, ring.Color);
    }

    // ── Sm size: font token (§M L14) ──

    [Fact]
    public void SmSize_FontSize_UsesCaptionToken()
    {
        var ctx = RenderInline(b =>
        {
            b.Text = "5";
            b.Size = Badge.BadgeSize.Sm;
        });
        var text = Assert.Single(ctx.Texts);
        Assert.Equal(ThemeManager.Current.FontSizeCaption, text.FontSize);
    }

    // ── Hit-testing ──

    [Fact]
    public void HitTest_InsideBadge_ReturnsWrappedChild()
    {
        var child = new Panel { Width = 40, Height = 40 };
        var badge = new Badge { Child = child, Text = "5" };
        var host = new Panel();
        host.Add(badge);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 150));

        // Under the in-bounds half of the TopRight pill, and in the child body.
        Assert.Same(child, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 38, 2));
        Assert.Same(child, Darkraise.Win32UI.Core.HitTestEngine.HitTest(host, 20, 20));
    }

    // ── Leading icon: measurement ──

    [Fact]
    public void IconOnly_Md_MeasuresSquarePillFittingGlyph()
    {
        // Md default icon 14, padX 10 → w = 14 + 20 = 34; padY 2 → h = 14 + 4 = 18.
        var badge = new Badge { Icon = IconKind.Check };
        Assert.Equal(new Size(34, 18), badge.MeasureOverride(new Size(500, 500)));
    }

    [Fact]
    public void IconOnly_Sm_GrowsHeightSoGlyphDoesNotClip()
    {
        // Sm padY is 0: an empty text pill is only 11px tall (font Tokens.FontSizeCaption), but a 12px
        // Sm icon must not clip — height tracks the glyph (12), width 12 + 16 = 28.
        var badge = new Badge { Icon = IconKind.Check, Size = Badge.BadgeSize.Sm };
        Assert.Equal(new Size(28, 12), badge.MeasureOverride(new Size(500, 500)));
    }

    [Fact]
    public void IconPlusText_WidensByIconAndGap_HeightUnchangedWhenTextTaller()
    {
        // Real DWrite measures the text (no ctx-fake here), so assert font-independent
        // invariants rather than pinning absolute pixels (brittle on rolling CI images).
        var textOnly = new Badge { Text = "New" }.MeasureOverride(new Size(500, 500));
        var withIcon = new Badge { Text = "New", Icon = IconKind.Check }.MeasureOverride(new Size(500, 500));

        // Md icon 14 + gap 6 add exactly to the width, regardless of the measured text width.
        Assert.Equal(textOnly.Width + 14 + 6, withIcon.Width);
        // The Md icon (14) is shorter than the real text height, so the pill height is unchanged.
        Assert.Equal(textOnly.Height, withIcon.Height);
    }

    [Fact]
    public void IconTallerThanText_WithText_PillHeightTracksTheIcon()
    {
        // Both text and icon present, icon taller: proves MeasureOverride uses
        // max(textHeight, iconHeight). 40px icon dominates any real text height,
        // so height = 40 + padY(2)*2 = 44 — independent of the measured font.
        var badge = new Badge
        {
            Text = "New",
            Icon = IconKind.Check,
            IconSize = 40f,
        };
        Assert.Equal(44, badge.MeasureOverride(new Size(500, 500)).Height);
    }

    [Fact]
    public void CustomIconSize_OverridesPerSizeDefault()
    {
        // Icon 20 only: w = 20 + 20 = 40; h = 20 + 4 = 24.
        var badge = new Badge { Icon = IconKind.Check, IconSize = 20f };
        Assert.Equal(new Size(40, 24), badge.MeasureOverride(new Size(500, 500)));
    }

    // ── Builder ──

    [Fact]
    public void ViewBadge_ChildOverload_ConfiguresOverlay()
    {
        var child = new Panel { Width = 20, Height = 20 };
        var badge = View.Badge(child, "3", Badge.BadgePosition.BottomLeft, Badge.BadgeVariant.Destructive, dot: false);
        Assert.Same(child, badge.Child);
        Assert.Equal("3", badge.Text);
        Assert.Equal(Badge.BadgePosition.BottomLeft, badge.Position);
        Assert.Equal(Badge.BadgeVariant.Destructive, badge.Variant);
        Assert.False(badge.Dot);
    }

    // ── Leading icon: painting ──

    private static RecordingDrawingContext RenderInline(Action<Badge> configure)
    {
        var badge = new Badge();
        configure(badge);
        var size = badge.MeasureOverride(new Size(500, 500));
        badge.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(badge);
        badge.ArrangeOverride(new Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(badge, ctx, size.Width, size.Height);
        return ctx;
    }

    [Fact]
    public void LeadingIcon_PaintsGlyphToTheLeftOfText()
    {
        var ctx = RenderInline(b =>
        {
            b.Text = "AB";
            b.Icon = IconKind.Check;
        });

        var text = Assert.Single(ctx.Texts);
        Assert.Equal("AB", text.Text);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
        var icon = ctx.Rects.First(r => r.Op == "StrokePath");
        Assert.True(icon.X < text.X, "leading icon must be left of the text");
    }

    [Fact]
    public void TrailingIcon_PaintsGlyphToTheRightOfText()
    {
        var ctx = RenderInline(b =>
        {
            b.Text = "AB";
            b.Icon = IconKind.Check;
            b.IconPosition = Button.IconPlacement.Trailing;
        });

        var text = Assert.Single(ctx.Texts);
        Assert.Contains(ctx.Rects, r => r.Op == "StrokePath");
        var icon = ctx.Rects.First(r => r.Op == "StrokePath");
        Assert.True(icon.X > text.X, "trailing icon must be right of the text");
    }

    [Fact]
    public void A_pill_narrower_than_its_content_trims_the_text_inside_itself()
    {
        var badge = new Badge { Text = "feature/a-long-branch-name", Icon = IconKind.GitBranch };
        var natural = badge.MeasureOverride(new Size(500, 500));
        badge.IsVisualNode = true;
        RecordingDrawingContext.RecordedText Painted(int width)
        {
            badge.ArrangeOverride(new Rectangle(0, 0, width, natural.Height));
            var ctx = new RecordingDrawingContext();
            VisualTreeRenderer.Render(badge, ctx, width, natural.Height);
            return Assert.Single(ctx.Texts);
        }

        Assert.False(Painted(400).Trim);
        var text = Painted(100);

        Assert.True(text.Trim);
        Assert.InRange(text.X, 0, 100);
        Assert.InRange(text.X + text.W, 0, 100);
    }

    [Fact]
    public void ViewBadge_StandaloneOverload_SetsIcon()
    {
        var badge = View.Badge("Online", Badge.BadgeVariant.Green, Badge.BadgeSize.Md, IconKind.Check);
        Assert.Equal(IconKind.Check, badge.Icon);
        Assert.Equal("Online", badge.Text);
    }

    // ── Overlay z-order: the decoration composites above sibling BODIES ──
    //
    // PaintOnTop raises a Badge's whole subtree — the wrapped child's opaque body included — so two
    // adjacent overlay badges land in the SAME layer and the later one's body covers the earlier one's
    // pill. The renderer therefore hoists the overlay decoration out of the badge's own paint bracket
    // into a layer that runs after every body in the nearest clip/effect scope. Every sequence pinned
    // below is an absolute index into the recorded op stream, listed op-by-op above each assertion
    // block so it is re-derivable without running the code.

    /// <summary>Manual-layout host that does NOT clip its children, so it stays transparent to the
    /// overlay layer (an enclosing scope hosts the layer and reaches through this host).</summary>
    private sealed class NoClipHost : ContainerControl
    {
        public NoClipHost() => UsesBoxModel = true;

        public override void PerformLayout() { }

        protected override BoxStyle ComputeBoxStyle() => new() { ClipChildren = false };
    }

    /// <summary>Manual-layout host at the struct-default <c>ClipChildren = true</c> — a real clip
    /// boundary, and therefore the scope that hosts the overlay layer for everything below it.</summary>
    private sealed class ClippingHost : ContainerControl
    {
        public override void PerformLayout() { }
    }

    // Geometry shared by the z-order pins. Md status dot = 10px (Badge.DotDiameterFor), separating
    // ring = 2px per side (Badge.OnPaintForeground). Position.Right anchors the dot's centre on the
    // wrapped child's right edge at half its height, so the dot spans x 15..25 over a 20px child and
    // a neighbour starting at x = 16 genuinely overlaps it.
    private const int ZChildSize = 20;
    private const int ZNeighbourX = 16;
    private const float ZDot = 10f;
    private const float ZRing = 2f;

    private static readonly Color BodyAFill = new(11, 0, 0, 255);
    private static readonly Color BodyBFill = new(22, 0, 0, 255);

    private static Badge DotBadge(Color bodyFill) =>
        new()
        {
            Child = new Marker { Fill = bodyFill, FixedMeasure = new Size(ZChildSize, ZChildSize) },
            Dot = true,
            Position = Badge.BadgePosition.Right,
        };

    private static RecordingDrawingContext.RecordedRect Fill(RecordingDrawingContext ctx, Color fill) =>
        ctx.Rects.Single(r => r.Op == "FillRectangle" && r.Color == fill);

    private static RecordingDrawingContext.RecordedRect Ellipse(RecordingDrawingContext ctx, Color fill) =>
        ctx.Rects.Single(r => r.Op == "FillEllipse" && r.Color == fill);

    [Fact]
    public void OverlayDecoration_CompositesAboveALaterSiblingBadgesBody()
    {
        // The shipped repro (Win32UIDemo → Status → Badge → "Counts over a control"): two overlay
        // badges in one row, the first badge's pill straddling into the second badge's button.
        var badgeA = DotBadge(BodyAFill);
        var badgeB = new Badge
        {
            Child = new Marker { Fill = BodyBFill, FixedMeasure = new Size(ZChildSize, ZChildSize) },
        };

        var host = new NoClipHost { Visible = true };
        host.IsVisualNode = true;
        host.Add(badgeA);
        host.Add(badgeB);
        ContainerControl.PropagateVisualMode(host);
        badgeA.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        badgeB.ArrangeOverride(new Rectangle(ZNeighbourX, 0, ZChildSize, ZChildSize));
        host.ArrangeOverride(new Rectangle(0, 0, ZNeighbourX + ZChildSize, ZChildSize));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, ZNeighbourX + ZChildSize, ZChildSize);

        // Recorded ops, in order (the host paints no chrome and sets no clip):
        //   0  FillRectangle  badge A's wrapped body
        //   1  FillRectangle  badge B's wrapped body   <- the neighbour that used to win
        //   2  FillEllipse    badge A's separating ring  \_ the hoisted overlay layer
        //   3  FillEllipse    badge A's status dot       /
        var bodyA = Fill(ctx, BodyAFill);
        var bodyB = Fill(ctx, BodyBFill);
        var ring = Ellipse(ctx, ThemeManager.Current.Background);
        var dot = Ellipse(ctx, ThemeManager.Current.Primary.Base);

        Assert.Equal((0f, 0f, (float)ZChildSize, (float)ZChildSize), (bodyA.X, bodyA.Y, bodyA.W, bodyA.H));
        Assert.Equal(((float)ZNeighbourX, 0f, (float)ZChildSize, (float)ZChildSize), (bodyB.X, bodyB.Y, bodyB.W, bodyB.H));
        Assert.Equal((ZChildSize - ZDot / 2f, ZChildSize / 2f - ZDot / 2f, ZDot, ZDot), (dot.X, dot.Y, dot.W, dot.H));
        Assert.Equal(
            (ZChildSize - ZDot / 2f - ZRing, ZChildSize / 2f - ZDot / 2f - ZRing, ZDot + ZRing * 2f, ZDot + ZRing * 2f),
            (ring.X, ring.Y, ring.W, ring.H)
        );

        Assert.Equal(0, bodyA.Sequence);
        Assert.Equal(1, bodyB.Sequence);
        Assert.Equal(2, ring.Sequence);
        Assert.Equal(3, dot.Sequence);
    }

    [Fact]
    public void OverlayDecoration_StaysInsideAClippingAncestorsClipBracket()
    {
        // Elevating the decoration must not turn it into an unclipped global layer: a clipping
        // ancestor still trims the straddling half exactly as Badge's own XML docs promise.
        var badge = DotBadge(BodyAFill);
        var neighbour = new Marker
        {
            Fill = BodyBFill,
            FixedMeasure = new Size(ZChildSize, ZChildSize),
            PaintOnTop = true, // same layer as the badge, added later → used to paint over the dot
        };

        var host = new ClippingHost { Visible = true };
        host.IsVisualNode = true;
        host.Add(badge);
        host.Add(neighbour);
        ContainerControl.PropagateVisualMode(host);
        badge.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        neighbour.ArrangeOverride(new Rectangle(ZNeighbourX, 0, ZChildSize, ZChildSize));
        host.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize)); // host box == badge box exactly

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, ZChildSize, ZChildSize);

        // Recorded ops, in order:
        //   0  SetClip        the host's child clip
        //   1  FillRectangle  badge's wrapped body
        //   2  FillRectangle  the later PaintOnTop neighbour
        //   3  FillEllipse    separating ring  \_ the hoisted overlay layer, still INSIDE the clip
        //   4  FillEllipse    status dot       /
        //   5  ResetClip
        var clip = Assert.Single(ctx.Clips);
        var neighbourBody = Fill(ctx, BodyBFill);
        var dot = Ellipse(ctx, ThemeManager.Current.Primary.Base);
        int resetClip = Assert.Single(ctx.ResetClipSequences);

        Assert.Equal((0f, 0f, (float)ZChildSize, (float)ZChildSize), (clip.X, clip.Y, clip.W, clip.H));
        Assert.Equal(0, clip.Sequence);
        Assert.Equal(2, neighbourBody.Sequence);
        Assert.Equal(3, Ellipse(ctx, ThemeManager.Current.Background).Sequence);
        Assert.Equal(4, dot.Sequence);
        Assert.Equal(5, resetClip); // the decoration is emitted BEFORE the clip is released
        Assert.Equal(0, ctx.ClipDepth);

        // Unchanged, documented behaviour: the dot still straddles the clip edge, so the real
        // backend trims the overhanging half. Elevation changes z-order, never the clip.
        Assert.Equal(ZChildSize + ZDot / 2f, dot.X + dot.W); // 25 > the clip's right edge, 20
    }

    [Fact]
    public void OverlayDecoration_CompositesAboveASiblingContainersBody()
    {
        // The neighbour is a sibling of the badge's PARENT, not of the badge — a plain two-column
        // row. Layout primitives do not clip, so the clip scope above them hosts one layer for both.
        var badge = DotBadge(BodyAFill);
        var column = new NoClipHost();
        column.Add(badge);
        var neighbour = new Marker { Fill = BodyBFill, FixedMeasure = new Size(ZChildSize, ZChildSize) };

        var root = new ClippingHost { Visible = true };
        root.IsVisualNode = true;
        root.Add(column);
        root.Add(neighbour);
        ContainerControl.PropagateVisualMode(root);
        badge.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        column.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        neighbour.ArrangeOverride(new Rectangle(ZNeighbourX, 0, ZChildSize, ZChildSize));
        root.ArrangeOverride(new Rectangle(0, 0, ZNeighbourX + ZChildSize, ZChildSize));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, ctx, ZNeighbourX + ZChildSize, ZChildSize);

        // Recorded ops, in order:
        //   0  SetClip        the root's child clip
        //   1  FillRectangle  badge's wrapped body (inside the column)
        //   2  FillRectangle  the neighbour column's body
        //   3  FillEllipse    separating ring  \_ the hoisted overlay layer
        //   4  FillEllipse    status dot       /
        //   5  ResetClip
        Assert.Equal(1, Fill(ctx, BodyAFill).Sequence);
        Assert.Equal(2, Fill(ctx, BodyBFill).Sequence);
        Assert.Equal(3, Ellipse(ctx, ThemeManager.Current.Background).Sequence);
        Assert.Equal(4, Ellipse(ctx, ThemeManager.Current.Primary.Base).Sequence);
        Assert.Equal(5, Assert.Single(ctx.ResetClipSequences));
    }

    [Fact]
    public void TwoOverlayDecorations_ResolveInChildListOrder()
    {
        // Decoration-vs-decoration is a genuine tie: both sit in the same layer, so the later child
        // wins — the CSS document-order rule, now deterministic instead of accidental.
        var first = DotBadge(BodyAFill);
        var second = DotBadge(BodyBFill);
        second.Variant = Badge.BadgeVariant.Green;
        second.Position = Badge.BadgePosition.Left;

        var host = new NoClipHost { Visible = true };
        host.IsVisualNode = true;
        host.Add(first);
        host.Add(second);
        ContainerControl.PropagateVisualMode(host);
        first.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        second.ArrangeOverride(new Rectangle(18, 0, ZChildSize, ZChildSize));
        host.ArrangeOverride(new Rectangle(0, 0, 38, ZChildSize));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 38, ZChildSize);

        // Recorded ops, in order:
        //   0  FillRectangle  first badge's body     2  FillEllipse  first ring
        //   1  FillRectangle  second badge's body    3  FillEllipse  first dot
        //                                            4  FillEllipse  second ring
        //                                            5  FillEllipse  second dot
        var firstDot = Ellipse(ctx, ThemeManager.Current.Primary.Base);
        var secondDot = Ellipse(ctx, AccentPalette.Shade(AccentPreset.Green, 500));

        Assert.Equal((ZChildSize - ZDot / 2f, ZChildSize / 2f - ZDot / 2f), (firstDot.X, firstDot.Y));
        Assert.Equal((18f - ZDot / 2f, ZChildSize / 2f - ZDot / 2f), (secondDot.X, secondDot.Y));
        Assert.True(secondDot.X < firstDot.X + firstDot.W, "the two dots must actually overlap");

        Assert.Equal(3, firstDot.Sequence);
        Assert.Equal(5, secondDot.Sequence);
    }

    [Fact]
    public void OverlayDecoration_DoesNotEscapeAboveAWindowLevelOverlay()
    {
        // A window-level overlay (Dialog/Drawer/Sheet/Toast) is contractually the topmost child of its
        // parent. Layout primitives do not clip, so without an explicit barrier the overlay layer would
        // run at the render root — after the dialog — and float the pill over the scrim and the card.
        // Real ModalDialog and real layout primitives: a synthetic clipping host hides this entirely.
        var badge = DotBadge(BodyAFill);
        var inline = new LPC.Inline();
        inline.Add(badge);
        var content = new LPC.StackPanel();
        content.Add(inline);

        var dialog = new ModalDialog { Title = "Confirm" };

        // Surface on the root breaks the parentless-Panel GetInheritedBackground recursion. A Panel
        // root fills each child to its own bounds, matching how a Window hosts a modal overlay.
        var root = new Panel { Surface = SurfaceLevel.Background };
        root.Add(content);
        root.Add(dialog);
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        dialog.IsOpen = true; // no FrameScheduler → snaps to shown; open BEFORE layout so it gets bounds
        root.ArrangeOverride(new Rectangle(0, 0, RootW, RootH));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, ctx, RootW, RootH);

        // Recorded ops, in order — everything up to the dialog is derivable: the root's own surface
        // fill, then the badge's wrapped body (Stack and Inline paint no chrome of their own), then the
        // overlay layer, hosted by `content` because `root` holds a topmost overlay and refuses to
        // hoist, and only then the dialog:
        //   0  FillRectangle             root surface
        //   1  FillRectangle             badge's wrapped body
        //   2  FillEllipse               separating ring
        //   3  FillEllipse               status dot
        //   4  FillRoundedRect           the dialog's scrim, covering the whole root
        //   5  FillRoundedRectWithBorder the dialog's card
        //   6+ the card's divider and close button
        var dot = Ellipse(ctx, ThemeManager.Current.Primary.Base);
        Assert.Equal(1, Fill(ctx, BodyAFill).Sequence);
        Assert.Equal(2, Ellipse(ctx, ThemeManager.Current.Background).Sequence);
        Assert.Equal(3, dot.Sequence);

        var scrim = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.W == RootW && r.H == RootH);
        Assert.Equal((0f, 0f, (float)RootW, (float)RootH), (scrim.X, scrim.Y, scrim.W, scrim.H));
        Assert.Equal(4, scrim.Sequence);
        Assert.Equal(5, ctx.Rects.Single(r => r.Op == "FillRoundedRectWithBorder").Sequence); // the card
    }

    [Fact]
    public void OverlayDecoration_DoesNotEscapeAboveANestedWindowLevelOverlay()
    {
        // Same guarantee, with the overlay wrapped in one plain Panel. A barrier that only inspects a
        // container's direct children misses this entirely and the ancestor hoists past the dialog again.
        var badge = DotBadge(BodyAFill);
        var inline = new LPC.Inline();
        inline.Add(badge);
        var content = new LPC.StackPanel();
        content.Add(inline);

        var dialog = new ModalDialog { Title = "Confirm" };
        var dialogHost = new Panel(); // the extra level a depth-1 scan cannot see through
        dialogHost.Add(dialog);

        var root = new Panel { Surface = SurfaceLevel.Background };
        root.Add(content);
        root.Add(dialogHost);
        root.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(root);
        dialog.IsOpen = true;
        root.ArrangeOverride(new Rectangle(0, 0, RootW, RootH));

        // Same op list as the direct-child case — the wrapper Panel paints no chrome of its own:
        //   0 root surface, 1 badge body, 2 ring, 3 dot, 4 scrim, 5 card
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, ctx, RootW, RootH);

        Assert.Equal(1, Fill(ctx, BodyAFill).Sequence);
        Assert.Equal(3, Ellipse(ctx, ThemeManager.Current.Primary.Base).Sequence);
        var scrim = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.W == RootW && r.H == RootH);
        Assert.Equal(4, scrim.Sequence);
        Assert.Equal(5, ctx.Rects.Single(r => r.Op == "FillRoundedRectWithBorder").Sequence); // the card
    }

    [Fact]
    public void AClosedOverlay_DoesNotDisableTheOverlayLayer()
    {
        // Parking a dialog in the tree and toggling IsOpen is the idiomatic pattern (it is what
        // ModalDialog's own XML example and the Badge demo do). An ungated barrier would treat the
        // parked, invisible dialog as a live one, stop hoisting, and hand the user's original bug back.
        var badge = DotBadge(BodyAFill);
        var column = new NoClipHost();
        column.Add(badge);
        var neighbour = new Marker { Fill = BodyBFill, FixedMeasure = new Size(ZChildSize, ZChildSize) };
        var parked = new ModalDialog { Title = "Parked" };

        var root = new ClippingHost { Visible = true };
        root.IsVisualNode = true;
        root.Add(column);
        root.Add(neighbour);
        root.Add(parked);
        ContainerControl.PropagateVisualMode(root);
        badge.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        column.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        neighbour.ArrangeOverride(new Rectangle(ZNeighbourX, 0, ZChildSize, ZChildSize));
        // Real bounds, so only IsOpen=false keeps it out — the pin is about visibility, not zero size.
        parked.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));
        root.ArrangeOverride(new Rectangle(0, 0, ZNeighbourX + ZChildSize, ZChildSize));

        Assert.False(parked.Visible); // premise: a closed ModalDialog is invisible and paints nothing
        Assert.False(parked.IsOpen);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(root, ctx, ZNeighbourX + ZChildSize, ZChildSize);

        // Identical to OverlayDecoration_CompositesAboveASiblingContainersBody — the parked dialog is
        // inert, so the layer still runs and the decoration still outranks the neighbour's body:
        //   0 SetClip, 1 badge body, 2 neighbour body, 3 ring, 4 dot, 5 ResetClip
        Assert.Equal(1, Fill(ctx, BodyAFill).Sequence);
        Assert.Equal(2, Fill(ctx, BodyBFill).Sequence);
        Assert.Equal(3, Ellipse(ctx, ThemeManager.Current.Background).Sequence);
        Assert.Equal(4, Ellipse(ctx, ThemeManager.Current.Primary.Base).Sequence);
        Assert.Equal(5, Assert.Single(ctx.ResetClipSequences));
    }

    private const int RootW = 200;
    private const int RootH = 120;

    [Fact]
    public void PingDualRender_KeepsTheRestingDecoration_AndGhostsTheCopy()
    {
        // Animate's Ping renders its children twice: the persistent base element at identity, then an
        // expanding, fading ghost. Both copies carry the decoration — hoisting must not swallow the
        // resting one, or the badge disappears from the element the user is actually looking at.
        using var motion = new MotionSettingsScope(true);
        var animate = new Animate { Type = AnimationType.Ping, IsVisualNode = true };
        animate.SetProgressForTest(0.5f); // ping scale 1.5, effect opacity 0.75 * (1 - 0.5) = 0.375
        animate.Child = DotBadge(BodyAFill);

        ContainerControl.PropagateVisualMode(animate);
        animate.ArrangeOverride(new Rectangle(0, 0, ZChildSize, ZChildSize));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(animate, ctx, ZChildSize, ZChildSize);

        var dots = ctx
            .Rects.Where(r => r.Op == "FillEllipse" && r.Color == ThemeManager.Current.Primary.Base)
            .OrderBy(r => r.Sequence)
            .ToList();
        Assert.Equal(2, dots.Count);

        // Resting copy: identity transform, full size, at the anchor.
        Assert.Equal(
            (ZChildSize - ZDot / 2f, ZChildSize / 2f - ZDot / 2f, ZDot, ZDot),
            (dots[0].X, dots[0].Y, dots[0].W, dots[0].H)
        );
        // Ghost copy: the same dot scaled 1.5 about the 20x20 box's centre (10, 10).
        const float PingScale = 1.5f;
        float restX = ZChildSize - ZDot / 2f;
        float restY = ZChildSize / 2f - ZDot / 2f;
        Assert.Equal(
            (
                ZChildSize / 2f + (restX - ZChildSize / 2f) * PingScale,
                ZChildSize / 2f + (restY - ZChildSize / 2f) * PingScale,
                ZDot * PingScale,
                ZDot * PingScale
            ),
            (dots[1].X, dots[1].Y, dots[1].W, dots[1].H)
        );

        // Exactly one 0.375 fade, and it is pushed for the ghost pass only — the resting copy is opaque.
        Assert.Equal(1, ctx.OpacityPushes.Count(o => MathF.Abs(o - 0.375f) < 0.001f));
    }
}
