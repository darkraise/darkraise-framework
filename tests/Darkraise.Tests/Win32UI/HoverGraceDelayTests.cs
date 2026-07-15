namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Phase 7.11 (finding ON-6): HoverCard close grace (crossable <c>SpacingSm</c> gap) + Tooltip
/// warm-chain skip-delay. Spec: docs/superpowers/specs/2026-07-14-hover-grace-delays-design.md.
/// Acceptance contract: docs/win32ui/design/overlays.md (Tooltip states/motion §41-53/76-77,
/// HoverCard grace/motion §94/108-116/130).
///
/// ALL HWND-free, mirroring EscapeDismissalTests/CascadeSelectTests: "open" is established via
/// <see cref="Popover.MarkOpenForTest"/> (a real popup HWND is thread-affine and crashes the test
/// host under this suite's parallel execution), trigger enter/exit is driven via the real
/// <see cref="Control.OnMouseEnter"/>/<see cref="Control.OnMouseLeave"/> (firing the
/// MouseEntered/MouseExited events <see cref="Tooltip"/> actually subscribes to), the popup-side
/// gap crossing is driven via the new <see cref="Popover.PopupPointerEnterForTest"/>/
/// <see cref="Popover.PopupPointerExitForTest"/> seams, and time is driven via
/// <see cref="Tooltip.AdvanceHoverClockForTest"/> — the REAL <c>HoverTickShim.OnFrameTick</c>
/// dispatch fed a synthetic delta, never a wall clock.
/// </summary>
[Collection("ThemeManager")]
public class HoverGraceDelayTests
{
    public HoverGraceDelayTests()
    {
        ThemeManager.Initialize();
        // The warm-chain timestamp is a static shared across every Tooltip/HoverCard in the process
        // (by design — decision 3: the chain works ACROSS instances). Reset it so an earlier test's
        // close can't warm-open this test's tooltip. Isolation invariant: any test class that
        // OPENS+CLOSES a plain Tooltip must carry [Collection("ThemeManager")] — the shared static's
        // isolation rests on that serialization.
        Tooltip.ResetWarmChainForTest();
    }

    private static HoverCard NewOpenHoverCard(Control trigger)
    {
        var card = new HoverCard
        {
            Target = trigger,
            Content = new Label { Text = "profile" },
        };
        card.MarkOpenForTest();
        return card;
    }

    // ── (a) HoverCard grace ──

    [Fact]
    public void TriggerExit_KeepsCardOpen_ThroughGraceWindow()
    {
        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave();
        card.AdvanceHoverClockForTest(299f);

        Assert.True(card.IsOpen);
    }

    [Fact]
    public void TriggerExit_GraceElapses_Closes()
    {
        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave();
        card.AdvanceHoverClockForTest(300f);

        Assert.False(card.IsOpen);
    }

    [Fact]
    public void EnteringCard_MidGrace_CancelsClose_StaysOpenIndefinitely()
    {
        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave();
        card.AdvanceHoverClockForTest(150f);
        card.PopupPointerEnterForTest(); // pointer crossed the gap onto the card
        card.AdvanceHoverClockForTest(10_000f); // way past the grace window

        Assert.True(card.IsOpen);
        Assert.False(card.IsCloseGracePendingForTest);
    }

    [Fact]
    public void LeavingCard_ReArmsTheSameGraceWindow()
    {
        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave();
        card.AdvanceHoverClockForTest(250f);
        card.PopupPointerEnterForTest(); // crossed the gap — cancels the close
        card.AdvanceHoverClockForTest(1000f);
        Assert.True(card.IsOpen);

        card.PopupPointerExitForTest(); // leaving the card re-arms a FRESH 300ms grace
        card.AdvanceHoverClockForTest(299f);
        Assert.True(card.IsOpen);

        card.AdvanceHoverClockForTest(1f); // total 300ms since the re-arm point
        Assert.False(card.IsOpen);
    }

    [Fact]
    public void ReEnteringTrigger_MidGrace_Cancels()
    {
        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave();
        card.AdvanceHoverClockForTest(150f);
        trigger.OnMouseEnter();
        card.AdvanceHoverClockForTest(10_000f);

        Assert.True(card.IsOpen);
        Assert.False(card.IsCloseGracePendingForTest);
    }

    // A close that fires WHILE the pointer is inside the card (Esc-dismissal, ancestor-scroll
    // close) never gets a WM_MOUSELEAVE, so the popup-level tracking flags would stay latched.
    // On the next open, a latched _trackingPopupMouseLeave suppresses the TrackMouseEvent re-arm
    // (the grace machine's ONLY "left the card" signal — a HoverCard doesn't capture the mouse) and
    // a latched _pointerInsidePopup swallows the next enter, so the crossable gap silently dies for
    // that instance. LogicalClose must reset both.
    [Fact]
    public void CloseWhilePointerInsideCard_Reopen_GapCrossingStillWorks()
    {
        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);

