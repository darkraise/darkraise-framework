namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
// Core has an internal COM IDropTarget for Explorer drops; the drag session's is the public one in Input.
using IDropTarget = Darkraise.Win32UI.Input.IDropTarget;

// Drives a real InputRouter on a window without an HWND, the way the window's message handler does.
[Collection("ThemeManager")]
public class DragSessionTests : IDisposable
{
    private const int VkEscape = 0x1B;

    public DragSessionTests() => ThemeManager.Initialize();

    // Starts a session from its own mouse move once pressed, as a real source does after the drag threshold.
    internal sealed class SourceProbe : Control
    {
        public DragEffects Allowed { get; set; } = DragEffects.Move | DragEffects.Copy;
        public int MouseUps;
        public int Clicks;
        public int CaptureLosses;

        protected internal override void OnMouseMove(int x, int y)
        {
            if (IsPressed && !DragSession.IsActive)
                DragSession.Begin(this, new DragData("test/item", "payload"), Allowed, "item");
        }

        protected internal override void OnMouseUp(MouseButton button, int x, int y) => MouseUps++;

        protected internal override void OnClick() => Clicks++;

        protected internal override void OnMouseCaptureLost() => CaptureLosses++;
    }

    internal class TargetProbe : Control, IDropTarget
    {
        public DragEffects Accept { get; set; } = DragEffects.Move;
        public List<string> Log { get; } = [];

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            Log.Add($"over {position.X},{position.Y} {modifiers}");
            return Accept;
        }

        public void OnDragLeave() => Log.Add("leave");

