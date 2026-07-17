namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Stage 3 review F3: WM_MBUTTON now routes to <see cref="InputRouter"/> (Window's WndProc), so a
/// middle-click must reach <c>OnMouseDown</c> — <c>TabControl.CloseOnMiddleClick</c> acts there — WITHOUT
/// arming the press flash, grabbing capture, or stealing keyboard focus. No click ever fires for the
/// middle button (HandleMouseUp gates OnClick to Left), so those would be a visible dead side-effect.
/// </summary>
[Collection("ThemeManager")]
public class MiddleButtonRoutingTests
{
    public MiddleButtonRoutingTests() => ThemeManager.Initialize();

    private sealed class ClickProbe : Control
    {
        public ClickProbe() => Focusable = true;

        public MouseButton? LastMouseDownButton { get; private set; }

        protected internal override void OnMouseDown(MouseButton button, int x, int y)
        {
            LastMouseDownButton = button;
            base.OnMouseDown(button, x, y);
        }
    }

    private static (InputRouter Router, ClickProbe Probe) Wire()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);

        var probe = new ClickProbe { Width = 100, Height = 30 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 30));
        return (router, probe);
    }

    [Fact]
    public void MiddleClick_DispatchesOnMouseDown_ToTheTarget()
    {
        var (router, probe) = Wire();

        router.HandleMouseDown(MouseButton.Middle, 10, 10);

        Assert.Equal(MouseButton.Middle, probe.LastMouseDownButton); // TabControl close-on-middle depends on this
    }

    [Fact]
    public void MiddleClick_DoesNotArmPress_CaptureOrKeyboardFocus()
    {
        var (router, probe) = Wire();

        router.HandleMouseDown(MouseButton.Middle, 10, 10);

        Assert.False(probe.IsPressed);
        Assert.Null(router.FocusedControl);
    }

    [Fact]
    public void LeftClick_StillArmsPressAndFocus()
    {
        // Guard: gating the middle button must not disarm the ordinary left-click press/focus path.
        var (router, probe) = Wire();

        router.HandleMouseDown(MouseButton.Left, 10, 10);

        Assert.True(probe.IsPressed);
        Assert.Same(probe, router.FocusedControl);
    }
}
