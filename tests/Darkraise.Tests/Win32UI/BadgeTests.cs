namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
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
}
