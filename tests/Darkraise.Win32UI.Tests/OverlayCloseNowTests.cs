namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// XP-141: a popup still open when its window is destroyed must go with it, at once. A MenuPopup is an unowned
/// WS_POPUP, so the OS does not take it down with the window, and its leave animation runs on a WM_TIMER that never
/// fires once the last window's WM_DESTROY has ended the message loop. Everything here is HWND-free: the popups are
/// opened through their test seams and closed through <see cref="IDismissibleOverlay.CloseNow"/>.
/// </summary>
[Collection("ThemeManager")]
public class OverlayCloseNowTests
{
    public OverlayCloseNowTests() => ThemeManager.Initialize();

    private const int VkEscape = 0x1B;

    private static Window NewWindow() => new() { Width = 800, Height = 600 };

    private static InputRouter Wire(Window window)
    {
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return router;
    }

    private static MenuItem Leaf(string text) => new() { Text = text };

    /// <summary>Records the order the window closes its overlays in.</summary>
    private sealed class RecordingOverlay(string name, List<string> log) : IDismissibleOverlay
    {
        public Control? DismissForEscape() => null;

        public void CloseNow() => log.Add(name);
    }

    /// <summary>Records whether the window's content was still alive when the window closed this overlay.</summary>
    private sealed class ContentProbeOverlay(Control content, List<string> log) : IDismissibleOverlay
    {
        public Control? DismissForEscape() => null;

        public void CloseNow() => log.Add(content.IsDisposed ? "content disposed" : "content alive");
    }

    // ── MenuPopup ──

    [Fact]
    public void MenuPopup_CloseNow_DisposesTheWholeChain_WithoutDismissingThroughItsHost()
    {
        int dismissals = 0;
        var root = new MenuPopup([Leaf("one")], () => dismissals++);
        var sub = new MenuPopup([Leaf("two")], onDismiss: null);
        var subSub = new MenuPopup([Leaf("three")], onDismiss: null);
        root.AttachSubmenuForTest(sub);
        sub.AttachSubmenuForTest(subSub);

        ((IDismissibleOverlay)root).CloseNow();

        Assert.True(root.IsDisposed);
        Assert.True(sub.IsDisposed);
        Assert.True(subSub.IsDisposed);
        Assert.Null(root.SubPopupForTest);
        Assert.Equal(0, dismissals);
    }

    [Fact]
    public void MenuPopup_CloseNow_LeavesTheRouterBeingDisposedAlone()
    {
        var window = NewWindow();
        var router = Wire(window);
        var root = new MenuPopup([Leaf("one")], onDismiss: null) { OwnerWindow = window };
        root.RunShowSequenceForTest();
        Assert.True(router.TopmostOverlayIsMenu); // precondition: the open chain is on the window's Esc stack

        ((IDismissibleOverlay)root).CloseNow();

        Assert.True(root.IsDisposed);
        Assert.True(router.TopmostOverlayIsMenu); // the window empties its own stack; the popup never reaches into it
    }

    [Fact]
    public void MenuPopup_CloseNow_TearsDownBeforeDisposing_SoAPendingSubmenuDwellIsCancelled()
    {
        var parent = new MenuItem { Text = "More" };
        parent.Children.Add(Leaf("child"));
        var root = new MenuPopup([parent], onDismiss: null);
        root.HoverForTest(0);
        Assert.True(root.IsSubmenuDwellPendingForTest); // precondition: hovering a submenu parent armed the dwell

        ((IDismissibleOverlay)root).CloseNow();

        Assert.True(root.IsDisposed);
        Assert.False(root.IsSubmenuDwellPendingForTest); // Teardown ran: OnDisposing skips it without a live window
    }

    // ── Popover ──

    [Fact]
    public void Popover_CloseNow_ClosesAtOnce_RaisesClosedOnce_AndIsSafeTwice()
    {
        var popover = new Popover { HwndFreeOpenForTest = true };
        int closed = 0;
        popover.Closed += () => closed++;
        popover.MarkOpenForTest();

        ((IDismissibleOverlay)popover).CloseNow();
        ((IDismissibleOverlay)popover).CloseNow();

        Assert.False(popover.IsOpen);
        Assert.Equal(1, closed);
        Assert.Equal(IntPtr.Zero, popover.Handle);
    }

