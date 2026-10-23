namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class InputRouterPointerSessionTests
{
    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkAlt = 0x12;
    private const int VkEscape = 0x1B;
    private const int VkA = 0x41;

    public InputRouterPointerSessionTests() => ThemeManager.Initialize();

    // Records what the router hands it; ends itself on Escape the way a real session does.
    private sealed class FakeSession(InputRouter router) : IPointerSession
    {
        public List<string> Calls { get; } = [];

        public void PointerMoved(int windowX, int windowY) => Calls.Add($"move {windowX},{windowY}");

        public void PointerReleased(int windowX, int windowY) => Calls.Add($"release {windowX},{windowY}");

        public void Cancel() => Calls.Add("cancel");

        public void ModifiersChanged() => Calls.Add("modifiers");

        public Control? DismissForEscape()
        {
            Calls.Add("escape");
            router.EndPointerSession(this);
            return null;
        }
    }

    private sealed class Probe : Control
    {
        public List<string> Calls { get; } = [];

        protected internal override void OnMouseMove(int x, int y) => Calls.Add("move");

        protected internal override void OnMouseUp(MouseButton button, int x, int y) => Calls.Add("up");

        protected internal override void OnClick() => Calls.Add("click");
    }

    private static (Window Window, InputRouter Router, Probe Probe) Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var probe = new Probe();
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 100));
        return (window, router, probe);
    }

    [Fact]
    public void Pointer_input_goes_to_the_session_in_window_coordinates()
    {
        var (_, router, probe) = Arrange();
        var session = new FakeSession(router);
        router.HandleMouseDown(MouseButton.Left, 10, 10);
        probe.CaptureMouse();

        router.BeginPointerSession(session);
        router.HandleMouseMove(50, 60);
        router.HandleMouseMove(500, 400);
        router.HandleMouseUp(MouseButton.Left, 500, 400);

        Assert.Equal(new[] { "move 50,60", "move 500,400", "release 500,400" }, session.Calls);
        Assert.Empty(probe.Calls);
        Assert.False(probe.IsPressed);
        Assert.False(probe.HasMouseCapture);
        Assert.True(router.IsPointerSessionActive);
        Assert.True(router.GestureInProgress);
    }

    [Fact]
    public void Ending_the_session_gives_the_pointer_back()
    {
        var (_, router, probe) = Arrange();
        var session = new FakeSession(router);
        router.BeginPointerSession(session);

        router.EndPointerSession(new FakeSession(router));
        var stillActive = router.IsPointerSessionActive;
        router.EndPointerSession(session);
        router.HandleMouseMove(50, 50);

        Assert.True(stillActive);
        Assert.False(router.IsPointerSessionActive);
        Assert.False(router.GestureInProgress);
        Assert.Equal(new[] { "move" }, probe.Calls);
        Assert.Empty(session.Calls);
    }

    [Fact]
    public void Escape_reaches_the_session_through_the_overlay_stack()
    {
        var (_, router, _) = Arrange();
        var session = new FakeSession(router);
        router.BeginPointerSession(session);

        Assert.True(router.HandleKeyDown(VkEscape));

        Assert.Equal(new[] { "escape" }, session.Calls);
        Assert.False(router.IsPointerSessionActive);
    }

    [Fact]
    public void A_second_button_and_a_lost_capture_cancel()
    {
        var (_, router, probe) = Arrange();
        var session = new FakeSession(router);
        router.BeginPointerSession(session);

        router.HandleMouseDown(MouseButton.Right, 50, 50);
        router.HandleCaptureLost();

        Assert.Equal(new[] { "cancel", "cancel" }, session.Calls);
        Assert.False(probe.IsPressed);
    }

    [Fact]
    public void Modifier_keys_belong_to_the_session_and_other_keys_do_not()
    {
        var (_, router, _) = Arrange();
        var session = new FakeSession(router);
        router.BeginPointerSession(session);

        Assert.True(router.HandleKeyDown(VkControl));
        router.HandleKeyUp(VkControl);
        Assert.True(router.HandleKeyDown(VkShift));
        Assert.True(router.HandleSystemKeyDown(VkAlt, isRepeat: false, ctrlHeld: false));
        Assert.True(router.HandleSystemKeyUp(VkAlt));
        Assert.False(router.HandleKeyDown(VkA));

        Assert.Equal(new[] { "modifiers", "modifiers", "modifiers", "modifiers", "modifiers" }, session.Calls);
        Assert.False(router.IsAltArmedForTest);
    }

    [Fact]
    public void Only_one_session_at_a_time()
    {
        var (_, router, _) = Arrange();
        router.BeginPointerSession(new FakeSession(router));

        Assert.Throws<InvalidOperationException>(() => router.BeginPointerSession(new FakeSession(router)));
    }

    // Ends itself when cancelled or released, as DragSession does.
    private sealed class SelfEndingSession(InputRouter router) : IPointerSession
    {
        public void PointerMoved(int windowX, int windowY) { }

        public void PointerReleased(int windowX, int windowY) => router.EndPointerSession(this);

        public void Cancel() => router.EndPointerSession(this);

        public void ModifiersChanged() { }

        public Control? DismissForEscape()
        {
            router.EndPointerSession(this);
            return null;
        }
    }

    [Fact]
    public void A_session_ended_by_a_lost_capture_does_not_release_the_capture_again()
    {
        var (_, lost, _) = Arrange();
        lost.BeginPointerSession(new SelfEndingSession(lost));
        lost.HandleCaptureLost();

        var (_, released, _) = Arrange();
        released.BeginPointerSession(new SelfEndingSession(released));
        released.HandleMouseUp(MouseButton.Left, 10, 10);

        Assert.False(lost.IsPointerSessionActive);
        Assert.Equal(0, lost.SessionCaptureReleasesForTest);
        Assert.False(released.IsPointerSessionActive);
        Assert.Equal(1, released.SessionCaptureReleasesForTest);
    }
}
