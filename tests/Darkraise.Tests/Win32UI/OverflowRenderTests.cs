using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// Task 6.2 (CL-5): pins the §13.2 ink-vs-layout split through the real renderer. The renderer ordering
/// itself (own shadow before the child clip is pushed, focus ring after it is popped) was already correct
/// at HEAD — these are regression tests, not a reorder.
/// </summary>
[Collection("ThemeManager")]
public class OverflowRenderTests
{
    public OverflowRenderTests() => ThemeManager.Initialize();

    /// <summary>Panel stub exposing a settable Shadows list, isolated from Card's border/background/radius
    /// so the recorded op list only contains the shadow and (when clipping) the clip op.</summary>
    private sealed class ShadowPanel : Panel
    {
        private ReadOnlyMemory<BoxShadow> _stubShadows;

        // A real invalidating setter (like every production ComputeBoxStyle input) rather than a bare
        // auto-property — object-initializer property order must not matter for the cached BoxStyle.
        public ReadOnlyMemory<BoxShadow> StubShadows
        {
            get => _stubShadows;
            set
            {
                _stubShadows = value;
                InvalidateBoxStyle(animate: false);
            }
        }

        protected override BoxStyle ComputeBoxStyle() => base.ComputeBoxStyle() with { Shadows = _stubShadows };

        public override void PerformLayout() { } // keep manually-assigned child bounds (mirrors ZoomEffectHost)
    }

    private static (ShadowPanel Outer, ShadowPanel Inner, BoxShadow OwnShadow, BoxShadow ChildShadow) BuildNestedClippingPanel()
    {
        var ownShadow = new BoxShadow(0, 4, 8, 0, new Color(10, 10, 10, 90));
        var childShadow = new BoxShadow(0, 4, 8, 0, new Color(20, 20, 20, 90));

        var outer = new ShadowPanel { Overflow = Overflow.Hidden, StubShadows = new[] { ownShadow } };
        outer.IsVisualNode = true;

        var inner = new ShadowPanel { StubShadows = new[] { childShadow } };
        outer.Add(inner);
        inner.IsVisualNode = true;

        outer.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        // Positioned entirely past outer's right edge (outer is 0..200) — a real ancestor clip removes
        // ink with zero geometric overlap outright; a child positioned WITHIN the clip whose blur merely
        // extends a few px past its own box would still show through (this fake doesn't model per-pixel
        // blur falloff), so full exclusion is what unambiguously proves the clip, not just partial overlap.
        inner.ArrangeOverride(new Rectangle(250, 20, 50, 50));

        return (outer, inner, ownShadow, childShadow);
    }

    [Fact]
    public void Overflow_Hidden_OwnShadow_StillRenders()
    {
        var (outer, _, ownShadow, _) = BuildNestedClippingPanel();

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(outer, ctx, 200, 200);

        Assert.Contains(ctx.Shadows, s => s.Shadow.Color == ownShadow.Color);
    }

    [Fact]
    public void Overflow_Hidden_DescendantShadow_IsClippedAway()
    {
        var (outer, _, _, childShadow) = BuildNestedClippingPanel();

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(outer, ctx, 200, 200);

        Assert.DoesNotContain(ctx.Shadows, s => s.Shadow.Color == childShadow.Color);
    }

    [Fact]
    public void Overflow_Hidden_OwnShadowPaintsBeforeChildClipIsPushed()
    {
        var (outer, _, ownShadow, _) = BuildNestedClippingPanel();

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(outer, ctx, 200, 200);

        var shadowEntry = Assert.Single(ctx.Shadows, s => s.Shadow.Color == ownShadow.Color);
        var clipEntry = Assert.Single(ctx.Clips); // the panel has no rounding, so it's an axis-aligned SetClip
        Assert.True(
            shadowEntry.Sequence < clipEntry.Sequence,
            "the container's own shadow must paint before its child clip is pushed (design-system.md §13.2)"
        );
    }
}
