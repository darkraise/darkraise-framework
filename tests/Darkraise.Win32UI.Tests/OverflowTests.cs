namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 6.2 (CL-5): the public per-container <see cref="Overflow"/> property on <see cref="Panel"/>,
/// <see cref="LayoutPrimitives.Box"/>, and <see cref="ContainerControl"/> — unset preserves each class's
/// current effective clipping exactly; an explicit set wins over any subclass default.
/// </summary>
[Collection("ThemeManager")]
public class OverflowTests
{
    public OverflowTests() => ThemeManager.Initialize();

    // A Collapsible-style stub: ClipChildren tracks a mutable flag, mirroring Collapsible.ClipsContent
    // (=> _animating) and its InvalidateBoxStyle(animate: false) call on every flip.
    private sealed class DynamicClipStub : Panel
    {
        private bool _animating;

        public bool Animating
        {
            get => _animating;
            set
            {
                _animating = value;
                InvalidateBoxStyle(animate: false);
            }
        }

        protected override BoxStyle ComputeBoxStyle() => base.ComputeBoxStyle() with { ClipChildren = _animating };
    }

    private static Window WireWindow()
    {
        var window = new Window { Width = 400, Height = 300 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    [Fact]
    public void Panel_Overflow_DefaultsToVisible_AndDoesNotClip()
    {
        var panel = new Panel();
        Assert.Equal(Overflow.Visible, panel.Overflow);
        Assert.False(panel.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void Box_Overflow_DefaultsToVisible_AndDoesNotClip()
    {
        var box = new Darkraise.Win32UI.Controls.LayoutPrimitives.Box();
        Assert.Equal(Overflow.Visible, box.Overflow);
        Assert.False(box.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void PlainContainerControl_Overflow_DefaultsToHidden_AndClips()
    {
        // Deliberate asymmetry pin: the BoxStyle struct default (ClipChildren = true, BoxStyle.cs:72)
        // predates this property and must not change for a bare ContainerControl — only Panel/Box
        // override it to false (the shadow-escape fix, ElevationClippingTests). A plain ContainerControl
        // keeps its historical always-clip behaviour unless a consumer explicitly opts out.
        var container = new ContainerControl();
        Assert.Equal(Overflow.Hidden, container.Overflow);
        Assert.True(container.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void Panel_ExplicitOverflowHidden_EnablesClipping()
    {
        // The CL-5 headline: app code can finally enable clipping on a Panel instance.
        var panel = new Panel { Overflow = Overflow.Hidden };
        Assert.True(panel.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void Border_ExplicitOverflowVisible_DisablesClipping_EvenThoughBorderSetsClipChildrenItself()
    {
        // Border sets ClipChildren = true directly inside its own ComputeBoxStyle (not via a virtual
        // ClipsContent hook) — the consumer override must still win, proving the funnel applies
        // post-ComputeBoxStyle rather than requiring per-control edits.
        var border = new Border { Overflow = Overflow.Visible };
        Assert.False(border.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void Carousel_ExplicitOverflowVisible_DisablesClipping()
    {
        var carousel = new Carousel { Overflow = Overflow.Visible };
        Assert.False(carousel.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void UnsetOverflow_TracksDynamicClipsContent()
    {
        var stub = new DynamicClipStub();
        Assert.Equal(Overflow.Visible, stub.Overflow);
        Assert.False(stub.CurrentBoxStyle.ClipChildren);

        stub.Animating = true;

        Assert.Equal(Overflow.Hidden, stub.Overflow);
        Assert.True(stub.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void Overflow_Set_NeverAnimates_AndGuardsRedundantSet()
    {
        var panel = new Panel { IsVisualNode = true, OwnerWindow = WireWindow() };
        _ = panel.CurrentBoxStyle; // establish the rest-state cache before any change

        panel.Overflow = Overflow.Hidden;

        // A boolean clip flip must snap, never tween — even with a live FrameScheduler attached.
        Assert.Null(panel.BoxTransition);
        Assert.True(panel.CurrentBoxStyle.ClipChildren);

        panel.Overflow = Overflow.Hidden; // redundant set — guarded no-op
        Assert.Null(panel.BoxTransition);
        Assert.True(panel.CurrentBoxStyle.ClipChildren);
    }

    [Fact]
    public void ScrollViewer_BaseTypedOverflowVisible_CannotDefeatViewportClip()
    {
        // ScrollViewer's `new` Overflow (the axis enum) only shadows by STATIC type — a base-typed
        // reference still reaches ContainerControl.Overflow, which without a ScrollViewer-side seal
        // would force ClipChildren=false and let content bleed out of the scroller.
        var sv = new ScrollViewer();
        ((ContainerControl)sv).Overflow = Overflow.Visible;

        Assert.True(sv.CurrentBoxStyle.ClipChildren, "the viewport clip is ScrollViewer's contract (§13.4) — never defeatable");
        Assert.Equal(ScrollOverflow.Vertical, sv.Overflow); // the axis facade is untouched by the base set
    }

    private sealed class LayoutCounterPanel : Panel
    {
        public int LayoutCount;

        public override void PerformLayout() => LayoutCount++;
    }

    [Fact]
    public void Overflow_Setter_DoesNotTriggerHostLayout()
    {
        // Clipping is paint-time only — the setter must call InvalidateBoxStyle, never RequestHostLayout.
        var host = new LayoutCounterPanel();
        var child = new Panel();
        host.Add(child); // Add() triggers one layout pass on host — captured below, not asserted against
        _ = child.CurrentBoxStyle; // establish the rest-state cache (ClipChildren = false, Panel's default)

        int before = host.LayoutCount;
        child.Overflow = Overflow.Hidden;

        Assert.Equal(before, host.LayoutCount);
        Assert.True(child.CurrentBoxStyle.ClipChildren);
    }
}