        public void OnDrop(DragData data, Point position, DragEffects effect) =>
            Log.Add($"drop {position.X},{position.Y} {effect} {data.Payload}");
    }

    internal sealed class ContainerTarget : Panel, IDropTarget
    {
        public List<string> Log { get; } = [];

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            Log.Add($"over {position.X},{position.Y}");
            return DragEffects.Copy;
        }

        public void OnDragLeave() => Log.Add("leave");

        public void OnDrop(DragData data, Point position, DragEffects effect) => Log.Add($"drop {effect}");
    }

    // Window 800x600: source (0,0,100,100), target (200,0,200,200), container (0,300,300,200) holding a plain
    // child at (50,50,100,100) of its own.
    internal sealed class Scene
    {
        public required Window Window { get; init; }
        public required InputRouter Router { get; init; }
        public required SourceProbe Source { get; init; }
        public required TargetProbe Target { get; init; }
        public required ContainerTarget Container { get; init; }
        public required Control Child { get; init; }
        public List<IntPtr> Cursors { get; } = [];
    }

    internal static Scene Arrange()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var source = new SourceProbe();
        var target = new TargetProbe();
        var container = new ContainerTarget();
        var child = new Label { Text = "child" };
        window.Add(source);
        window.Add(target);
        window.Add(container);
        container.Add(child);
        foreach (var control in new Control[] { source, target, container, child })
            control.IsVisualNode = true;
        source.ArrangeOverride(new Rectangle(0, 0, 100, 100));
        target.ArrangeOverride(new Rectangle(200, 0, 200, 200));
        container.ArrangeOverride(new Rectangle(0, 300, 300, 200));
        child.ArrangeOverride(new Rectangle(50, 50, 100, 100));
        var scene = new Scene
        {
            Window = window,
            Router = router,
            Source = source,
            Target = target,
            Container = container,
            Child = child,
        };
        window.SetCursorForTest = scene.Cursors.Add;
        return scene;
    }

    internal static void StartDrag(Scene scene)
    {
        scene.Router.HandleMouseDown(MouseButton.Left, 10, 10);
        scene.Router.HandleMouseMove(30, 30);
        Assert.True(DragSession.IsActive);
    }

    [Fact]
    public void The_session_owns_the_pointer_and_drops_on_release()
    {
        var scene = Arrange();
        StartDrag(scene);

        scene.Router.HandleMouseMove(250, 50);
        scene.Router.HandleMouseUp(MouseButton.Left, 260, 60);

        Assert.False(DragSession.IsActive);
        Assert.Equal(new[] { "over 50,50 None", "over 60,60 None", "drop 60,60 Move payload" }, scene.Target.Log);
        Assert.Equal((0, 0), (scene.Source.MouseUps, scene.Source.Clicks));
        Assert.False(scene.Source.IsPressed);
        Assert.Null(scene.Router.CapturedControl);
        Assert.False(scene.Router.GestureInProgress);
        Assert.False(scene.Router.IsPointerSessionActive);
    }

    [Fact]
    public void A_source_that_took_its_own_capture_loses_it_to_the_session()
    {
        var scene = Arrange();
        scene.Router.HandleMouseDown(MouseButton.Left, 10, 10);
        scene.Source.CaptureMouse();

        scene.Router.HandleMouseMove(30, 30);

        Assert.True(DragSession.IsActive);
        Assert.False(scene.Source.HasMouseCapture);
        Assert.Equal(1, scene.Source.CaptureLosses);
        Assert.True(scene.Router.GestureInProgress);
    }

    [Fact]
    public void Leaving_a_target_tells_it_and_nothing_drops_off_a_target()
    {
        var scene = Arrange();
        StartDrag(scene);
        var noDrop = Window.StockCursorHandle(NativeConstants.IDC_NO);
        var arrow = Window.StockCursorHandle(NativeConstants.IDC_ARROW);

        scene.Router.HandleMouseMove(250, 50);
        var over = scene.Cursors[^1];
        scene.Router.HandleMouseMove(600, 500);
        var off = scene.Cursors[^1];
        scene.Router.HandleMouseUp(MouseButton.Left, 600, 500);

        Assert.Equal(new[] { "over 50,50 None", "leave" }, scene.Target.Log);
        Assert.Equal((arrow, noDrop, arrow), (over, off, scene.Cursors[^1]));
        Assert.False(DragSession.IsActive);
    }

    [Fact]
    public void A_target_that_refuses_hears_leave_instead_of_a_drop()
    {
        var scene = Arrange();
        scene.Target.Accept = DragEffects.None;
        StartDrag(scene);

        scene.Router.HandleMouseMove(250, 50);
        var effect = DragSession.Current!.Effect;
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 50);

        Assert.Equal(DragEffects.None, effect);
        Assert.Equal(new[] { "over 50,50 None", "over 50,50 None", "leave" }, scene.Target.Log);
    }

    [Fact]
    public void The_target_only_gets_effects_the_source_allows()
    {
        var scene = Arrange();
        scene.Source.Allowed = DragEffects.Copy;
        scene.Target.Accept = DragEffects.Move | DragEffects.Link;
        StartDrag(scene);

        scene.Router.HandleMouseMove(250, 50);
        var effect = DragSession.Current!.Effect;
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 50);

        Assert.Equal(DragEffects.None, effect);
        Assert.DoesNotContain(scene.Target.Log, entry => entry.StartsWith("drop", StringComparison.Ordinal));
    }

    [Fact]
    public void Escape_cancels_and_the_release_that_follows_does_nothing()
    {
        var scene = Arrange();
        StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);

        Assert.True(scene.Router.HandleKeyDown(VkEscape));
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 50);

        Assert.False(DragSession.IsActive);
        Assert.Equal(new[] { "over 50,50 None", "leave" }, scene.Target.Log);
        Assert.Equal((0, 0), (scene.Source.MouseUps, scene.Source.Clicks));
    }

    [Fact]
    public void A_second_button_and_a_lost_capture_cancel()
    {
        var scene = Arrange();
        StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);
        scene.Router.HandleMouseDown(MouseButton.Right, 250, 50);
        var activeAfterButton = DragSession.IsActive;
        var logAfterButton = scene.Target.Log.ToList();

        StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);
        scene.Router.HandleCaptureLost();

        Assert.False(activeAfterButton);
        Assert.Equal(new[] { "over 50,50 None", "leave" }, logAfterButton);
        Assert.False(DragSession.IsActive);
        Assert.Equal("leave", scene.Target.Log[^1]);
    }

    [Fact]
    public void A_capture_handed_to_a_popup_ends_the_drag_and_the_release_that_follows_drops_nothing()
    {
        var scene = Arrange();
        StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);

        scene.Router.NotifyCaptureHandedOff();
        scene.Router.HandleMouseUp(MouseButton.Left, 260, 60);

        Assert.False(DragSession.IsActive);
        Assert.False(scene.Router.IsPointerSessionActive);
        Assert.False(scene.Router.GestureInProgress);
        Assert.Equal(new[] { "over 50,50 None", "leave" }, scene.Target.Log);
    }

    [Fact]
    public void Releasing_a_button_other_than_the_one_that_armed_the_drag_neither_drops_nor_ends_it()
    {
        var scene = Arrange();
        scene.Router.HandleMouseDown(MouseButton.Right, 10, 10);
        scene.Router.HandleMouseDown(MouseButton.Left, 10, 10);
        scene.Router.HandleMouseMove(30, 30);
        Assert.True(DragSession.IsActive);
        scene.Router.HandleMouseMove(250, 50);

        scene.Router.HandleMouseUp(MouseButton.Right, 250, 50);
        var stillActive = DragSession.IsActive;
        var logAfterOtherButton = scene.Target.Log.ToList();
        scene.Router.HandleMouseUp(MouseButton.Left, 250, 50);

        Assert.True(stillActive);
        Assert.DoesNotContain(logAfterOtherButton, entry => entry.StartsWith("drop", StringComparison.Ordinal));
        Assert.Equal("drop 50,50 Move payload", scene.Target.Log[^1]);
        Assert.False(DragSession.IsActive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lost_press_does_not_start_a_drag_when_the_pointer_moves_back(bool handedToPopup)
    {
        var scene = Arrange();
        scene.Router.HandleMouseDown(MouseButton.Left, 10, 10);
        Assert.True(scene.Source.IsPressed);

        if (handedToPopup)
            scene.Router.NotifyCaptureHandedOff();
        else
            scene.Router.HandleCaptureLost();
        scene.Router.HandleMouseMove(250, 50);
        scene.Router.HandleMouseMove(30, 30);

        Assert.False(scene.Source.IsPressed);
        Assert.False(DragSession.IsActive);
    }

    [Fact]
    public void A_handed_off_press_keeps_a_control_that_holds_an_explicit_capture_pressed()
    {
        var scene = Arrange();
        var grip = new Panel();
        scene.Window.Add(grip);
        grip.IsVisualNode = true;
        grip.ArrangeOverride(new Rectangle(500, 500, 100, 100));
        scene.Router.HandleMouseDown(MouseButton.Left, 550, 550);
        scene.Router.Capture(grip);

        scene.Router.NotifyCaptureHandedOff();
        scene.Router.HandleMouseMove(250, 50);

        Assert.True(grip.IsPressed);
        Assert.Same(grip, scene.Router.CapturedControl);
    }

    private sealed class ZoomRecordingTarget(Window window) : Control, IDropTarget
    {
        public float ZoomAtDrop = -1f;

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers) => DragEffects.Move;

        public void OnDragLeave() { }

        public void OnDrop(DragData data, Point position, DragEffects effect) => ZoomAtDrop = window.AppliedZoom;
    }

    [Fact]
    public void A_zoom_requested_during_the_drag_waits_until_the_drop_handler_returns()
    {
        var scene = Arrange();
        scene.Window.SetScalesForTest(monitorScale: 1f, zoom: 1f);
        var zoomTarget = new ZoomRecordingTarget(scene.Window);
        scene.Window.Add(zoomTarget);
        zoomTarget.IsVisualNode = true;
        zoomTarget.ArrangeOverride(new Rectangle(500, 0, 100, 100));
        StartDrag(scene);
        scene.Window.RequestZoom(1.44f);
        var heldDuringDrag = scene.Window.AppliedZoom;

        scene.Router.HandleMouseMove(550, 50);
        scene.Router.HandleMouseUp(MouseButton.Left, 550, 50);

        Assert.Equal(1f, heldDuringDrag);
        Assert.Equal(1f, zoomTarget.ZoomAtDrop);
        Assert.Equal(1.44f, scene.Window.AppliedZoom);
    }

    // Cancels the drag from the callback named by the constructor argument. Refusing the drag from OnDragOver is what
    // would turn the cursor into the no-drop one if the session carried on after the cancel.
    private sealed class CancellingTarget(bool inLeave) : Control, IDropTarget
    {
        public List<string> Log { get; } = [];

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            Log.Add("over");
            if (inLeave)
                return DragEffects.Move;
            DragSession.Cancel();
            return DragEffects.None;
        }

        public void OnDragLeave()
        {
            Log.Add("leave");
            if (inLeave)
                DragSession.Cancel();
        }

        public void OnDrop(DragData data, Point position, DragEffects effect) => Log.Add("drop");
    }

    private static CancellingTarget AddCancellingTarget(Scene scene, bool inLeave)
    {
        var target = new CancellingTarget(inLeave);
        scene.Window.Add(target);
        target.IsVisualNode = true;
        target.ArrangeOverride(new Rectangle(500, 300, 100, 100));
        return target;
    }

    [Fact]
    public void A_target_that_cancels_in_its_leave_hears_it_once_and_the_next_target_hears_nothing()
    {
        var scene = Arrange();
        var canceller = AddCancellingTarget(scene, inLeave: true);
        StartDrag(scene);

        scene.Router.HandleMouseMove(550, 350);
        scene.Router.HandleMouseMove(250, 50);

        Assert.False(DragSession.IsActive);
        Assert.Equal(new[] { "over", "leave" }, canceller.Log);
        Assert.Empty(scene.Target.Log);
    }

    [Fact]
    public void A_target_that_cancels_in_its_over_leaves_the_arrow_cursor_and_hears_one_leave()
    {
        var scene = Arrange();
        var canceller = AddCancellingTarget(scene, inLeave: false);
        StartDrag(scene);
        var arrow = Window.StockCursorHandle(NativeConstants.IDC_ARROW);

        scene.Router.HandleMouseMove(550, 350);

        Assert.False(DragSession.IsActive);
        Assert.Equal(new[] { "over", "leave" }, canceller.Log);
        Assert.Equal(arrow, scene.Cursors[^1]);
    }

    [Fact]
    public void Destroying_the_window_mid_drag_ends_the_session()
    {
        var scene = Arrange();
        StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);

        scene.Window.HandleMessageForTest(NativeConstants.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);

        Assert.False(DragSession.IsActive);
        Assert.False(scene.Router.IsPointerSessionActive);
        Assert.False(scene.Router.GestureInProgress);
    }

    [Fact]
    public void A_container_takes_drops_for_a_child_in_its_own_coordinates()
    {
        var scene = Arrange();
        StartDrag(scene);

        scene.Router.HandleMouseMove(100, 400);
        scene.Router.HandleMouseUp(MouseButton.Left, 100, 400);

        Assert.Equal(new[] { "over 100,100", "over 100,100", "drop Copy" }, scene.Container.Log);
    }

    [Fact]
    public void A_disabled_target_is_passed_over()
    {
        var scene = Arrange();
        scene.Target.Enabled = false;
        StartDrag(scene);

        scene.Router.HandleMouseMove(250, 50);

        Assert.Null(DragSession.Current!.Target);
        Assert.Empty(scene.Target.Log);
        DragSession.Cancel();
    }

    [Fact]
    public void Begin_rejects_a_bad_start()
    {
        var scene = Arrange();
        var data = new DragData("test/item", "payload");

        Assert.Throws<ArgumentException>(() => DragSession.Begin(scene.Source, data, DragEffects.None));
        Assert.Throws<InvalidOperationException>(() => DragSession.Begin(new Label(), data, DragEffects.Move));
        DragSession.Begin(scene.Source, data, DragEffects.Move);
        Assert.Throws<InvalidOperationException>(() => DragSession.Begin(scene.Source, data, DragEffects.Move));
        DragSession.Cancel();
        DragSession.Cancel();
        Assert.False(DragSession.IsActive);
    }

    [Fact]
    public void A_drop_handler_can_start_the_next_drag()
    {
        var scene = Arrange();
        var chained = new ChainingTarget(scene.Source);
        scene.Window.Add(chained);
        chained.IsVisualNode = true;
        chained.ArrangeOverride(new Rectangle(500, 0, 100, 100));
        StartDrag(scene);

        scene.Router.HandleMouseMove(550, 50);
        scene.Router.HandleMouseUp(MouseButton.Left, 550, 50);

        Assert.True(DragSession.IsActive);
        DragSession.Cancel();
    }

    private sealed class ChainingTarget(Control source) : TargetProbe, IDropTarget
    {
        void IDropTarget.OnDrop(DragData data, Point position, DragEffects effect) =>
            DragSession.Begin(source, data, DragEffects.Move);
    }

    private sealed class CancellingSource : Control
    {
        protected internal override void OnMouseCaptureLost()
        {
            if (DragSession.IsActive)
                DragSession.Cancel();
        }
    }

    private sealed class HeldSession : IPointerSession
    {
        public void PointerMoved(int windowX, int windowY) { }

        public void PointerReleased(int windowX, int windowY) { }

        public void Cancel() { }

        public void ModifiersChanged() { }

        public Control? DismissForEscape() => null;
    }

    [Fact]
    public void A_capture_lost_handler_that_cancels_the_drag_leaves_no_pointer_session_behind()
    {
        var scene = Arrange();
        var cancelling = new CancellingSource();
        scene.Window.Add(cancelling);
        cancelling.IsVisualNode = true;
        cancelling.ArrangeOverride(new Rectangle(500, 300, 100, 100));
        scene.Router.Capture(cancelling);

        DragSession.Begin(cancelling, new DragData("test/item", "payload"), DragEffects.Move);

        Assert.False(DragSession.IsActive);
        Assert.False(scene.Router.IsPointerSessionActive);
        Assert.False(scene.Router.GestureInProgress);

        StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);
        scene.Router.HandleMouseUp(MouseButton.Left, 260, 60);
        Assert.Equal("drop 60,60 Move payload", scene.Target.Log[^1]);
    }

    [Fact]
    public void A_refused_begin_does_not_leave_the_drag_active()
    {
        var scene = Arrange();
        var held = new HeldSession();
        scene.Router.BeginPointerSession(held);
        try
        {
            Assert.Throws<InvalidOperationException>(() =>
                DragSession.Begin(scene.Source, new DragData("test/item", "payload"), DragEffects.Move)
            );
            Assert.False(DragSession.IsActive);
        }
        finally
        {
            scene.Router.EndPointerSession(held);
        }
    }

    public void Dispose()
    {
        DragSession.Cancel();
        GC.SuppressFinalize(this);
    }
}

