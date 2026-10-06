using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// The framework input hooks CanvasControl overrides. An override of a protected internal member may
/// only narrow to protected across an assembly boundary (CS0507), so each hook forwards to an internal
/// Handle* twin, and those — visible here through Darkfoto.App's InternalsVisibleTo — are what these
/// tests drive. The on-screen half, that the framework really routes to the hooks, is
/// Darkfoto.GuiVerify's job.
/// </summary>
public sealed class CanvasInputWiringTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    [Fact]
    public async Task MiddleDrag_PansTheView()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 100)));

        canvas.HandleMouseDown(MouseButton.Middle, 400, 300);
        canvas.HandleMouseMove(430, 320);

        // Dragging the content right moves the origin left: the picture follows the cursor.
        Assert.Equal(70.0, workspace.View.DocumentOrigin.X, 6);
        Assert.Equal(80.0, workspace.View.DocumentOrigin.Y, 6);
    }

    [Fact]
    public async Task MiddleDrag_RespecsTheViewportOnEveryMove()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var frames = surface.Frames!;
        var before = frames.UpdateCount;

        canvas.HandleMouseDown(MouseButton.Middle, 400, 300);
        canvas.HandleMouseMove(430, 320);

        // The pan changes the visible document rectangle, so the engine has to be told. A move that
        // only assigned the view would leave the picture frozen until something else re-spec'd.
        Assert.Equal(before + 1, frames.UpdateCount);
    }

    [Fact]
    public async Task LeftDrag_DoesNotPan()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 100)));

        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(430, 320);

        // Left-drag belongs to the active tool, which does not exist until v0.5 (D37). It must not
        // silently become a second pan gesture that later has to be taken away.
        Assert.Equal(100.0, workspace.View.DocumentOrigin.X, 6);
    }

    [Fact]
    public async Task SpaceDrag_PansWithTheLeftButton()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 100)));

        canvas.SpaceKeyProbe = () => true;
        canvas.HandleMouseDown(MouseButton.Left, 400, 300);
        canvas.HandleMouseMove(430, 300);

        Assert.Equal(70.0, workspace.View.DocumentOrigin.X, 6);
    }

    [Fact]
    public void SpaceKeyUp_EndsTheTemporaryPanLatch()
    {
        using var canvas = NewCanvas();
        canvas.Input.BeginTemporaryPan();
        Assert.True(canvas.Input.SpaceHeld);

        canvas.HandleKeyUp(CanvasControl.SpaceKeyCode);

        Assert.False(canvas.Input.SpaceHeld);
    }

    [Fact]
    public void LosingFocus_DropsEveryLatch()
    {
        using var canvas = NewCanvas();
        // Keeps the Space latch genuinely open through the mouse-down below: SyncInput reconciles it
        // against the probe on every event, and the default false probe would close it before
        // HandleLostFocus ever runs, leaving the SpaceHeld assertion proving nothing.
        canvas.SpaceKeyProbe = () => true;
        canvas.Input.BeginTemporaryPan();
        canvas.HandleMouseDown(MouseButton.Middle, 10, 10);
        Assert.True(canvas.Input.IsPanning);

        // Focus moving to another control in this window mid-drag delivers neither the mouse-up nor
        // the key-up. Without this the anchor survives and every later hover move pans with no button
        // held. (Alt-tab is a different case entirely: it never raises this hook, which is why the
        // Space latch is re-derived from the keyboard instead of being remembered.)
        canvas.HandleLostFocus();

        Assert.False(canvas.Input.IsPanning);
        Assert.False(canvas.Input.SpaceHeld);
    }

    [Fact]
    public async Task Wheel_WithoutCtrl_ScrollsVertically()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 200)));

        var wheel = new MouseWheelEventArgs(
            Delta: 120,
            Horizontal: false,
            Modifiers: KeyModifiers.None,
            X: 400,
            Y: 300
        );
        Assert.True(canvas.HandleMouseWheel(in wheel));

        // One notch is CanvasInputReducer.ScrollPhysicalPixelsPerNotch of travel; a positive delta is
        // a scroll up, which moves the view towards the top of the document.
        Assert.Equal(80.0, workspace.View.DocumentOrigin.Y, 6);
    }

    [Fact]
    public async Task CtrlWheel_ZoomsAboutTheCursor_InControlLocalCoordinates()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        // The canvas sits below a menu bar in the real window, exactly as this Y offset models.
        canvas.ArrangeOverride(new Rectangle(0, 40, LogicalWidth, LogicalHeight));
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));

        // Window-client coordinates, which is what Window.HandleRetainedMouseWheel delivers — unlike
        // OnMouseDown/Move/Up, which InputRouter converts to control-local first. Conflating the two
        // anchors the zoom off by the menu bar's height.
        var wheel = new MouseWheelEventArgs(
            Delta: 120,
            Horizontal: false,
            Modifiers: KeyModifiers.Ctrl,
            X: 400,
            Y: 340
        );
        var localCursor = new PointD(400, 300);
        var documentUnderCursorBefore = workspace.View.ScreenToDocument(localCursor);

        Assert.True(canvas.HandleMouseWheel(in wheel));

        Assert.Equal(1.25, workspace.View.Scale, 6);
        var documentUnderCursorAfter = workspace.View.ScreenToDocument(localCursor);
        Assert.Equal(documentUnderCursorBefore.X, documentUnderCursorAfter.X, 6);
        Assert.Equal(documentUnderCursorBefore.Y, documentUnderCursorAfter.Y, 6);
    }

    [Fact]
    public void Wheel_WithNoWorkspace_IsNotHandled()
    {
        using var canvas = NewCanvas();

        var wheel = new MouseWheelEventArgs(120, false, KeyModifiers.None, 400, 300);

        // Returning true would swallow the wheel from whatever else might scroll, for a canvas that
        // has nothing to scroll.
        Assert.False(canvas.HandleMouseWheel(in wheel));
    }

    [Fact]
    public void MouseLeave_TellsTheActiveToolThePointerLeft()
    {
        using var canvas = NewCanvas();
        var tool = new RecordingLeaveTool();
        canvas.ActiveTool = tool;

        canvas.HandleMouseLeave();

        Assert.Equal(1, tool.LeaveCount);
    }

    [Fact]
    public void MouseLeave_WithNoActiveTool_DoesNotThrow()
    {
        using var canvas = NewCanvas();

        var thrown = Record.Exception(() => canvas.HandleMouseLeave());

        Assert.Null(thrown);
    }

    [Fact]
    public void ToolsWithNoOverlay_DefaultToNotPaintingOne()
    {
        // The gate Apply and HandleMouseLeave both read before invalidating on a hover change — a tool
        // that never overrides it (Move, Hand, Zoom, and this recording double) must not opt a canvas
        // with no overlay to draw into repainting on every motion event. Cast to the interface: a
        // default interface member is reachable only through an interface-typed reference, not through
        // the implementing class's own surface.
        IToolController tool = new RecordingLeaveTool();
        Assert.False(tool.PaintsOverlay);
    }

    [Fact]
    public void Cursor_ShowsTheHand_WhileSpaceIsHeld()
    {
        using var canvas = NewCanvas();
        Assert.Equal(CursorType.Arrow, canvas.Cursor);

        canvas.Input.BeginTemporaryPan();
        canvas.RefreshCursor();
        Assert.Equal(CursorType.Hand, canvas.Cursor);

        canvas.Input.EndTemporaryPan();
        canvas.RefreshCursor();
        Assert.Equal(CursorType.Arrow, canvas.Cursor);
    }

    [Fact]
    public void TheCanvasIsFocusable()
    {
        using var canvas = NewCanvas();

        // Tab traversal and initial focus both read this flag (FocusManager.GetFocusableControls skips
        // a non-Focusable control outright); it plays no part in how the canvas actually takes focus at
        // runtime, since TakeFocus calls Window.SetFocus directly rather than going through the
        // framework's click-to-focus gate.
        Assert.True(canvas.Focusable);
    }

    [Fact]
    public void ReconcilingTheLatch_ClosesItWhenSpaceIsNoLongerHeld()
    {
        using var canvas = NewCanvas();
        canvas.SpaceKeyProbe = () => false;
        canvas.Input.BeginTemporaryPan();

        // Alt-tab with Space held sends the key-up to another application: OnKeyUp never arrives, and
        // window deactivation raises no focus-loss hook either. Only re-deriving the latch closes it.
        canvas.HandleMouseMove(10, 10);

        Assert.False(canvas.Input.SpaceHeld);
    }

    [Fact]
    public void ReconcilingTheLatch_OpensItWhenSpaceIsHeld()
    {
        using var canvas = NewCanvas();

        canvas.ReconcileTemporaryPan(spaceDown: true);

        Assert.True(canvas.Input.SpaceHeld);
    }

    [Fact]
    public void Cursor_ShowsTheHand_WhileAPanIsInFlight()
    {
        using var canvas = NewCanvas();

        canvas.HandleMouseDown(MouseButton.Middle, 400, 300);
        Assert.Equal(CursorType.Hand, canvas.Cursor);

        canvas.HandleMouseUp(MouseButton.Middle, 400, 300);
        Assert.Equal(CursorType.Arrow, canvas.Cursor);
    }

    private static CanvasControl NewCanvas() =>
        new(post: _ => { })
        {
            Width = LogicalWidth,
            Height = LogicalHeight,
            // No real keyboard in a headless test, and the reducer's Space latch is re-derived from one.
            SpaceKeyProbe = () => false,
        };

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());

    private sealed class RecordingLeaveTool : IToolController
    {
        public int LeaveCount { get; private set; }

        public ToolId Id => ToolId.Brush;
        public CustomCursor? Cursor => null;
        public CursorType SystemCursor => CursorType.Cross;
        public ToolOptionsViewModel? Options => null;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) { }

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) { }

        public void PointerLeave() => LeaveCount++;

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }
}
