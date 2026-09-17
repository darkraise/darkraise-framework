namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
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

    private sealed class CaptureLossProbe : Control
    {
        internal float ZoomWhenToldOfLoss { get; private set; }

        protected internal override void OnMouseCaptureLost() => ZoomWhenToldOfLoss = OwnerWindow?.AppliedZoom ?? -1f;
    }
}
