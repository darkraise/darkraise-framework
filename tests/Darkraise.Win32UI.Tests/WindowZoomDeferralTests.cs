namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// A zoom change reaching a window that is in the middle of something: it waits. The node graph
/// drags on the implicit press capture and never calls <c>InputRouter.Capture</c>, so both kinds of
/// capture have to hold the change — a gate watching only the explicit one would never fire for the
/// drag it exists for.
/// </summary>
public class WindowZoomDeferralTests
{
    private static Window ScaledWindow()
    {
        var window = new Window();
        window.SetScalesForTest(monitorScale: 1f, zoom: 1f);
        return window;
    }

    [Fact]
    public void A_press_inside_a_held_gesture_sync_keeps_the_hold()
    {
        // DragSession holds the sync around OnDrop, which can pump a nested loop that delivers a whole click.
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var control = new Panel { Width = 100, Height = 100 };
        window.Add(control);
        control.IsVisualNode = true;
        control.ArrangeOverride(new Rectangle(0, 0, 100, 100));

        router.Capture(control);
        window.RequestZoom(1.44f);
        var prior = router.HoldGestureSync();
        router.ReleaseCapture();
        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.HandleMouseUp(MouseButton.Left, 10, 10);
        var insideTheHold = window.AppliedZoom;
        router.ReleaseGestureSync(prior);

        Assert.Equal(1f, insideTheHold);
        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void Idle_AppliesImmediately()
    {
        var window = ScaledWindow();

        window.RequestZoom(1.44f);

        Assert.Equal(1.44f, window.AppliedZoom);
        Assert.Equal(1.44f, window.DpiScale);
    }

    [Fact]
    public void SameFactor_DoesNothing()
    {
        var window = ScaledWindow();

        window.RequestZoom(1f);

        Assert.Equal(1f, window.AppliedZoom);
        Assert.False(window.ZoomGateForTest.HasPending);
    }

    [Fact]
    public void ExplicitCapture_HoldsUntilReleased()
    {
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var control = new Panel();

        router.Capture(control);
        window.RequestZoom(1.44f);
        Assert.Equal(1f, window.AppliedZoom);
        Assert.True(window.ZoomGateForTest.HasPending);

        router.ReleaseCapture();
        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void PressCapture_HoldsUntilTheButtonComesUp()
    {
        // The node-drag shape: a mouse-down with no explicit Capture still owns the window.
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var control = new Panel { Width = 100, Height = 100 };
        window.Add(control);
        control.IsVisualNode = true;
        control.ArrangeOverride(new Rectangle(0, 0, 100, 100));

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        Assert.True(router.GestureInProgress);

        window.RequestZoom(1.44f);
        Assert.Equal(1f, window.AppliedZoom);

        router.HandleMouseUp(MouseButton.Left, 10, 10);
        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void CaptureLost_AppliesAfterTheControlIsTold()
    {
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var control = new CaptureLossProbe();
        // Explicitly: ContainerControl.Insert propagates OwnerWindow only for a visual-node tree or a
        // window that already has one, and a handle-less Window has neither.
        control.OwnerWindow = window;

        router.Capture(control);
        window.RequestZoom(1.44f);
        router.HandleCaptureLost();

        Assert.Equal(1.44f, window.AppliedZoom);
        // The drag cancels before the tree re-lays out under it.
        Assert.Equal(1f, control.ZoomWhenToldOfLoss);
    }

    [Fact]
    public void SizeMoveLoop_HoldsUntilItExits()
    {
        var window = ScaledWindow();

        window.HandleMessageForTest(NativeConstants.WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
        window.RequestZoom(1.44f);
        Assert.Equal(1f, window.AppliedZoom);

        window.HandleMessageForTest(NativeConstants.WM_EXITSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void MonitorChangeWhilePending_KeepsTheAppliedFactor()
    {
        var window = ScaledWindow();

        window.HandleMessageForTest(NativeConstants.WM_ENTERSIZEMOVE, IntPtr.Zero, IntPtr.Zero);
        window.RequestZoom(1.44f);
        window.AdoptMonitorDpi(144);

        Assert.Equal(1f, window.AppliedZoom);
        Assert.Equal(1.5f, window.DpiScale); // 144/96 x the APPLIED zoom, not the pending one
    }

    [Fact]
    public void APopupStealingTheCaptureMidPress_DoesNotHoldTheChangeForever()
    {
        // Opening a menu on mouse-down hands the capture to the popup, so this router never sees the
        // matching mouse-up and its armed control is left behind.
        var (window, router) = PressedWindow();

        router.NotifyCaptureHandedOff();
        Assert.False(router.GestureInProgress);

        window.RequestZoom(1.44f);
        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void APressWhoseCaptureIsLost_AppliesTheHeldChange()
    {
        var (window, router) = PressedWindow();

        window.RequestZoom(1.44f);
        Assert.Equal(1f, window.AppliedZoom);

        router.HandleCaptureLost();
        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void CaptureReleasedInsideMouseUp_AppliesOnlyAfterTheHandlers()
    {
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        // Releasing the press capture inside HandleMouseUp sends a synchronous WM_CAPTURECHANGED in a
        // real window; with no HWND the only way to reach that path is a handler doing it directly.
        var probe = new ReleasingProbe(router, window) { Width = 100, Height = 100 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 100));

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        window.RequestZoom(1.44f);

        router.HandleMouseUp(MouseButton.Left, 10, 10);

        Assert.Equal(1f, probe.ZoomDuringMouseUp); // not applied under the handler
        Assert.Equal(1.44f, window.AppliedZoom); // applied once it returned
    }

    private static (Window Window, InputRouter Router) PressedWindow()
    {
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var control = new Panel { Width = 100, Height = 100 };
        window.Add(control);
        control.IsVisualNode = true;
        control.ArrangeOverride(new Rectangle(0, 0, 100, 100));

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        Assert.True(router.GestureInProgress);
        return (window, router);
    }

    [Fact]
    public void A_change_held_by_a_drag_never_applies_once_the_window_is_destroyed()
    {
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        router.Capture(new Panel());
        window.RequestZoom(1.44f);

        window.HandleMessageForTest(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.Equal(1f, window.AppliedZoom);
    }

    [Fact]
    public void A_change_held_before_the_window_closed_is_not_applied_after_it_is_shown_again()
    {
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var control = new Panel();
        router.Capture(control);
        window.RequestZoom(1.44f);
        window.HandleMessageForTest(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
        Assert.True(window.ZoomGateForTest.HasPending);

        window.SimulateHandleCreatedForTest();
        router.Capture(control);
        router.ReleaseCapture();

        Assert.False(window.ZoomGateForTest.HasPending);
        Assert.Equal(1f, window.AppliedZoom);
    }

    [Fact]
    public void A_zoom_change_is_applied_again_once_the_window_is_shown_after_a_close()
    {
        var window = ScaledWindow();
        window.HandleMessageForTest(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
        window.RequestZoom(1.44f);
        Assert.Equal(1f, window.AppliedZoom);

        window.SimulateHandleCreatedForTest();
        window.RequestZoom(1.44f);

        Assert.Equal(1.44f, window.AppliedZoom);
    }

    [Fact]
    public void A_throw_while_releasing_the_press_does_not_hold_later_zoom_changes()
    {
        var window = ScaledWindow();
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var probe = new RestyleProbe
        {
            Width = 100,
            Height = 100,
            UsesBoxModel = true,
        };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 100));
        router.HandleMouseDown(MouseButton.Left, 10, 10);
        window.RequestZoom(1.44f);

        probe.ThrowOnRestyle = true;
        Assert.Throws<InvalidOperationException>(() => router.HandleMouseUp(MouseButton.Left, 10, 10));
        probe.ThrowOnRestyle = false;
        router.HandleMouseUp(MouseButton.Left, 10, 10);

        Assert.Equal(1.44f, window.AppliedZoom);
    }

    private sealed class RestyleProbe : Control
    {
        internal bool ThrowOnRestyle { get; set; }

        protected override BoxStyle ComputeBoxStyle() =>
            ThrowOnRestyle ? throw new InvalidOperationException("restyle") : BoxStyle.Default;
    }

    private sealed class CaptureLossProbe : Control
    {
        internal float ZoomWhenToldOfLoss { get; private set; }

        protected internal override void OnMouseCaptureLost() => ZoomWhenToldOfLoss = OwnerWindow?.AppliedZoom ?? -1f;
    }

    // The window is passed in rather than read from OwnerWindow: a handle-less Window does not
    // propagate itself to its children.
    private sealed class ReleasingProbe(InputRouter router, Window window) : Control
    {
        internal float ZoomDuringMouseUp { get; private set; } = -1f;

        protected internal override void OnMouseUp(MouseButton button, int x, int y)
        {
            router.HandleCaptureLost();
            ZoomDuringMouseUp = window.AppliedZoom;
        }
    }
}