    [Fact]
    public void Popover_CloseNow_TakesItselfOffItsWindowsEscStack()
    {
        var window = NewWindow();
        var router = Wire(window);
        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        var popover = new Popover { Target = trigger };
        int escapesSeen = 0;
        popover.EscapeHandler = () =>
        {
            escapesSeen++;
            return true; // keeps the popover open: this Esc only proves the popover is the stack's top
        };
        popover.MarkOpenForTest();
        Assert.True(router.HandleKeyDown(VkEscape)); // precondition: the open popover is on the window's Esc stack
        Assert.Equal(1, escapesSeen);
        Assert.True(popover.IsOpen);

        ((IDismissibleOverlay)popover).CloseNow();

        Assert.False(popover.IsOpen);
        Assert.False(router.HandleKeyDown(VkEscape)); // nothing left on the stack for Esc to close
        Assert.Equal(1, escapesSeen);
    }

    // ── Window destruction ──

    [Fact]
    public void WindowDestroy_ClosesEveryOpenOverlayAtOnce_NewestFirst_AndEmptiesTheEscStack()
    {
        var window = NewWindow();
        var router = Wire(window);
        var log = new List<string>();
        router.PushOverlay(new RecordingOverlay("oldest", log));

        int dismissals = 0;
        var menu = new MenuPopup([Leaf("one")], () => dismissals++) { OwnerWindow = window };
        var sub = new MenuPopup([Leaf("two")], onDismiss: null);
        menu.RunShowSequenceForTest();
        menu.AttachSubmenuForTest(sub);

        var trigger = new Button();
        trigger.OwnerWindow = window;
        trigger.IsVisualNode = true;
        var popover = new Popover { Target = trigger };
        popover.MarkOpenForTest();

        router.PushOverlay(new RecordingOverlay("newest", log));

        window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(["newest", "oldest"], log);
        Assert.True(menu.IsDisposed);
        Assert.True(sub.IsDisposed);
        Assert.Equal(0, dismissals);
        Assert.False(popover.IsOpen);
        Assert.False(router.HandleKeyDown(VkEscape));
    }

    [Fact]
    public void WindowDestroy_ClosesTheOverlaysBeforeItDisposesItsContent()
    {
        var window = NewWindow();
        var router = Wire(window);
        var content = new Button();
        window.Add(content);
        var log = new List<string>();
        router.PushOverlay(new ContentProbeOverlay(content, log));

        window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(["content alive"], log);
        Assert.True(content.IsDisposed);
    }
}

/// <summary>
/// An overlay's CloseNow runs consumer code inside WM_DESTROY (Popover raises Closed), and WindowClass swallows an
/// exception that escapes the window procedure. A throwing overlay must not skip the rest of the teardown.
/// </summary>
[Collection("MessageLoop")]
public class OverlayCloseNowFaultTests
{
    public OverlayCloseNowFaultTests() => ThemeManager.Initialize();

    private sealed class ThrowingOverlay(string message) : IDismissibleOverlay
    {
        public Control? DismissForEscape() => null;

        public void CloseNow() => throw new InvalidOperationException(message);
    }

    private sealed class RecordingOverlay(List<string> log) : IDismissibleOverlay
    {
        public Control? DismissForEscape() => null;

        public void CloseNow() => log.Add("closed");
    }

    [Fact]
    public void WindowDestroy_ContinuesPastAThrowingOverlay_AndReportsIt()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var content = new Button();
        window.Add(content);
        var log = new List<string>();
        router.PushOverlay(new RecordingOverlay(log));
        router.PushOverlay(new ThrowingOverlay("consumer handler failed"));

        var seen = new List<Exception>();
        EventHandler<DispatchExceptionEventArgs> handler = (_, e) =>
        {
            seen.Add(e.Exception);
            e.Handled = true;
        };
        MessageLoop.UnhandledDispatchException += handler;
        try
        {
            var thrown = Record.Exception(() => window.HandleMessage(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero));

            Assert.Null(thrown);
        }
        finally
        {
            MessageLoop.UnhandledDispatchException -= handler;
        }

        Assert.Equal(["closed"], log);
        Assert.Equal("consumer handler failed", Assert.Single(seen).Message);
        Assert.True(content.IsDisposed);
    }
}