// Modifier tests replace the pinned keyboard, so they run apart from everything else.
[Collection("LiveInputState")]
public class DragSessionModifierTests : IDisposable
{
    private const int VkControl = 0x11;
    private const int VkAlt = 0x12;

    public DragSessionModifierTests() => ThemeManager.Initialize();

    [Fact]
    public void Pressing_and_releasing_ctrl_switches_between_copy_and_move_without_moving()
    {
        var scene = DragSessionTests.Arrange();
        scene.Target.Accept = DragEffects.Copy | DragEffects.Move;
        DragSessionTests.StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);
        var before = DragSession.Current!.Effect;

        InputState.KeyDownOverrideForTest = vk => vk == VkControl;
        DragEffects held;
        try
        {
            Assert.True(scene.Router.HandleKeyDown(VkControl));
            held = DragSession.Current!.Effect;
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
        scene.Router.HandleKeyUp(VkControl);
        var released = DragSession.Current!.Effect;

        Assert.Equal((DragEffects.Move, DragEffects.Copy, DragEffects.Move), (before, held, released));
        Assert.Equal(new[] { "over 50,50 None", "over 50,50 Ctrl", "over 50,50 None" }, scene.Target.Log);
    }

    [Fact]
    public void Alt_asks_for_link_and_does_not_reach_the_menu_bar()
    {
        var scene = DragSessionTests.Arrange();
        scene.Source.Allowed = DragEffects.Move | DragEffects.Link;
        scene.Target.Accept = DragEffects.Move | DragEffects.Link;
        DragSessionTests.StartDrag(scene);
        scene.Router.HandleMouseMove(250, 50);

        InputState.KeyDownOverrideForTest = vk => vk == VkAlt;
        try
        {
            Assert.True(scene.Router.HandleSystemKeyDown(VkAlt, isRepeat: false, ctrlHeld: false));
            Assert.Equal(DragEffects.Link, DragSession.Current!.Effect);
            scene.Router.HandleMouseUp(MouseButton.Left, 250, 50);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }

        Assert.Equal("drop 50,50 Link payload", scene.Target.Log[^1]);
        Assert.False(scene.Router.IsAltArmedForTest);
    }

    public void Dispose()
    {
        DragSession.Cancel();
        GC.SuppressFinalize(this);
    }
}
