namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.2a (M-29): the §7 overlay duration table. Every surface here resolves its enter/exit
/// durations from the live motion tokens (<c>ThemeTokens.MotionOpenMs</c>/<c>MotionExpressiveMs</c>/
/// <c>MotionLargeMs</c> × <c>MotionExitFactor</c>) rather than a hardcoded literal, and reads them
/// at animation time rather than snapshotting at construction — every assertion below re-reads
/// <see cref="ThemeManager.Current"/> live so a token change would be reflected immediately.
/// </summary>
[Collection("ThemeManager")]
public class OverlayDurationTests
{
    public OverlayDurationTests() => ThemeManager.Initialize();

    private static ThemeTokens Tokens => ThemeManager.Current;

    // ── Popover (base — Tooltip, DropdownMenu inherit) ──

    [Fact]
    public void Popover_OpenDuration_MatchesMotionOpenToken()
    {
        var popover = new Popover();
        Assert.Equal(ThemeTokens.MotionOpenMs, popover.OpenDurationMsForTest);
    }

    [Fact]
    public void Popover_CloseDuration_MatchesMotionOpenTimesExitFactor()
    {
        var popover = new Popover();
        Assert.Equal(ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor, popover.CloseDurationMsForTest);
    }

    // ── HoverCard: inherits Popover's durations verbatim (its overrides are gone) ──

    [Fact]
    public void HoverCard_InheritsPopoverDurations()
    {
        var popover = new Popover();
        var hoverCard = new HoverCard();
        Assert.Equal(popover.OpenDurationMsForTest, hoverCard.OpenDurationMsForTest);
        Assert.Equal(popover.CloseDurationMsForTest, hoverCard.CloseDurationMsForTest);
    }

    // ── ModalDialog ──

