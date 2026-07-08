namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class InputRouterCaptureTests
{
    public InputRouterCaptureTests() => ThemeManager.Initialize();

    private sealed class GripProbe : Control
    {
        public int Moves;
        public int Clicks;

        public GripProbe() => Focusable = true;

        protected internal override void OnMouseMove(int x, int y)
        {
            // Mirrors DockPaneResizeGrip: drag work only happens while pressed.
            if (IsPressed)
                Moves++;
        }

        protected internal override void OnClick() => Clicks++;
    }

    private static (GripProbe Grip, InputRouter Router) Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var grip = new GripProbe { Width = 8, Height = 100 };
        window.Add(grip);
        grip.IsVisualNode = true;
        grip.ArrangeOverride(new Rectangle(0, 0, 8, 100));
        return (grip, new InputRouter(window));
    }

    [Fact]
    public void CapturedControl_StaysPressed_WhileDraggingOffIt()
    {
        var (grip, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 4, 50);
        Assert.True(grip.IsPressed);
        router.Capture(grip); // what DockPaneResizeGrip.OnMouseDown does to own the drag

        // A resize drag leaves the 8px grip immediately; capture must keep the drag alive.
        router.HandleMouseMove(300, 50);
        Assert.True(grip.IsPressed);
        Assert.Equal(1, grip.Moves);

        router.HandleMouseUp(MouseButton.Left, 300, 50);
        router.ReleaseCapture();
        Assert.False(grip.IsPressed);
        Assert.Equal(0, grip.Clicks); // released off the control — no click
    }

    [Fact]
    public void PressedControl_WithoutCapture_TracksHoverWhileDragging()
    {
        var (grip, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 4, 50);
        Assert.True(grip.IsPressed);

        router.HandleMouseMove(300, 50); // dragged off, no capture — visually un-pressed
        Assert.False(grip.IsPressed);

        router.HandleMouseMove(4, 50); // dragged back — re-pressed
        Assert.True(grip.IsPressed);
    }
}
