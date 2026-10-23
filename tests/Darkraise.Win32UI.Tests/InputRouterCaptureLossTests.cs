namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// P0.6. Nothing at the window level cleared <c>InputRouter._capturedControl</c>, and a control
/// disposed mid-drag cannot clear it itself: <c>ContainerControl</c> nulls <c>OwnerWindow</c> before
/// <c>Dispose</c>, and <c>Control</c> resolves the router through <c>OwnerWindow</c>. Every later
/// mouse event then routes to a dead control, because the router routes capture-first.
///
/// <para>A blanket clear is NOT the fix. It would fire on every legitimate release and on every
/// popover capture handoff, half-committing drags that write node positions — and in this format
/// position IS program order. Two owners are therefore not a loss: this window itself (the router
/// captures by calling <c>SetCapture</c> on this handle, which delivers the message straight back)
/// and any live framework popup.</para>
/// </summary>
[Collection("ThemeManager")]
public class InputRouterCaptureLossTests
{
    public InputRouterCaptureLossTests() => ThemeManager.Initialize();

    private sealed class SelfReleasingProbe : Panel
    {
        internal readonly List<string> Calls = [];

        protected internal override void OnMouseDown(MouseButton button, int x, int y) => CaptureMouse();

        protected internal override void OnMouseUp(MouseButton button, int x, int y) => Calls.Add("up");

        protected internal override void OnClick() => Calls.Add("click");
    }

    [Fact]
    public void AControlReleasingItsOwnCaptureMidPress_EndsThePressWithoutAnUpOrAClick()
    {
        // A real window does this already: the native release sends WM_CAPTURECHANGED, which ends the press.
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var probe = new SelfReleasingProbe { Width = 100, Height = 100 };
        probe.OwnerWindow = window;
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 100));

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        probe.ReleaseMouseCapture();
        router.HandleMouseUp(MouseButton.Left, 10, 10);

        Assert.Empty(probe.Calls);
        Assert.False(probe.IsPressed);
        Assert.False(router.GestureInProgress);
    }

    private sealed class DragProbe : Panel
    {
        internal int CaptureLosses;

        protected internal override void OnMouseCaptureLost() => CaptureLosses++;
    }

    private static (Window Window, InputRouter Router, DragProbe Probe) Dragging()
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var probe = new DragProbe { Width = 100, Height = 100 };
        probe.OwnerWindow = window;
        probe.IsVisualNode = true;
        window.Add(probe);

        router.Capture(probe);
        return (window, router, probe);
    }

    [Fact]
    public void CaptureLostToAForeignWindow_ClearsTheCapturedControl()
    {
        // Alt-tab, another application, a foreign drag: nothing the framework tracks.
        var (window, router, probe) = Dragging();
        Assert.Same(probe, router.CapturedControl);

        window.NotifyCaptureChanged(lostTo: (IntPtr)0xBEEF);

        Assert.Null(router.CapturedControl);
        Assert.Equal(1, probe.CaptureLosses);
    }

    [Fact]
    public void CaptureLostToThisWindowItself_KeepsTheDrag()
    {
        // Capture() calls SetCapture(_window.Handle), which delivers WM_CAPTURECHANGED naming this
        // same window. Clearing here would end every drag on the frame it started.
        var (window, router, probe) = Dragging();

        window.NotifyCaptureChanged(lostTo: window.Handle);

        Assert.Same(probe, router.CapturedControl);
        Assert.Equal(0, probe.CaptureLosses);
    }

    [Fact]
    public void CaptureLostToALiveFrameworkPopup_KeepsTheDrag()
    {
        // A popover or menu opening during a drag is a deliberate handoff, not a loss. Registered
        // directly: a real popup HWND cannot be created from a test thread.
        var (window, router, probe) = Dragging();
        var popup = (IntPtr)0x1234;
        PopupCaptureArbiter.Shared.Register(popup);
        try
        {
            window.NotifyCaptureChanged(lostTo: popup);

            Assert.Same(probe, router.CapturedControl);
            Assert.Equal(0, probe.CaptureLosses);
        }
        finally
        {
            PopupCaptureArbiter.Shared.Unregister(popup);
        }
    }

    [Fact]
    public void CaptureLostToAPopupThatHasSinceClosed_IsALoss()
    {
        // Paired positive for the test above: the same handle, no longer registered, is foreign
        // again — so "keeps the drag" is about the registry and not about that particular value.
        var (window, router, probe) = Dragging();
        var popup = (IntPtr)0x1234;

        window.NotifyCaptureChanged(lostTo: popup);

        Assert.Null(router.CapturedControl);
        Assert.Equal(1, probe.CaptureLosses);
    }

    [Fact]
    public void CaptureLostWithNothingCaptured_IsHarmless()
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        window.NotifyCaptureChanged(lostTo: (IntPtr)0xBEEF);

        Assert.Null(router.CapturedControl);
    }
}
