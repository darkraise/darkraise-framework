namespace Darkraise.Tests.Win32UI;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Xunit;

/// <summary>
/// T-1.4 (defect A): cross-popup capture arbitration. The framework has two popup families that both
/// take the native mouse capture for light-dismiss — the Popover family and MenuPopup chains — and both
/// used to reclaim capture from anything they did not recognise as their OWN kind. A ContextMenu opened
/// over a live Popover therefore read as a foreign capture thief: the popover took capture straight
/// back, the menu read THAT as "capture lost" and dismissed itself mid-open, and the user was left with
/// an orphaned, topmost, undismissable menu window.
///
/// <see cref="PopupCaptureArbiter.ShouldReclaim(IntPtr, IReadOnlyList{IntPtr}, IntPtr)"/> is the pure
/// decision extracted from that handler so the policy is pinned without a live HWND (the
/// <c>DialogModalHost.ClassifyKeyDown</c> precedent). The registry half is an instance, so these tests
/// never touch the process-wide <see cref="PopupCaptureArbiter.Shared"/> that the real windows use.
/// </summary>
public class PopupCaptureArbiterTests
{
    private static IntPtr H(int n) => (IntPtr)n;

    // ── The pure policy ──

    [Fact]
    public void ShouldReclaim_CaptureWentToAForeignWindow_Reclaims()
    {
        // Alt-tab, another app, a plain control's drag capture: nothing the framework tracks, so the
        // popup takes capture back and keeps light-dismissing.
        Assert.True(PopupCaptureArbiter.ShouldReclaim(H(99), [H(10)], myHandle: H(10)));
    }

    [Fact]
    public void ShouldReclaim_NoLivePopupsAtAll_Reclaims()
    {
        Assert.True(PopupCaptureArbiter.ShouldReclaim(H(99), [], myHandle: H(10)));
    }

    [Fact]
    public void ShouldReclaim_CaptureReleasedToNothing_Reclaims()
    {
        // lParam == NULL is "capture dropped on the floor" — retake it, or the popup silently stops
        // hearing outside clicks for the rest of its life.
        Assert.True(PopupCaptureArbiter.ShouldReclaim(IntPtr.Zero, [H(10)], myHandle: H(10)));
    }

    [Fact]
    public void ShouldReclaim_CaptureWentToMyself_DoesNotReclaim()
    {
        // Guards the SetCapture → WM_CAPTURECHANGED → SetCapture self-loop.
        Assert.False(PopupCaptureArbiter.ShouldReclaim(H(10), [H(10)], myHandle: H(10)));
    }

    [Fact]
    public void ShouldReclaim_CaptureWentToAPopupOpenedAboveMe_StandsDown()
    {
        // THE user-reported case: a ContextMenu (or a stacked child popover) opened from a control
        // hosted inside this popup. Registered after me, so it is on top; it owns the capture now.
        Assert.False(PopupCaptureArbiter.ShouldReclaim(H(20), [H(10), H(20)], myHandle: H(10)));
    }

    [Fact]
    public void ShouldReclaim_CaptureWentToAPopupBelowMe_StandsDown()
    {
        // Deliberately NOT order-sensitive: the failure mode being fixed is a capture war between two
        // framework popups, and reclaiming from a lower one starts exactly that war from the other
        // side. Ordering is load-bearing for the handback (see Topmost), not for this decision.
        Assert.False(PopupCaptureArbiter.ShouldReclaim(H(10), [H(10), H(20)], myHandle: H(20)));
    }

    [Fact]
    public void ShouldReclaim_IAmNotRegisteredButAFrameworkPopupTookCapture_StandsDown()
    {
        Assert.False(PopupCaptureArbiter.ShouldReclaim(H(20), [H(20)], myHandle: H(10)));
    }

    // ── The registry ──

    [Fact]
    public void Register_IsIdempotentAndKeepsOpenOrder()
    {
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(H(10));
        arbiter.Register(H(20));
        arbiter.Register(H(10)); // a popover resuming from its leave animation re-registers

        Assert.Equal([H(10), H(20)], arbiter.LivePopups);
    }

    [Fact]
    public void Register_IgnoresTheNullHandle()
    {
        // Popovers driven through the HWND-free test seam have Handle == 0; a registered zero would
        // later be handed the capture as a "survivor".
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(IntPtr.Zero);

        Assert.Empty(arbiter.LivePopups);
        Assert.Equal(IntPtr.Zero, arbiter.Topmost);
    }