    [Fact]
    public void ModalDialog_OpenDuration_DefaultsToMotionExpressiveToken()
    {
        var dialog = new ModalDialog();
        Assert.Equal(ThemeTokens.MotionExpressiveMs, dialog.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void ModalDialog_CloseDuration_DefaultsToMotionExpressiveTimesExitFactor()
    {
        var dialog = new ModalDialog();
        Assert.Equal(ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor, dialog.CloseDuration.TotalMilliseconds);
    }

    [Fact]
    public void ModalDialog_ExplicitOpenDuration_Wins_ResetRestoresDefault()
    {
        var dialog = new ModalDialog();
        dialog.OpenDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, dialog.OpenDuration.TotalMilliseconds);

        dialog.ResetOpenDurationForTest();
        Assert.Equal(ThemeTokens.MotionExpressiveMs, dialog.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void ModalDialog_ExplicitCloseDuration_Wins_ResetRestoresDefault()
    {
        var dialog = new ModalDialog();
        dialog.CloseDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, dialog.CloseDuration.TotalMilliseconds);

        dialog.ResetCloseDurationForTest();
        Assert.Equal(ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor, dialog.CloseDuration.TotalMilliseconds);
    }

    // ── Drawer / Sheet ──

    [Fact]
    public void Drawer_OpenDuration_DefaultsToMotionExpressiveToken()
    {
        var drawer = new Drawer();
        Assert.Equal(ThemeTokens.MotionExpressiveMs, drawer.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void Drawer_CloseDuration_DefaultsToMotionExpressiveTimesExitFactor()
    {
        var drawer = new Drawer();
        Assert.Equal(ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor, drawer.CloseDuration.TotalMilliseconds);
    }

    [Fact]
    public void Drawer_ExplicitOpenDuration_Wins_ResetRestoresDefault()
    {
        var drawer = new Drawer();
        drawer.OpenDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, drawer.OpenDuration.TotalMilliseconds);

        drawer.ResetOpenDurationForTest();
        Assert.Equal(ThemeTokens.MotionExpressiveMs, drawer.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void Sheet_ReportsLargeTempo_WhileDrawerReportsExpressiveTempo()
    {
        var drawer = new Drawer();
        var sheet = new Sheet();

        Assert.Equal(ThemeTokens.MotionExpressiveMs, drawer.OpenDuration.TotalMilliseconds);
        Assert.Equal(ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor, drawer.CloseDuration.TotalMilliseconds);

        Assert.Equal(ThemeTokens.MotionLargeMs, sheet.OpenDuration.TotalMilliseconds);
        Assert.Equal(ThemeTokens.MotionLargeMs * ThemeTokens.MotionExitFactor, sheet.CloseDuration.TotalMilliseconds);
    }

    [Fact]
    public void Sheet_ExplicitOverride_StillWinsOverItsOwnLargerDefault()
    {
        var sheet = new Sheet();
        sheet.OpenDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, sheet.OpenDuration.TotalMilliseconds);

        sheet.ResetOpenDurationForTest();
        Assert.Equal(ThemeTokens.MotionLargeMs, sheet.OpenDuration.TotalMilliseconds);
    }

    // ── Toast ──
    // Toast is in-tree (IsVisualNode, no popup HWND of its own — Add() propagates it), so a plain
    // owner Window (never shown) is safe here. duration: Zero keeps StartAnim's no-FrameScheduler
    // branch from immediately auto-dismissing (and disposing) the instance before we can read it.

    [Fact]
    public void Toast_Durations_MatchMotionExpressiveTokenAndExitFactor()
    {
        var toast = Toast.Show(NewWindow(), "message", duration: System.TimeSpan.Zero);
        Assert.NotNull(toast);
        Assert.Equal(ThemeTokens.MotionExpressiveMs, Toast.OpenMsForTest);
        Assert.Equal(ThemeTokens.MotionExpressiveMs * ThemeTokens.MotionExitFactor, Toast.CloseMsForTest);
    }

    // Under reduced motion OpenMs/CloseMs clamp to 0, and a scheduler tick can legitimately carry
    // a 0ms delta. Pre-fix, `deltaMs / dur` divided 0/0 -> NaN, and NaN poisons every subsequent
    // comparison (never >= 1f, never <= 0f) so the toast could neither finish opening nor ever
    // auto-dismiss/unregister. The MathF.Max(dur, 1f) guard keeps that first 0ms tick a harmless
    // no-op so later real-delta ticks still drive it to completion.
    [Fact]
    public void Toast_ZeroDeltaTickUnderReducedMotion_DoesNotPoisonProgress_StillSettlesAndUnregisters()
    {
        using var scope = new MotionSettingsScope(false);
        var window = NewWindow();
        // Add() only propagates OwnerWindow to a new child when the parent already looks live
        // (IsVisualNode or a non-null OwnerWindow of its own) — a bare test Window has neither
        // until a real CreateHandle() runs. Self-referencing OwnerWindow here (which CreateHandle
        // does for real) is the only way to get Toast.Show's internal Add()+StartAnim() to actually
        // register with this FrameScheduler instead of falling back to the no-scheduler snap path.
        window.OwnerWindow = window;
        window.SetFrameSchedulerForTest(new FrameScheduler(window));

        int before = Toast.ActiveCountForTest;
        var toast = Toast.Show(window, "message", duration: System.TimeSpan.FromMilliseconds(1));
        Assert.NotNull(toast);

        var fx = (IFrameTickable)toast!;
        fx.OnFrameTick(0f); // the exact repro: dur clamps to 0, delta is 0
        Assert.False(float.IsNaN(toast!.Opacity));

        fx.OnFrameTick(1f); // opens fully and crosses the 1ms auto-dismiss elapsed threshold
        fx.OnFrameTick(1f); // closes fully -> DismissNow unregisters + disposes

        Assert.Equal(before, Toast.ActiveCountForTest);
    }

    // ── NotificationBanner: an inserted-row §7 Unfold, not toast-kin — popover/menu tempo ──
    // NotificationBanner.Show(...) creates a REAL popup HWND (ShowPopup -> CreateHandle) — unsafe
    // under this suite's parallel execution. NewForTest() constructs the bare instance the same way
    // every other headless overlay test in this project avoids the native window.

    [Fact]
    public void NotificationBanner_Durations_MatchMotionOpenTokenAndExitFactor()
    {
        var banner = NotificationBanner.NewForTest();
        Assert.Equal(ThemeTokens.MotionOpenMs, NotificationBanner.OpenMsForTest);
        Assert.Equal(ThemeTokens.MotionOpenMs * ThemeTokens.MotionExitFactor, NotificationBanner.CloseMsForTest);
    }

    private static Darkraise.Win32UI.Controls.Window NewWindow() => new() { Width = 800, Height = 600 };
}
