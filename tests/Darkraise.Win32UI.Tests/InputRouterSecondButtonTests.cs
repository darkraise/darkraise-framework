namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class InputRouterSecondButtonTests
{
    public InputRouterSecondButtonTests() => ThemeManager.Initialize();

    private sealed class Probe : Control
    {
        public List<string> Calls { get; } = [];

        protected internal override void OnMouseDown(MouseButton button, int x, int y) => Calls.Add($"down {button}");

        protected internal override void OnMouseUp(MouseButton button, int x, int y) => Calls.Add($"up {button}");

        protected internal override void OnClick() => Calls.Add("click");
    }

    private sealed class RecordingSession : IPointerSession
    {
        public List<string> Calls { get; } = [];

        public void PointerMoved(int windowX, int windowY) { }

        public void PointerReleased(int windowX, int windowY) => Calls.Add("release");

        public void Cancel() => Calls.Add("cancel");

        public void ModifiersChanged() { }

        public Control? DismissForEscape() => null;
    }

    private static (InputRouter Router, Probe Probe) Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var probe = new Probe();
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 100));
        return (router, probe);
    }

    [Fact]
    public void A_second_button_leaves_the_first_buttons_press_armed()
    {
        var (router, probe) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.HandleMouseDown(MouseButton.Right, 10, 10);
        router.HandleMouseUp(MouseButton.Right, 10, 10);
        var pressedAfterRight = probe.IsPressed;
        var gestureAfterRight = router.GestureInProgress;
        router.HandleMouseUp(MouseButton.Left, 10, 10);

        Assert.True(pressedAfterRight);
        Assert.True(gestureAfterRight);
        Assert.Equal(new[] { "down Left", "down Right", "up Right", "up Left", "click" }, probe.Calls);
        Assert.False(probe.IsPressed);
        Assert.False(router.GestureInProgress);
    }

    [Fact]
    public void A_middle_button_during_a_left_press_leaves_the_press_armed()
    {
        var (router, probe) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.HandleMouseDown(MouseButton.Middle, 10, 10);
        router.HandleMouseUp(MouseButton.Middle, 10, 10);

        Assert.Equal(new[] { "down Left", "down Middle", "up Middle" }, probe.Calls);
        Assert.True(probe.IsPressed);
        Assert.True(router.GestureInProgress);
    }

    [Fact]
    public void A_second_buttons_release_goes_to_the_capturing_control()
    {
        var (router, probe) = Arrange();
        var other = new Probe();

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.Capture(other);
        router.HandleMouseUp(MouseButton.Right, 10, 10);

        Assert.Equal(new[] { "down Left" }, probe.Calls);
        Assert.Equal(new[] { "up Right" }, other.Calls);
        Assert.True(router.IsCapturedBy(other));
    }

    [Fact]
    public void A_session_begun_after_a_second_button_ends_on_the_first_buttons_release()
    {
        var (router, _) = Arrange();
        var session = new RecordingSession();

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.HandleMouseDown(MouseButton.Right, 10, 10);
        router.BeginPointerSession(session);
        router.HandleMouseUp(MouseButton.Right, 10, 10);
        var afterRight = session.Calls.ToArray();
        router.HandleMouseUp(MouseButton.Left, 10, 10);

        Assert.Empty(afterRight);
        Assert.Equal(new[] { "release" }, session.Calls);
    }
}
