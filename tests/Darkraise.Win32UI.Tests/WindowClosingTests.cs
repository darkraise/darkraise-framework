namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

/// <summary>
/// <see cref="Window.Closing"/> — the veto point the native close gestures (caption X, Alt+F4, the
/// taskbar) reach. Those arrive as WM_CLOSE and nothing else, so these drive <c>HandleMessage</c>
/// directly on a never-Shown window, exactly as WindowFrameEventsTests and WindowMotionSettingsTests
/// do; the suite's ban is on creating a real HWND, not on calling the message handler.
///
/// <para>What "the window survived" is measured by: the WM_CLOSE arm drops the window's ambient
/// subscriptions before tearing down, so <see cref="ThemeManager.TokensChangedHandlerCount"/> falling
/// back to its baseline is the observable signature of a teardown having run, and staying up is the
/// signature of one having been vetoed. <see cref="Window.Show"/> is what normally takes those
/// subscriptions, so a seam stands in for it here.</para>
/// </summary>
[Collection("ThemeManager")]
public class WindowClosingTests
{
    public WindowClosingTests() => ThemeManager.Initialize();

    private static IntPtr SendClose(Window window) => window.HandleMessage(NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    private static void FlipTheme() =>
        ThemeManager.SetTheme(ThemeManager.Theme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);

    /// <summary>A window in the subscribed state Show() would have left it in, plus the baseline to
    /// compare against. Callers must drive an un-vetoed close before returning, or the static event
    /// keeps a handler for a window nobody will ever close again.</summary>
    private static (Window Window, int Baseline) SubscribedWindow()
    {
        int baseline = ThemeManager.TokensChangedHandlerCount;
        var window = new Window();
        window.SubscribeToAmbientChangesForTest();
        Assert.Equal(baseline + 1, ThemeManager.TokensChangedHandlerCount);
        return (window, baseline);
    }

    // ── WM_CLOSE: the native gestures ──

    [Fact]
    public void WM_CLOSE_WithNoHandler_TearsDownExactlyAsBefore()
    {
        var (window, baseline) = SubscribedWindow();

        Assert.Equal(IntPtr.Zero, SendClose(window));

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void WM_CLOSE_WithAHandlerThatDoesNotCancel_TearsDown()
    {
        var (window, baseline) = SubscribedWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        Assert.Equal(IntPtr.Zero, SendClose(window));

        Assert.Equal(1, raised);
        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void WM_CLOSE_WithAHandlerThatCancels_LeavesTheWindowAlive()
    {
        var (window, baseline) = SubscribedWindow();
        bool veto = true;
        window.Closing += args => args.Cancel = veto;

        try
        {
            Assert.Equal(IntPtr.Zero, SendClose(window));

            // Still subscribed: nothing was torn down, so this is a live window and not a husk.
            Assert.Equal(baseline + 1, ThemeManager.TokensChangedHandlerCount);
        }
        finally
        {
            veto = false;
            SendClose(window);
        }

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void AVetoedWindow_StillRestylesOnAThemeChange()
    {
        // Pins the ordering inside the WM_CLOSE arm: the veto is consulted BEFORE the ambient
        // unsubscribes. Raise it after them and the window stays open but never restyles again —
        // deaf to theme and motion for the rest of its life, with nothing else to notice.
        var (window, baseline) = SubscribedWindow();
        bool veto = true;
        window.Closing += args => args.Cancel = veto;

        try
        {
            SendClose(window);

            int pushes = window.CornerPreferencePushCountForTest;
            FlipTheme();

            Assert.Equal(pushes + 1, window.CornerPreferencePushCountForTest);
        }
        finally
        {
            veto = false;
            SendClose(window);
            ThemeManager.Initialize();
        }

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void Close_LeavesTheWindowRestyling_UntilItsWmCloseArrives()
    {
        // Close() only POSTS WM_CLOSE; the window stays live and visible until that message is
        // dispatched. Dropping the ambient subscriptions inside Close() — which is where they used
        // to live — made the window deaf to theme and motion for that whole interval, and made a
        // Close() on a window with no HWND deafen it permanently for no close at all.
        var (window, baseline) = SubscribedWindow();

        try
        {
            window.Close();

            int pushes = window.CornerPreferencePushCountForTest;
            FlipTheme();

            Assert.Equal(pushes + 1, window.CornerPreferencePushCountForTest);
        }
        finally
        {
            SendClose(window);
            ThemeManager.Initialize();
        }

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void AThrowingHandler_IsTreatedAsAVeto()
    {
        // Same spec choice as TabControl.RequestCloseTab: a bug in consumer code must not become a
        // silent discard of the user's work.
        var (window, baseline) = SubscribedWindow();
        bool veto = true;
        window.Closing += _ =>
        {
            if (veto)
                throw new InvalidOperationException("handler bug");
        };

        try
        {
            Assert.Equal(IntPtr.Zero, SendClose(window));

            Assert.Equal(baseline + 1, ThemeManager.TokensChangedHandlerCount);
        }
        finally
        {
            veto = false;
            SendClose(window);
        }

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    // ── RequestClose: the programmatic gesture ──

    [Fact]
    public void RequestClose_ReportsFalse_AndKeepsTheWindow_WhenVetoed()
    {
        var (window, baseline) = SubscribedWindow();
        bool veto = true;
        window.Closing += args => args.Cancel = veto;

        try
        {
            Assert.False(window.RequestClose());

            Assert.Equal(baseline + 1, ThemeManager.TokensChangedHandlerCount);
        }
        finally
        {
            veto = false;
            SendClose(window);
        }

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void RequestClose_ReportsTrue_AndDoesNotAskTwice_WhenApproved()
    {
        var (window, baseline) = SubscribedWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        Assert.True(window.RequestClose());
        Assert.Equal(1, raised);

        // The approval is carried to the WM_CLOSE that RequestClose posts, so the same close is not
        // put to the handler a second time. (No HWND here, so that WM_CLOSE is delivered by hand.)
        Assert.Equal(IntPtr.Zero, SendClose(window));

        Assert.Equal(1, raised);
        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void AnApprovalThatNeverReachedAWmClose_DoesNotLeakIntoTheNextClose()
    {
        // Close()/RequestClose() on a window with no HWND approve a close that no WM_CLOSE will ever
        // consume. Realizing the window afterwards has to clear that, or the first X the user clicks
        // skips the gate entirely.
        var (window, baseline) = SubscribedWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        Assert.True(window.RequestClose());
        Assert.Equal(1, raised);

        window.SimulateHandleCreatedForTest();

        Assert.Equal(IntPtr.Zero, SendClose(window));

        Assert.Equal(2, raised);
        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    [Fact]
    public void Close_ClosesWithoutAsking()
    {
        // Close() is the unconditional close, the pair to RequestClose() exactly as
        // TabControl.RemoveTabAt is to RequestCloseTab. Every existing caller in the framework —
        // dialogs dismissing themselves, hosts closing their popups — depends on it staying that way.
        var (window, baseline) = SubscribedWindow();
        int raised = 0;
        window.Closing += _ => raised++;

        window.Close();
        SendClose(window);

        Assert.Equal(0, raised);
        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }

    // ── WM_DESTROY alone: the owner cascade ──

    [Fact]
    public void WM_DESTROY_WithoutWM_CLOSE_DropsEveryThemeSubscription()
    {
        // An owner's destruction destroys its owned windows (a tool window owned by another) with
        // WM_DESTROY alone, so DestroyHandle — which drops the subscription CreateHandle took — never
        // runs for them, and the static event would keep the whole owned window graph alive.
        int baseline = ThemeManager.TokensChangedHandlerCount;
        var window = new WindowDialog { IsModal = false };
        window.SubscribeToAmbientChangesForTest();
        window.SubscribeHandleThemeForTest();
        Assert.Equal(baseline + 2, ThemeManager.TokensChangedHandlerCount);

        window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(baseline, ThemeManager.TokensChangedHandlerCount);
    }
}
