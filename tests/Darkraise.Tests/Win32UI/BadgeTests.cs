namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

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
    public void ViewBadge_StandaloneOverload_SetsIcon()
    {
        var badge = View.Badge("Online", Badge.BadgeVariant.Green, Badge.BadgeSize.Md, IconKind.Check);
        Assert.Equal(IconKind.Check, badge.Icon);
        Assert.Equal("Online", badge.Text);
    }
}
