namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// T-1.4 (defect B): <see cref="MenuPopup"/>'s teardown guard used to latch forever, and
/// <c>Show</c> restarted the enter animation on a popup that had already been dismissed inside
/// that very call. A right-click inside a Popover produced exactly that: the popover's capture
/// reclaim bounced back as WM_CAPTURECHANGED, the menu dismissed mid-<c>Show</c>, and <c>Show</c>
/// then revived the window with the guard latched — topmost, and deaf to outside clicks, item
/// activation and Esc alike. The router registration compounded it: it happened AFTER the capture
/// call, so the nested close's <c>PopOverlay</c> ran before the matching <c>PushOverlay</c> and the
/// dead menu stayed the window's topmost Esc-dismissal overlay for the life of the process.
///
/// The native capture handoff needs a live HWND and is MANUAL-VERIFY; the state machine around it
/// is driven here through <c>RunShowSequenceForTest</c>, which runs Show's real root sequence in
/// the real order with the WM_CAPTURECHANGED round-trip injected where the real one lands.
/// </summary>
[Collection("ThemeManager")]
public class MenuPopupDismissLatchTests
{
    public MenuPopupDismissLatchTests() => ThemeManager.Initialize();

    private const int VkEscape = 0x1B;

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    private static MenuItem Leaf(string text) => new() { Text = text };

    /// <summary>A root popup wired the way every real caller wires one: <c>onDismiss</c> closes the
    /// chain itself (Menu.CloseDropdown, ContextMenu.Close, TabControl's overflow lambda all do).</summary>
    private static MenuPopup NewRootPopup(Window? owner, out Func<int> dismissals)
    {
        int count = 0;
        MenuPopup? popup = null;
        popup = new MenuPopup(
            [Leaf("A"), Leaf("B")],
            onDismiss: () =>
            {
                count++;
                popup!.CloseAll();
            }
        )
        {
            OwnerWindow = owner,
        };
        dismissals = () => count;
        return popup;
    }

    // ── The latch ──

    [Fact]
    public void Dismiss_IsReentrancySafe_SecondDismissWhileTearingDownIsSwallowed()
    {
        // Characterization: the guard exists for a reason and stays. The defect was that nothing
        // ever cleared it again.
        var popup = NewRootPopup(owner: null, out var dismissals);

        popup.DismissForTest();
        Assert.Equal(1, dismissals());

        popup.DismissForTest();
        Assert.Equal(1, dismissals());
    }

    [Fact]
    public void Show_ClearsTheDismissGuard_SoAReusedPopupIsInteractiveAgain()
    {
        var popup = NewRootPopup(owner: null, out var dismissals);

        popup.DismissForTest();
        Assert.Equal(1, dismissals());

        popup.RunShowSequenceForTest(); // reopened

        popup.DismissForTest();
        Assert.Equal(2, dismissals()); // the one-way guard did not survive the reopen
    }

    // ── Dismissal fired inside Show (the capture round-trip) ──

    [Fact]
    public void DismissDuringShow_TearsDownInsteadOfRestartingTheEnter()
    {
        var popup = NewRootPopup(owner: null, out _);

        bool entered = popup.RunShowSequenceForTest(duringCapture: popup.DismissForTest);

        Assert.False(entered);
    }

    [Fact]
    public void ShowWithNoDismissal_PlaysTheEnter()
    {
        var popup = NewRootPopup(owner: null, out _);

        Assert.True(popup.RunShowSequenceForTest());
    }

    [Fact]
    public void DismissDuringShow_LeavesNoOrphanOnTheRouterEscStack()
    {
        var window = NewWindow();
        var router = Wire(window);
        var popup = NewRootPopup(window, out _);

        popup.RunShowSequenceForTest(duringCapture: popup.DismissForTest);

        Assert.False(router.TopmostOverlayIsMenu); // nothing dead left registered
        Assert.False(router.HandleKeyDown(VkEscape)); // Esc no longer lands on a corpse and vanishes
    }

    [Fact]
    public void ShowThenCloseAll_PopsExactlyWhatItPushed()
    {
        var window = NewWindow();
        var router = Wire(window);
        var popup = NewRootPopup(window, out _);

        popup.RunShowSequenceForTest();
        Assert.True(router.TopmostOverlayIsMenu);

        popup.CloseAll();
        Assert.False(router.TopmostOverlayIsMenu);
    }

    [Fact]
    public void SubPopupTornDownDuringShow_DoesNotStayAttachedToItsParent()
    {
        // OpenSubPopup assigns _subPopup BEFORE calling the sub's Show, so a sub torn down inside that
        // Show would leave the parent routing and hit-testing through a destroyed popup.
        var root = NewRootPopup(owner: null, out _);
        var sub = new MenuPopup([Leaf("X")], onDismiss: null);
        root.AttachSubmenuForTest(sub);
        root.DismissForTest(); // the root chain is tearing down while the sub opens

        Assert.False(sub.RunShowSequenceForTest());
        Assert.Null(root.SubPopupForTest);
    }

    [Fact]
    public void Dispose_OnAPopupThatNeverOpened_IsANoOp()
    {
        // MenuPopup.OnDisposing routes dispose through Teardown so the arbiter unregistration cannot
        // be skipped (Control.Dispose calls OnDisposing then DestroyHandle directly). It guards on
        // there being something to tear down, and a registration only ever exists for a live HWND, so
        // that guard is exactly the right shape — which also means the effect it protects is NOT
        // observable without a real window. This pins only the harmless-when-idle half; the leak
        // itself is MANUAL-VERIFY.
        var popup = NewRootPopup(owner: null, out var dismissals);
        popup.HandleMessage(NativeConstants.WM_SIZE, IntPtr.Zero, (IntPtr)((256L << 16) | 320L));

        popup.Dispose();

        Assert.Equal(1, popup.RenderTargetResizesForTest); // nothing to tear down — nothing reset
        Assert.Equal(0, dismissals());
    }

    [Fact]
    public void EscapeOnAnOpenMenu_DismissesIt_AndTheStackDrains()
    {
        var window = NewWindow();
        var router = Wire(window);
        var popup = NewRootPopup(window, out var dismissals);

        popup.RunShowSequenceForTest();

        Assert.True(router.HandleKeyDown(VkEscape));
        Assert.Equal(1, dismissals());
        Assert.False(router.TopmostOverlayIsMenu);
    }
}
