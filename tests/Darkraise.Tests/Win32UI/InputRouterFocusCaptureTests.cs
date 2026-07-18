namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class InputRouterFocusCaptureTests
{
    public InputRouterFocusCaptureTests() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        public int Moves;
        public int Ups;

        public Probe() => Focusable = true;

        protected internal override void OnMouseMove(int x, int y) => Moves++;

        protected internal override void OnMouseUp(MouseButton b, int x, int y) => Ups++;
    }

    // Wires the probe's real InputRouter onto the Window itself (via the SetInputRouterForTest
    // seam used across this suite) instead of a detached InputRouter — so calls through the
    // Control/Window wrappers (CaptureMouse/HasMouseCapture/FocusedControl) resolve through the
    // same router the assertions inspect, with no HWND realized.
    private static (Probe Probe, Window Window, InputRouter Router) Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var probe = new Probe { Width = 20, Height = 20 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 20, 20));
        return (probe, window, router);
    }

    [Fact]
    public void IsCapturedBy_TrueOnlyForCapturingControl()
    {
        var (probe, _, router) = Arrange();
        Assert.False(router.IsCapturedBy(probe));
        router.Capture(probe);
        Assert.True(router.IsCapturedBy(probe));
        router.ReleaseCapture();
        Assert.False(router.IsCapturedBy(probe));
    }

    [Fact]
    public void CapturedControl_ReceivesMoveAndUp_OutsideBounds()
    {
        var (probe, _, router) = Arrange();
        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.Capture(probe);

        router.HandleMouseMove(500, 500); // far outside the 20x20 probe
        router.HandleMouseUp(MouseButton.Left, 500, 500);

        Assert.Equal(1, probe.Moves);
        Assert.Equal(1, probe.Ups);
    }

    [Fact]
    public void FocusedControl_TracksFocusAndReturnsNullWhenNone()
    {
        var (probe, _, router) = Arrange();
        Assert.Null(router.FocusedControl);
        router.FocusedControl = probe;
        Assert.Same(probe, router.FocusedControl);
        router.FocusedControl = null;
        Assert.Null(router.FocusedControl);
    }

    // ── Wrapper-level coverage (FX-02): Control.CaptureMouse/ReleaseMouseCapture/HasMouseCapture
    // and Window.FocusedControl, exercised through the real objects rather than a detached router.

    [Fact]
    public void CaptureMouse_SetsHasMouseCapture_ThroughWindowsRealRouter()
    {
        var (probe, _, router) = Arrange();
        Assert.False(probe.HasMouseCapture);

        probe.CaptureMouse();

        Assert.True(probe.HasMouseCapture);
        Assert.True(router.IsCapturedBy(probe)); // same router the wrapper resolved to

        probe.ReleaseMouseCapture();

        Assert.False(probe.HasMouseCapture);
        Assert.False(router.IsCapturedBy(probe));
    }

    [Fact]
    public void Window_FocusedControl_MirrorsRealRouterFocus_AndNullWhenNone()
    {
        var (probe, window, router) = Arrange();
        Assert.Null(window.FocusedControl);

        router.SetFocus(probe);

        Assert.Same(probe, window.FocusedControl);

        router.SetFocus(null);

        Assert.Null(window.FocusedControl);
    }
}
