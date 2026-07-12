namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Task 5.2a (M-29): the §7 overlay duration table. Every surface here resolves its enter/exit
/// durations from the live motion tokens (<c>Tokens.MotionOpenMs</c>/<c>MotionExpressiveMs</c>/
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
        Assert.Equal(Tokens.MotionOpenMs, popover.OpenDurationMsForTest);
    }

    [Fact]
    public void Popover_CloseDuration_MatchesMotionOpenTimesExitFactor()
    {
        var popover = new Popover();
        Assert.Equal(Tokens.MotionOpenMs * Tokens.MotionExitFactor, popover.CloseDurationMsForTest);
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
        Assert.Equal(Tokens.MotionExpressiveMs, dialog.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void ModalDialog_CloseDuration_DefaultsToMotionExpressiveTimesExitFactor()
    {
        var dialog = new ModalDialog();
        Assert.Equal(Tokens.MotionExpressiveMs * Tokens.MotionExitFactor, dialog.CloseDuration.TotalMilliseconds);
    }

    [Fact]
    public void ModalDialog_ExplicitOpenDuration_Wins_ResetRestoresDefault()
    {
        var dialog = new ModalDialog();
        dialog.OpenDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, dialog.OpenDuration.TotalMilliseconds);

        dialog.ResetOpenDurationForTest();
        Assert.Equal(Tokens.MotionExpressiveMs, dialog.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void ModalDialog_ExplicitCloseDuration_Wins_ResetRestoresDefault()
    {
        var dialog = new ModalDialog();
        dialog.CloseDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, dialog.CloseDuration.TotalMilliseconds);

        dialog.ResetCloseDurationForTest();
        Assert.Equal(Tokens.MotionExpressiveMs * Tokens.MotionExitFactor, dialog.CloseDuration.TotalMilliseconds);
    }

    // ── Drawer / Sheet ──

    [Fact]
    public void Drawer_OpenDuration_DefaultsToMotionExpressiveToken()
    {
        var drawer = new Drawer();
        Assert.Equal(Tokens.MotionExpressiveMs, drawer.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void Drawer_CloseDuration_DefaultsToMotionExpressiveTimesExitFactor()
    {
        var drawer = new Drawer();
        Assert.Equal(Tokens.MotionExpressiveMs * Tokens.MotionExitFactor, drawer.CloseDuration.TotalMilliseconds);
    }

    [Fact]
    public void Drawer_ExplicitOpenDuration_Wins_ResetRestoresDefault()
    {
        var drawer = new Drawer();
        drawer.OpenDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, drawer.OpenDuration.TotalMilliseconds);

        drawer.ResetOpenDurationForTest();
        Assert.Equal(Tokens.MotionExpressiveMs, drawer.OpenDuration.TotalMilliseconds);
    }

    [Fact]
    public void Sheet_ReportsLargeTempo_WhileDrawerReportsExpressiveTempo()
    {
        var drawer = new Drawer();
        var sheet = new Sheet();

        Assert.Equal(Tokens.MotionExpressiveMs, drawer.OpenDuration.TotalMilliseconds);
        Assert.Equal(Tokens.MotionExpressiveMs * Tokens.MotionExitFactor, drawer.CloseDuration.TotalMilliseconds);

        Assert.Equal(Tokens.MotionLargeMs, sheet.OpenDuration.TotalMilliseconds);
        Assert.Equal(Tokens.MotionLargeMs * Tokens.MotionExitFactor, sheet.CloseDuration.TotalMilliseconds);
    }

    [Fact]
    public void Sheet_ExplicitOverride_StillWinsOverItsOwnLargerDefault()
    {
        var sheet = new Sheet();
        sheet.OpenDuration = System.TimeSpan.FromMilliseconds(999);
        Assert.Equal(999, sheet.OpenDuration.TotalMilliseconds);

        sheet.ResetOpenDurationForTest();
        Assert.Equal(Tokens.MotionLargeMs, sheet.OpenDuration.TotalMilliseconds);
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
        Assert.Equal(Tokens.MotionExpressiveMs, toast!.OpenMsForTest);
        Assert.Equal(Tokens.MotionExpressiveMs * Tokens.MotionExitFactor, toast.CloseMsForTest);
    }

    // ── NotificationBanner: an inserted-row §7 Unfold, not toast-kin — popover/menu tempo ──
    // NotificationBanner.Show(...) creates a REAL popup HWND (ShowPopup -> CreateHandle) — unsafe
    // under this suite's parallel execution. NewForTest() constructs the bare instance the same way
    // every other headless overlay test in this project avoids the native window.

    [Fact]
    public void NotificationBanner_Durations_MatchMotionOpenTokenAndExitFactor()
    {
        var banner = NotificationBanner.NewForTest();
        Assert.Equal(Tokens.MotionOpenMs, banner.OpenMsForTest);
        Assert.Equal(Tokens.MotionOpenMs * Tokens.MotionExitFactor, banner.CloseMsForTest);
    }

    private static Darkraise.Win32UI.Controls.Window NewWindow() => new() { Width = 800, Height = 600 };
}
