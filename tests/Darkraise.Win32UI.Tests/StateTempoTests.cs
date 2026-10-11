namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.1 (M-28, A-3): the <see cref="Control.IsHovered"/>/<see cref="Control.IsPressed"/> setters
/// classify every box-style change into a §7 tempo — hover-in 90ms, hover-out 140ms, press-in instant,
/// press-out 90ms, everything else (the <see cref="StateChangeKind.Toggle"/> default) 150ms — resolved
/// from live theme tokens at <see cref="Control.InvalidateBoxStyle"/> call time. Wires a Window's
/// FrameScheduler test seam (no real HWND — this suite runs in parallel and a real popup/window would
/// crash it) so <c>Transition.Tick</c> can be driven deterministically.
/// </summary>
[Collection("ThemeManager")]
public class StateTempoTests
{
    public StateTempoTests() => ThemeManager.Initialize();

    private sealed class TempoProbe : Control
    {
        public TempoProbe() => UsesBoxModel = true;

        protected override BoxStyle ComputeBoxStyle() =>
            new()
            {
                Background =
                    IsPressed ? new Color(10, 10, 10)
                    : IsHovered ? new Color(150, 150, 150)
                    : new Color(200, 200, 200),
            };
    }

    private sealed class OverridingProbe : Control
    {
        public OverridingProbe() => UsesBoxModel = true;

        protected override BoxStyle ComputeBoxStyle() =>
            new() { Background = IsHovered ? new Color(150, 150, 150) : new Color(200, 200, 200) };

        protected internal override void OnMouseEnter()
        {
            base.OnMouseEnter();
            InvalidateBoxStyle(); // mirrors Button/CheckBox/etc.'s post-setter call — must be a no-op here
        }
    }

    private static Window WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    private static TempoProbe WireProbe()
    {
        var probe = new TempoProbe { IsVisualNode = true, OwnerWindow = WireWindow() };
        _ = probe.CurrentBoxStyle; // establish the rest-state cache before any state change
        return probe;
    }

    [Fact]
    public void HoverIn_ReachesTargetAt90ms_NotBefore()
    {
        var probe = WireProbe();
        var restColor = probe.CurrentBoxStyle.Background;

        probe.IsHovered = true;

        Assert.True(probe.BoxTransition!.IsAnimating);
        Assert.Equal(restColor, probe.CurrentBoxStyle.Background); // still at "from" right after Start

        probe.BoxTransition.Tick(89f);
        Assert.True(probe.BoxTransition.IsAnimating, "hover-in is 90ms — 89ms alone must not reach target");

        probe.BoxTransition.Tick(1f); // total 90ms
        Assert.False(probe.BoxTransition.IsAnimating);
        Assert.Equal(new Color(150, 150, 150), probe.CurrentBoxStyle.Background);
    }

    [Fact]
    public void HoverOut_ReachesTargetAt140ms_Not90ms()
    {
        var probe = WireProbe();
        probe.IsHovered = true;
        probe.BoxTransition!.Tick(90f); // settle hovered

        probe.IsHovered = false;

        probe.BoxTransition.Tick(90f);
        Assert.True(probe.BoxTransition.IsAnimating, "hover-out is 140ms — 90ms alone must not reach target");

        probe.BoxTransition.Tick(50f); // total 140ms
        Assert.False(probe.BoxTransition.IsAnimating);
        Assert.Equal(new Color(200, 200, 200), probe.CurrentBoxStyle.Background);
    }

    [Fact]
    public void PressIn_IsInstant_SameFrameAsMouseDown()
    {
        var probe = WireProbe();

        probe.IsPressed = true;

        Assert.False(probe.BoxTransition!.IsAnimating); // 0ms duration snaps immediately
        Assert.Equal(new Color(10, 10, 10), probe.CurrentBoxStyle.Background);
    }

    [Fact]
    public void PressOut_ReachesTargetAt90ms()
    {
        var probe = WireProbe();
        probe.IsPressed = true; // instant

        probe.IsPressed = false;

        Assert.True(probe.BoxTransition!.IsAnimating);
        probe.BoxTransition.Tick(89f);
        Assert.True(probe.BoxTransition.IsAnimating, "press-out is 90ms — 89ms alone must not reach target");

        probe.BoxTransition.Tick(1f); // total 90ms
        Assert.False(probe.BoxTransition.IsAnimating);
        Assert.Equal(new Color(200, 200, 200), probe.CurrentBoxStyle.Background);
    }

    [Fact]
    public void UnclassifiedChange_DefaultsToToggle_150ms()
    {
        var probe = WireProbe();

        probe.BorderColor = new Color(1, 2, 3); // any box-style change with no more specific kind

        Assert.True(probe.BoxTransition!.IsAnimating);
        probe.BoxTransition.Tick(149f);
        Assert.True(probe.BoxTransition.IsAnimating, "unclassified changes use the 150ms Toggle tempo");

        probe.BoxTransition.Tick(1f); // total 150ms
        Assert.False(probe.BoxTransition.IsAnimating);
    }

    [Fact]
    public void DerivedOverride_RedundantInvalidateBoxStyleCall_DoesNotResetTempo()
    {
        // Mirrors Button.OnMouseEnter/CheckBox.OnMouseEnter/etc.: base.OnMouseEnter() then an
        // unconditional InvalidateBoxStyle() call. Since IsHovered's setter already started the
        // HoverIn transition, this second call must find the cache already at target and no-op —
        // NOT restart the transition at the 150ms Toggle default.
        var probe = new OverridingProbe { IsVisualNode = true, OwnerWindow = WireWindow() };
        _ = probe.CurrentBoxStyle;

        probe.IsHovered = true;
        probe.OnMouseEnter();

        probe.BoxTransition!.Tick(90f);
        Assert.False(
            probe.BoxTransition.IsAnimating,
            "the redundant call must not have restarted the transition at a longer tempo"
        );
    }
}