        card.PopupPointerEnterForTest(); // pointer genuinely inside the card...
        card.IsOpen = false; // ...when an Esc/ancestor-scroll close fires — no WM_MOUSELEAVE arrives

        Assert.False(card.PopupPointerInsideForTest); // tracking must not survive the close
        Assert.False(card.TrackingPopupMouseLeaveForTest);

        card.MarkOpenForTest(); // reopen the SAME instance

        trigger.OnMouseLeave(); // arms the grace
        card.PopupPointerEnterForTest(); // crossing onto the card must cancel it (a stale inside=true would swallow this)
        Assert.False(card.IsCloseGracePendingForTest);

        card.PopupPointerExitForTest(); // leaving the card must re-arm the grace
        Assert.True(card.IsCloseGracePendingForTest);
        card.AdvanceHoverClockForTest(300f);
        Assert.False(card.IsOpen);
    }

    [Fact]
    public void LeavingBothTriggerAndCard_Closes()
    {
        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave();
        card.PopupPointerEnterForTest();
        card.PopupPointerExitForTest(); // touched the card briefly, then left it too
        card.AdvanceHoverClockForTest(300f);

        Assert.False(card.IsOpen);
    }

    // ── (b) Tooltip regression: CloseGraceMs 0 short-circuits to the original instant-close path ──

    [Fact]
    public void PlainTooltip_TriggerExit_ClosesInstantly_NoGrace()
    {
        var trigger = new Button();
        var tip = new Tooltip { Target = trigger, Text = "tip" };
        tip.MarkOpenForTest();

        trigger.OnMouseLeave();

        Assert.False(tip.IsOpen); // instant — no ticks needed at all
        Assert.False(tip.IsCloseGracePendingForTest);
        Assert.Equal(0, tip.CloseGraceMsForTest);
    }

    [Fact]
    public void PlainTooltip_PopupPointerCrossing_NeverArmsGrace()
    {
        var trigger = new Button();
        var tip = new Tooltip { Target = trigger, Text = "tip" };
        tip.MarkOpenForTest();

        tip.PopupPointerEnterForTest();
        tip.PopupPointerExitForTest();

        Assert.False(tip.IsCloseGracePendingForTest);
    }

    // ── (c) Warm chain ──

    [Fact]
    public void SecondTooltip_EntersWithinWarmWindow_OpensWithNoDwell()
    {
        var t1 = new Button();
        var tip1 = new Tooltip { Target = t1, Text = "one" };
        tip1.MarkOpenForTest();
        t1.OnMouseLeave(); // closes + stamps the warm chain

        var t2 = new Button();
        var tip2 = new Tooltip
        {
            Target = t2,
            Text = "two",
            HwndFreeOpenForTest = true,
        };
        t2.OnMouseEnter();

        Assert.True(tip2.IsOpen); // no dwell paid — well inside the 300ms warm window
        Assert.Equal(IntPtr.Zero, tip2.Handle); // opened via the seam, never a real popup HWND
    }

    [Fact]
    public void Tooltip_NoActiveWarmChain_RequiresTheFullDwell()
    {
        Tooltip.ResetWarmChainForTest(); // simulate no primed chain (equivalent to >300ms elapsed)

        var trigger = new Button();
        var tip = new Tooltip
        {
            Target = trigger,
            Text = "tip",
            HwndFreeOpenForTest = true,
        };
        trigger.OnMouseEnter();
        tip.AdvanceHoverClockForTest(499f);
        Assert.False(tip.IsOpen);

        tip.AdvanceHoverClockForTest(1f); // total 500ms — the full OpenDelay
        Assert.True(tip.IsOpen);
        Assert.Equal(IntPtr.Zero, tip.Handle); // opened via the seam, never a real popup HWND
    }

    [Fact]
    public void HoverCard_NeverWarmOpens_AlwaysPaysTheFullDwell()
    {
        var t1 = new Button();
        var tip1 = new Tooltip { Target = t1, Text = "one" };
        tip1.MarkOpenForTest();
        t1.OnMouseLeave(); // stamps the warm chain

        var t2 = new Button();
        var card = new HoverCard
        {
            Target = t2,
            Content = new Label { Text = "profile" },
            HwndFreeOpenForTest = true,
        };
        t2.OnMouseEnter();
        card.AdvanceHoverClockForTest(699f);

        Assert.False(card.IsOpen); // still dwelling — the warm chain never applies to HoverCard

        card.AdvanceHoverClockForTest(1f); // total 700ms
        Assert.True(card.IsOpen);
        Assert.Equal(IntPtr.Zero, card.Handle); // opened via the seam, never a real popup HWND
    }

    [Fact]
    public void HoverCard_Closing_NeverStampsTheWarmChain()
    {
        Tooltip.ResetWarmChainForTest();

        var t1 = new Button();
        var card = NewOpenHoverCard(t1);
        t1.OnMouseLeave(); // HoverCard: starts a 300ms close grace, not an instant close
        card.AdvanceHoverClockForTest(300f); // grace elapses -> closes

        var t2 = new Button();
        var tip = new Tooltip { Target = t2, Text = "two" };
        t2.OnMouseEnter();

        Assert.False(tip.IsOpen); // the HoverCard's close must not have warm-opened this tooltip
        Assert.True(tip.IsHoverPendingForTest); // it is dwelling normally, not skipped
    }

    // ── (d) Reduced motion: grace/dwell/warm are interaction cadence, never clamped ──

    [Fact]
    public void GraceAndDwell_AreNotZeroedByReducedMotion()
    {
        using var scope = new MotionSettingsScope(false);

        Assert.Equal(300, new HoverCard().CloseGraceMsForTest);
        Assert.Equal(0, new Tooltip().CloseGraceMsForTest);

        var trigger = new Button();
        var card = NewOpenHoverCard(trigger);
        trigger.OnMouseLeave();
        card.AdvanceHoverClockForTest(299f);
        Assert.True(card.IsOpen); // the grace window is still the full 300ms under reduced motion

        var t2 = new Button();
        var tip = new Tooltip { Target = t2, Text = "tip" };
        t2.OnMouseEnter();
        tip.AdvanceHoverClockForTest(499f);
        Assert.False(tip.IsOpen); // the dwell is still the full 500ms under reduced motion
    }

    // ── (e) Trigger click: instant hide + dwell reset (D4 — verified PRE-EXISTING, pinned here) ──

    [Fact]
    public void TriggerClick_WhileDwelling_ResetsDwell_NoReopenWithoutReenter()
    {
        var trigger = new Button();
        var tip = new Tooltip { Target = trigger, Text = "tip" };
        trigger.OnMouseEnter();
        Assert.True(tip.IsHoverPendingForTest);

        trigger.OnClick();

        Assert.False(tip.IsHoverPendingForTest);
        tip.AdvanceHoverClockForTest(1000f); // the dwell would long since have fired if not reset
        Assert.False(tip.IsOpen);
    }

    [Fact]
    public void TriggerClick_WhileOpen_HidesInstantly()
    {
        var trigger = new Button();
        var tip = new Tooltip { Target = trigger, Text = "tip" };
        tip.MarkOpenForTest();

        trigger.OnClick();

        Assert.False(tip.IsOpen);
    }

    // ── (f) Shim registration sets OwnerWindow first (the FrameScheduler drop gotcha) ──

    private static Window WireWindow()
    {
        var window = new Window { Width = 400, Height = 400 };
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        return window;
    }

    // Tooltip.TargetOwnerWindow() resolves via Control.FindOwnerWindow(), which walks the PARENT
    // chain (not the OwnerWindow property directly) — mirror a real attached trigger by parenting it
    // under the window, the way Window.Add(...) would.
    private static Button NewTriggerIn(Window window)
    {
        var trigger = new Button { OwnerWindow = window, Parent = window };
        return trigger;
    }

    [Fact]
    public void DwellRegistration_SetsOwnerWindow_BeforeRegistering()
    {
        var window = WireWindow();
        var trigger = NewTriggerIn(window);
        var tip = new Tooltip { Target = trigger, Text = "tip" };

        trigger.OnMouseEnter();

        var scheduler = window.FrameScheduler!;
        Assert.True(scheduler.IsRegisteredContinuousForTest(tip.HoverTickShimForTest));
        Assert.Same(window, tip.HoverTickShimForTest.OwnerWindow);
    }

    [Fact]
    public void GraceRegistration_SetsOwnerWindow_BeforeRegistering()
    {
        var window = WireWindow();
        var trigger = NewTriggerIn(window);
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave(); // starts the close grace — the NEW registration site under test

        var scheduler = window.FrameScheduler!;
        Assert.True(scheduler.IsRegisteredContinuousForTest(card.HoverTickShimForTest));
        Assert.Same(window, card.HoverTickShimForTest.OwnerWindow);
    }

    [Fact]
    public void GraceElapsing_UnregistersTheShim_IdleZero()
    {
        var window = WireWindow();
        var trigger = NewTriggerIn(window);
        var card = NewOpenHoverCard(trigger);

        trigger.OnMouseLeave();
        card.AdvanceHoverClockForTest(300f); // elapses -> closes

        Assert.Equal(0, window.FrameScheduler!.ContinuousRegistrationCountForTest);
    }

    [Fact]
    public void DwellCompleting_UnregistersTheShim_IdleZero()
    {
        var window = WireWindow();
        var trigger = NewTriggerIn(window);
        var tip = new Tooltip
        {
            Target = trigger,
            Text = "tip",
            HwndFreeOpenForTest = true,
        };

        trigger.OnMouseEnter();
        tip.AdvanceHoverClockForTest(500f); // dwell completes -> opens

        Assert.Equal(0, window.FrameScheduler!.ContinuousRegistrationCountForTest);
        Assert.Equal(IntPtr.Zero, tip.Handle); // opened via the seam, never a real popup HWND
    }
}
