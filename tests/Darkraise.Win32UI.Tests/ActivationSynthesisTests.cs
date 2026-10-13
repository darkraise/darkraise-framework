namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Task 4.4 (A-2, S-7, CL-12): the base opt-in activation contract (<c>ActivatesOnEnter</c> /
/// <c>ActivatesOnSpace</c> on <see cref="Control"/>) — Enter fires <see cref="Control.OnClick"/> on
/// key-down, Space arms on key-down and fires on key-up, Esc cancels an armed Space — plus its wiring
/// on Button/Toggle/ToggleSwitch/CheckBox/Collapsible/Accordion and the Esc-vs-overlay precedence rule
/// added to <see cref="InputRouter.HandleEscape"/>.
/// </summary>
[Collection("ThemeManager")]
public class ActivationSynthesisTests
{
    public ActivationSynthesisTests() => ThemeManager.Initialize();

    private const int VkReturn = 0x0D;
    private const int VkSpace = 0x20;
    private const int VkEscape = 0x1B;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;

    // ── Base contract, isolated from any specific control's OnClick side effects ──

    private sealed class ActivationProbe : Control
    {
        public bool EnterEnabled;
        public bool SpaceEnabled;
        public int ClickCount;

        protected override bool ActivatesOnEnter => EnterEnabled;
        protected override bool ActivatesOnSpace => SpaceEnabled;

        protected internal override void OnClick()
        {
            base.OnClick();
            ClickCount++;
        }
    }

    [Fact]
    public void BaseContract_Space_ArmsOnDown_DoesNotFireUntilKeyUp()
    {
        var probe = new ActivationProbe { SpaceEnabled = true };

        Assert.True(probe.OnKeyDown(VkSpace));
        Assert.Equal(0, probe.ClickCount);
        Assert.True(probe.IsPressed); // pressed visual while armed
        Assert.True(probe.IsKeyActivationArmed);

        probe.OnKeyUp(VkSpace);
        Assert.Equal(1, probe.ClickCount);
        Assert.False(probe.IsPressed);
        Assert.False(probe.IsKeyActivationArmed);
    }

    [Fact]
    public void BaseContract_Enter_FiresImmediately_NeverArms()
    {
        var probe = new ActivationProbe { EnterEnabled = true };

        Assert.True(probe.OnKeyDown(VkReturn));
        Assert.Equal(1, probe.ClickCount);
        Assert.False(probe.IsKeyActivationArmed);
    }

    [Fact]
    public void BaseContract_NeitherOptIn_KeyIsUnhandled()
    {
        var probe = new ActivationProbe(); // both false — the framework default
        Assert.False(probe.OnKeyDown(VkSpace));
        Assert.False(probe.OnKeyDown(VkReturn));
        Assert.Equal(0, probe.ClickCount);
    }

    [Fact]
    public void BaseContract_HeldSpace_AutoRepeat_FiresOnlyOnce()
    {
        var probe = new ActivationProbe { SpaceEnabled = true };

        probe.OnKeyDown(VkSpace); // first WM_KEYDOWN
        probe.OnKeyDown(VkSpace); // OS auto-repeat while held
        probe.OnKeyDown(VkSpace); // another repeat
        Assert.Equal(0, probe.ClickCount);

        probe.OnKeyUp(VkSpace);
        Assert.Equal(1, probe.ClickCount);
    }

    [Fact]
    public void CancelKeyActivation_DisarmsWithoutFiring_AndLateKeyUpIsInert()
    {
        var probe = new ActivationProbe { SpaceEnabled = true };
        probe.OnKeyDown(VkSpace);
        Assert.True(probe.IsKeyActivationArmed);

        probe.CancelKeyActivation();
        Assert.False(probe.IsKeyActivationArmed);
        Assert.False(probe.IsPressed);

        probe.OnKeyUp(VkSpace); // a key-up arriving after the cancel must not fire
        Assert.Equal(0, probe.ClickCount);
    }

    // ── Button (Enter + Space) ──

    [Fact]
    public void Button_Space_ArmsOnDown_FiresOnUp()
    {
        var button = new Button();
        int clicks = 0;
        button.Click += () => clicks++;

        button.OnKeyDown(VkSpace);
        Assert.Equal(0, clicks);
        Assert.True(button.IsPressed);

        button.OnKeyUp(VkSpace);
        Assert.Equal(1, clicks);
        Assert.False(button.IsPressed);
    }

    [Fact]
    public void Button_Enter_FiresOnKeyDown()
    {
        var button = new Button();
        int clicks = 0;
        button.Click += () => clicks++;

        button.OnKeyDown(VkReturn);
        Assert.Equal(1, clicks);
    }

    [Fact]
    public void Button_Esc_WhilePressed_CancelsWithoutFiring()
    {
        // actions.md: "Esc while pressed cancels the press without firing."
        var button = new Button();
        int clicks = 0;
        button.Click += () => clicks++;

        button.OnKeyDown(VkSpace);
        Assert.True(button.IsKeyActivationArmed);

        button.CancelKeyActivation();
        Assert.False(button.IsPressed);
        button.OnKeyUp(VkSpace);
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void Button_EscCancel_RebuildsCachedBoxStyle_ClearsPressedFill()
    {
        // IsPressed's setter only Invalidate()s (repaints the cached style); CancelKeyActivation
        // must also InvalidateBoxStyle() to rebuild the cache itself, or the pressed fill sticks
        // until some unrelated event happens to rebuild it.
        var button = new Button();

        button.OnKeyDown(VkSpace);
        // Pressed fill: default Secondary variant on a base host (dead-end HostSurface walk) —
        // the host-relative press step above its SurfaceRaised rest fill.
        Assert.Equal(ThemeManager.Current.Surface3, button.CurrentBoxStyle.Background);

        button.CancelKeyActivation();

        Assert.Equal(ThemeManager.Current.SurfaceRaised, button.CurrentBoxStyle.Background); // rest fill, not the stale pressed cache
    }

    // ── Toggle (Enter + Space) ──

    [Fact]
    public void Toggle_Space_ArmsOnDown_FiresOnUp_TogglesIsOn()
    {
        var toggle = new Toggle();
        Assert.False(toggle.IsOn);

        toggle.OnKeyDown(VkSpace);
        Assert.False(toggle.IsOn);

        toggle.OnKeyUp(VkSpace);
        Assert.True(toggle.IsOn);
    }

    [Fact]
    public void Toggle_Enter_TogglesImmediately()
    {
        var toggle = new Toggle();
        toggle.OnKeyDown(VkReturn);
        Assert.True(toggle.IsOn);
    }

    // ── ToggleSwitch (Enter + Space + absolute Left/Right) ──

    [Fact]
    public void ToggleSwitch_Space_ArmsOnDown_FiresOnUp_TogglesIsOn()
    {
        var ts = new ToggleSwitch();
        Assert.False(ts.IsOn);

        ts.OnKeyDown(VkSpace);
        Assert.False(ts.IsOn);
        Assert.True(ts.IsPressed);

        ts.OnKeyUp(VkSpace);
        Assert.True(ts.IsOn);
    }

    [Fact]
    public void ToggleSwitch_Enter_TogglesImmediately()
    {
        var ts = new ToggleSwitch();
        ts.OnKeyDown(VkReturn);
        Assert.True(ts.IsOn);
    }

    [Fact]
    public void ToggleSwitch_LeftArrow_SetsOff_Absolute()
    {
        var ts = new ToggleSwitch { IsOn = true };
        Assert.True(ts.OnKeyDown(VkLeft));
        Assert.False(ts.IsOn);

        // Absolute, not relative: pressing Left again while already off is a no-op, not a toggle.
        Assert.True(ts.OnKeyDown(VkLeft));
        Assert.False(ts.IsOn);
    }

    [Fact]
    public void ToggleSwitch_RightArrow_SetsOn_Absolute()
    {
        var ts = new ToggleSwitch();
        Assert.True(ts.OnKeyDown(VkRight));
        Assert.True(ts.IsOn);

        Assert.True(ts.OnKeyDown(VkRight));
        Assert.True(ts.IsOn);
    }

    // ── CheckBox (Space ONLY — selection.md: Enter submits, never toggles) ──

    [Fact]
    public void CheckBox_Space_ArmsOnDown_FiresOnUp_TogglesChecked()
    {
        var cb = new CheckBox();
        Assert.False(cb.IsChecked);

        cb.OnKeyDown(VkSpace);
        Assert.False(cb.IsChecked);
        Assert.True(cb.IsPressed);

        cb.OnKeyUp(VkSpace);
        Assert.True(cb.IsChecked);
    }

    [Fact]
    public void CheckBox_Enter_IsInert_BubblesUnhandled()
    {
        var cb = new CheckBox();
        Assert.False(cb.OnKeyDown(VkReturn));
        Assert.False(cb.IsChecked);
    }

    // ── Esc-precedence PAIR vs Task 4.3's overlay stack ──

    private static (Window Window, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    [Fact]
    public void EscPrecedence_ArmedSpace_Disarms_NoClick_OverlayStaysOpen()
    {
        var (window, router) = WireWindow();

        var button = new Button { IsVisualNode = true };
        button.OwnerWindow = window;
        int clicks = 0;
        button.Click += () => clicks++;
        router.SetFocus(button, focusVisible: true);

        var popoverTrigger = new Button { IsVisualNode = true };
        popoverTrigger.OwnerWindow = window;
        var popover = new Popover { Target = popoverTrigger };
        popover.MarkOpenForTest();

        Assert.True(router.HandleKeyDown(VkSpace)); // arms the focused button
        Assert.True(button.IsKeyActivationArmed);

        Assert.True(router.HandleKeyDown(VkEscape)); // an in-progress activation owns Esc
        Assert.False(button.IsKeyActivationArmed);
        Assert.False(button.IsPressed);
        Assert.Equal(0, clicks); // OnClick never fired
        Assert.True(popover.IsOpen); // the SAME press did not also dismiss the overlay underneath
        Assert.Same(button, router.FocusedControl); // focus untouched by the cancel
    }

    [Fact]
    public void FocusLoss_WhileSpaceArmed_Disarms_NoSpuriousClickOnLateKeyUp()
    {
        // Task 4.8: Space arms on key-down (IsPressed + armed). Moving focus away (Tab/click elsewhere)
        // must disarm the OUTGOING control — otherwise it stays visually pressed forever and a later
        // key-up (or refocus + Space) fires a spurious OnClick.
        var (window, router) = WireWindow();

        var first = new Button { IsVisualNode = true, OwnerWindow = window };
        int clicks = 0;
        first.Click += () => clicks++;
        var second = new Button { IsVisualNode = true, OwnerWindow = window };

        router.SetFocus(first, focusVisible: true);
        Assert.True(router.HandleKeyDown(VkSpace)); // arms the focused button
        Assert.True(first.IsKeyActivationArmed);
        Assert.True(first.IsPressed);

        router.SetFocus(second, focusVisible: true); // focus leaves the armed control
        Assert.Same(second, router.FocusedControl);
        Assert.False(first.IsKeyActivationArmed); // disarmed on focus loss
        Assert.False(first.IsPressed); // pressed visual cleared

        first.OnKeyUp(VkSpace); // a late key-up routed to the old control must not fire
        Assert.Equal(0, clicks);
    }

    [Fact]
    public void EscPrecedence_NothingArmed_OverlayOpen_EscStillClosesOverlay()
    {
        // Regression guard for Task 4.3: the new armed-activation check must not shadow the existing
        // overlay-dismissal path when nothing is armed.
        var (window, router) = WireWindow();

        var button = new Button { IsVisualNode = true };
        button.OwnerWindow = window;
        router.SetFocus(button, focusVisible: true); // focused, but NOT armed

        var popoverTrigger = new Button { IsVisualNode = true };
        popoverTrigger.OwnerWindow = window;
        var popover = new Popover { Target = popoverTrigger };
        popover.MarkOpenForTest();

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.False(popover.IsOpen);
        Assert.Same(popoverTrigger, router.FocusedControl);
    }

    // ── Collapsible header (CL-12) ──

    [Fact]
    public void Collapsible_IsFocusable()
    {
        Assert.True(new Collapsible().Focusable);
    }

    [Fact]
    public void Collapsible_Space_ArmsOnDown_FiresOnUp_TogglesOpen()
    {
        var pane = new Collapsible { IsOpen = false };
        pane.IsFocused = true;

        pane.OnKeyDown(VkSpace);
        Assert.False(pane.IsOpen);
        Assert.True(pane.IsPressed);

        pane.OnKeyUp(VkSpace);
        Assert.True(pane.IsOpen);
    }

    [Fact]
    public void Collapsible_Enter_TogglesImmediately()
    {
        var pane = new Collapsible { IsOpen = false };
        pane.IsFocused = true;
        pane.OnKeyDown(VkReturn);
        Assert.True(pane.IsOpen);
    }

    [Fact]
    public void Collapsible_MouseClick_ReleasedOutsideHeader_DoesNotToggle()
    {
        // OnClick is gated on where the press STARTED, matching the mouse-click gesture (down+up),
        // not the old fire-on-mousedown behavior this task replaced to unblock keyboard activation.
        var pane = new Collapsible { IsOpen = false };
        pane.OnMouseDown(MouseButton.Left, 10, 50); // below the header row
        pane.OnClick();
        Assert.False(pane.IsOpen);

        pane.OnMouseDown(MouseButton.Left, 10, 5); // inside the header row
        pane.OnClick();
        Assert.True(pane.IsOpen);
    }

    [Fact]
    public void Collapsible_FocusRing_PaintsAroundHeaderRowOnly_WhenFocusVisible()
    {
        var pane = new Collapsible
        {
            Title = "Advanced",
            IsVisualNode = true,
            Width = 300,
            IsOpen = false,
        };
        var contentArea = new Rectangle(0, 32, 300, 0); // Padding.Top == Tokens.Cell (32) when closed

        var atRest = new RecordingDrawingContext();
        pane.OnPaintContent(atRest, contentArea);
        Assert.DoesNotContain(atRest.Rects, r => r.Op == "DrawRectangle");

        pane.IsFocusVisible = true;
        var focused = new RecordingDrawingContext();
        pane.OnPaintContent(focused, contentArea);
        // T-5.14: the ring now rounds at Tokens.RadiusSm (agreeing with the hover/press band's own
        // radius), so it paints as DrawRoundedRect, not the square DrawRectangle it used to.
        var ringRects = focused.Rects.Where(r => r.Op == "DrawRoundedRect").ToList();
        Assert.NotEmpty(ringRects);
        // Scoped to the header row (32px), never the whole (open) pane — a few extra px for the halo offset.
        Assert.All(ringRects, r => Assert.True(r.H <= 40, $"ring height {r.H} should stay within the header row"));
    }

    [Fact]
    public void Collapsible_Hover_FillsHeaderRow_ChevronReadsForeground()
    {
        var pane = new Collapsible
        {
            Title = "Advanced",
            IsVisualNode = true,
            Width = 300,
            IsOpen = false,
        };
        var contentArea = new Rectangle(0, 32, 300, 0);

        pane.OnMouseMove(10, 5); // inside the header row
        var ctx = new RecordingDrawingContext();
        pane.OnPaintContent(ctx, contentArea);

        // T-5.14: the hover band rounds at Tokens.RadiusSm — FillRoundedRect, not the old square
        // FillRectangle — while staying full-bleed (only the label/chevron below it inset).
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.Surface1);
    }

    // ── Accordion pane headers (CL-12) ──

    [Fact]
    public void AccordionPane_HeaderHeight_UsesCellLg()
    {
        var acc = new Accordion { IsVisualNode = true, Width = 300 };
        acc.AddPane("Pane", new Panel { Width = 10, Height = 10 }, startOpen: false);
        var pane = (Collapsible)acc.Children[0];

        var measured = pane.MeasureOverride(new Size(300, int.MaxValue));
        Assert.Equal(ThemeManager.Current.CellLg, measured.Height); // closed: header only
    }

    [Fact]
    public void AccordionPane_IsFocusable_KeyboardSpaceToggles()
    {
        var acc = new Accordion { IsVisualNode = true, Width = 300 };
        acc.AddPane("Pane", new Panel { Width = 10, Height = 10 }, startOpen: false);
        var pane = (Collapsible)acc.Children[0];

        Assert.True(pane.Focusable);
        Assert.False(pane.IsOpen);

        pane.IsFocused = true;
        pane.OnKeyDown(VkSpace);
        Assert.False(pane.IsOpen); // armed, not yet fired
        pane.OnKeyUp(VkSpace);
        Assert.True(pane.IsOpen);
    }
}