    [Fact]
    public void Topmost_IsTheMostRecentlyRegisteredSurvivor()
    {
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(H(10));
        arbiter.Register(H(20));

        Assert.Equal(H(20), arbiter.Topmost);

        // A menu closing over a popover: the popover below must be handed the capture back, or its
        // own light-dismiss is dead for the rest of its life.
        arbiter.Unregister(H(20));
        Assert.Equal(H(10), arbiter.Topmost);

        arbiter.Unregister(H(10));
        Assert.Equal(IntPtr.Zero, arbiter.Topmost);
    }

    [Fact]
    public void Unregister_UnknownHandle_IsANoOp()
    {
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(H(10));
        arbiter.Unregister(H(99));

        Assert.Equal([H(10)], arbiter.LivePopups);
    }

    [Fact]
    public void ShouldReclaim_InstanceOverload_ReadsTheLiveRegistry()
    {
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(H(10));
        arbiter.Register(H(20));

        Assert.False(arbiter.ShouldReclaim(H(20), myHandle: H(10)));

        arbiter.Unregister(H(20)); // the menu closed — a later thief is foreign again
        Assert.True(arbiter.ShouldReclaim(H(20), myHandle: H(10)));
    }

    // ── The third state: the whole application was deactivated ──
    //
    // The two states could not tell "another framework popup took capture" from "the whole app went
    // away". Alt-tab delivers WM_CAPTURECHANGED with lParam == 0, the arbiter said reclaim, the
    // background SetCapture never took, and the popup stayed on screen: topmost, unowned,
    // WS_EX_NOACTIVATE, unclickable and unescapable.

    private sealed class FakePopup : IDismissibleOverlay
    {
        internal int Dismissals;

        public Control? DismissForEscape()
        {
            Dismissals++;
            return null;
        }
    }

    [Fact]
    public void AppDeactivated_DoesNotReclaimCapture()
    {
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(H(10));
        Assert.True(arbiter.ShouldReclaim(IntPtr.Zero, myHandle: H(10)));

        arbiter.NotifyAppActivationChanged(active: false);
        Assert.False(arbiter.ShouldReclaim(IntPtr.Zero, myHandle: H(10)));
    }

    [Fact]
    public void AppDeactivated_DismissesEveryLivePopup_NewestFirst()
    {
        var arbiter = new PopupCaptureArbiter();
        var first = new FakePopup();
        var second = new FakePopup();
        arbiter.Register(H(10), first);
        arbiter.Register(H(20), second);

        arbiter.NotifyAppActivationChanged(active: false);

        Assert.Equal(1, first.Dismissals);
        Assert.Equal(1, second.Dismissals);
    }

    [Fact]
    public void AppReactivated_ReclaimsAgain()
    {
        // The latch must lift, or the first popup opened after coming back never light-dismisses.
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(H(10));
        arbiter.NotifyAppActivationChanged(active: false);
        arbiter.NotifyAppActivationChanged(active: true);

        Assert.True(arbiter.ShouldReclaim(IntPtr.Zero, myHandle: H(10)));
    }

    [Fact]
    public void AppDeactivated_HandoffToAnotherFrameworkPopupStillStandsDown()
    {
        // The behaviour the arbiter was built for must survive: a live popup handing capture to
        // another live popup is NOT a reclaim, deactivated or not.
        var arbiter = new PopupCaptureArbiter();
        arbiter.Register(H(10));
        arbiter.Register(H(20));
        Assert.False(arbiter.ShouldReclaim(H(20), myHandle: H(10)));
    }

    [Fact]
    public void AppActivationIsIdempotent_ASecondDeactivationDismissesNothingNew()
    {
        // WM_ACTIVATEAPP(FALSE) can arrive more than once; a popup registered after the first must
        // not be dismissed twice, and the already-dismissed must not be re-dismissed.
        var arbiter = new PopupCaptureArbiter();
        var popup = new FakePopup();
        arbiter.Register(H(10), popup);

        arbiter.NotifyAppActivationChanged(active: false);
        arbiter.NotifyAppActivationChanged(active: false);

        Assert.Equal(1, popup.Dismissals);
    }
}
