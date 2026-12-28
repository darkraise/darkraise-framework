using System.Reflection;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class CanvasControlTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    [EditorFact]
    public async Task AttachingAWorkspace_RequestsAViewportAtTheControlsPhysicalSize()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(4000, 3000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);

        canvas.Workspace = workspace;

        // The wrong number of pixels here is a stretched or cropped photograph, not a crash.
        Assert.Equal(1, surface.CreateFrameSourceCount);
        Assert.Equal(new SizeI(LogicalWidth, LogicalHeight), surface.LastSpec!.Value.OutputPixels);
    }

    [EditorFact]
    public async Task Resizing_RespecsTheExistingFrameSource_WithoutCreatingASecondOne()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var first = surface.Frames!;

        // The hook layout actually uses. OnResize is raised only from WM_SIZE, which a visual-node
        // control under a window never receives, so driving that instead would test nothing.
        canvas.ArrangeOverride(new Rectangle(0, 0, 1024, 768));

        // Identity, not count: swapping the live source for a fresh one leaves the count assertion
        // below satisfied by a canvas that has silently orphaned the source its pump listens to.
        Assert.Same(first, surface.Frames);
        Assert.Same(first, workspace.Frames);
        // Ahead of the size assertion below, which would otherwise report a resize hook that never ran
        // as a nullable dereference rather than as the missing re-spec it is.
        Assert.Equal(1, first.UpdateCount);
        Assert.Equal(new SizeI(1024, 768), first.LastSpec!.Value.OutputPixels);
        Assert.Equal(1, surface.CreateFrameSourceCount);
    }

    [EditorFact]
    public async Task ContentLost_RequestsAFullFrame()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var frames = surface.Frames!;
        Assert.Equal(0, frames.FullFrameCount);

        canvas.OnBitmapContentLost();

        // D28: the framework keeps no CPU shadow copy, so a canvas that does not re-request is
        // permanently blank after a GPU reset.
        Assert.Equal(1, frames.FullFrameCount);
    }

    [EditorFact]
    public async Task FitToWindow_FitsExactlyLessTheMargin_AndCentres()
    {
        var document = new SizeI(4000, 1000);
        var viewport = new SizeI(LogicalWidth, LogicalHeight);
        var surface = new FakeDocumentSurface { CanvasSize = document };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;

        canvas.FitToWindow();

        var expected = ZoomLadder.Fit(document, viewport);
        // Pins the fixture's discriminating power: the width is the tighter axis, so an implementation
        // that fits the wrong axis, or floors to a rung, cannot pass.
        Assert.Equal((viewport.Width - 2 * ZoomLadder.FitMarginPx) / 4000.0, expected, 9);
        Assert.Equal(expected, workspace.View.Scale);
        Assert.Equal(ZoomLadder.CenteredOrigin(document, viewport, expected), workspace.View.DocumentOrigin);
    }

    [EditorFact]
    public async Task DetachingTheWorkspace_DisposesThePump_AndStopsApplyingFrames()
    {
        var posted = new Queue<Action>();
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(posted.Enqueue) { Width = LogicalWidth, Height = LogicalHeight };
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var frames = surface.Frames!;

        var attached = NewPayload();
        frames.Emit(attached);
        Assert.Single(posted); // the pump really is wired, so the detach assertions below mean something
        posted.Dequeue()();
        Assert.Equal(1, attached.DisposeCount);

        canvas.Workspace = null;
        var detached = NewPayload();
        frames.Emit(detached);

        // The payload carries a pooled engine buffer. A canvas still listening after detach uploads
        // from a lease nobody owns any more.
        Assert.Empty(posted);
        Assert.Equal(0, detached.DisposeCount);
    }

    [EditorFact]
    public async Task ZoomTo_SetsTheScale_AndRespecsTheViewport()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(4000, 3000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        var frames = surface.Frames!;
        var specsBefore = frames.UpdateCount;

        canvas.ZoomTo(2.0);

        Assert.Equal(2.0, workspace.View.Scale);
        // The whole point of routing through ApplyView: _framePx is refreshed only by a re-spec, and a
        // zoom that skips it blits a stale source region (CanvasControl.cs, _framePx remarks).
        Assert.Equal(specsBefore + 1, frames.UpdateCount);
    }

    [EditorFact]
    public async Task ZoomTo_AnchorsAtTheCentreOfTheSurface()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(4000, 3000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        // A known starting view so the expected origin is arithmetic rather than a copy of the code.
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        var centre = new PointD(LogicalWidth / 2.0, LogicalHeight / 2.0);
        var documentAtCentreBefore = workspace.View.ScreenToDocument(centre);

        canvas.ZoomTo(2.0);

        // The document pixel under the centre of the surface is the one that must not move: that is
        // what "zoom about the centre" means, and it is the assertion a wrong anchor fails.
        var documentAtCentreAfter = workspace.View.ScreenToDocument(centre);
        Assert.Equal(documentAtCentreBefore.X, documentAtCentreAfter.X, 6);
        Assert.Equal(documentAtCentreBefore.Y, documentAtCentreAfter.Y, 6);
    }

    [EditorFact]
    public async Task ZoomStep_MovesOneLadderRungPerCall()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(4000, 3000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));

        canvas.ZoomStep(1);
        Assert.Equal(1.25, workspace.View.Scale, 6);

        canvas.ZoomStep(-1);
        Assert.Equal(1.0, workspace.View.Scale, 6);
    }

    [EditorFact]
    public async Task ZoomTo_WithNoWorkspace_DoesNothing()
    {
        using var canvas = NewCanvas();

        // Reachable in the running app: the zoom chords are global, so they fire on an empty window
        // before anything has been opened.
        canvas.ZoomTo(2.0);
        canvas.ZoomStep(1);
    }

    [EditorFact]
    public async Task ApplyView_ThatActuallyReSpecs_RaisesViewChanged()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(4000, 3000) };
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        int raised = 0;
        canvas.ViewChanged += (_, _) => raised++;

        canvas.ApplyView(new CanvasViewState(2.0, new PointD(0, 0)));

        // The status bar's zoom readout has no other way to hear about a gesture — without this it
        // keeps showing whatever the last active-document switch fed it.
        Assert.Equal(1, raised);
    }

    [EditorFact]
    public void ApplyView_ThatDeclinesToSpec_DoesNotRaiseViewChanged()
    {
        using var canvas = NewCanvas(); // no workspace: ApplyView's own guard returns before re-speccing
        int raised = 0;
        canvas.ViewChanged += (_, _) => raised++;

        canvas.ApplyView(new CanvasViewState(2.0, new PointD(0, 0)));

        Assert.Equal(0, raised);
    }

    [EditorFact]
    public async Task ApplyView_AtAZeroAreaSurface_DoesNotSpec()
    {
        var surface = new FakeDocumentSurface { CanvasSize = new SizeI(4000, 3000) };
        using var canvas = new CanvasControl(post: _ => { }) { Width = 0, Height = 0 };
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;

        canvas.ApplyView(new CanvasViewState(2.0, new PointD(0, 0)));

        // ToViewportSpec throws on a zero-area surface by contract, so the guard has to be here rather
        // than relying on a caller never being laid out at zero.
        Assert.Null(surface.Frames);
    }

    [EditorFact]
    public async Task PendingPanOffset_BeforeAnyFrameLands_IsZero()
    {
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;

        // Nothing has been rendered, so there is no stale content to shift. Offsetting a bitmap that
        // has never been filled would slide driver garbage across the checkerboard.
        Assert.Equal(new PointD(0, 0), canvas.PendingPanOffset);
    }

    [EditorFact]
    public async Task PendingPanOffset_AfterPanningPastALandedFrame_IsTheScreenDelta()
    {
        var posted = new Queue<Action>();
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(posted.Enqueue) { Width = LogicalWidth, Height = LogicalHeight };
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 50)));

        // A frame lands for the view that was spec'd, which is what promotes it to "rendered".
        surface.Frames!.Emit(NewPayload());
        posted.Dequeue()();

        canvas.ApplyView(new CanvasViewState(1.0, new PointD(90, 30)));

        Assert.Equal(10.0, canvas.PendingPanOffset.X, 9);
        Assert.Equal(20.0, canvas.PendingPanOffset.Y, 9);
    }

    [EditorFact]
    public async Task PendingPanOffset_AfterAZoom_IsZero()
    {
        var posted = new Queue<Action>();
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(posted.Enqueue) { Width = LogicalWidth, Height = LogicalHeight };
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        surface.Frames!.Emit(NewPayload());
        posted.Dequeue()();

        canvas.ApplyView(new CanvasViewState(2.0, new PointD(0, 0)));

        // Translation only, per doc 12: a scale change waits for the frame rather than scaling stale
        // content, which would read as a wrong zoom instead of a frame of latency.
        Assert.Equal(new PointD(0, 0), canvas.PendingPanOffset);
    }

    [EditorFact]
    public async Task PendingPanOffset_ReturnsToZero_WhenTheNextFrameLands()
    {
        var posted = new Queue<Action>();
        var surface = new FakeDocumentSurface();
        using var canvas = new CanvasControl(posted.Enqueue) { Width = LogicalWidth, Height = LogicalHeight };
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 50)));
        surface.Frames!.Emit(NewPayload());
        posted.Dequeue()();
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(90, 50)));
        Assert.Equal(10.0, canvas.PendingPanOffset.X, 9);

        // The engine has caught up. An offset that survived here would double-count the pan and the
        // picture would drift further on every frame.
        surface.Frames.Emit(NewPayload());
        posted.Dequeue()();

        Assert.Equal(new PointD(0, 0), canvas.PendingPanOffset);
    }

    [EditorFact]
    public async Task ReattachingAWorkspaceWhoseSourceAlreadyExists_StillHearsItsFrames()
    {
        var surface = new FakeDocumentSurface();
        // Synchronous post so the pump's drain — and so the payload's disposal — happens inline.
        using var canvas = new CanvasControl(post: action => action()) { Width = LogicalWidth, Height = LogicalHeight };
        await using var workspace = NewWorkspace(surface);
        await using var other = NewWorkspace(new FakeDocumentSurface());

        canvas.Workspace = workspace; // creates the source
        var frames = surface.Frames!;
        List<FakeFramePayload> published = [];
        frames.EmitOnUpdate = () =>
        {
            var payload = NewPayload();
            published.Add(payload);
            return payload;
        };

        // Detaching disposes the pump but leaves the source on the workspace — that is what makes
        // switching back to a tab fast, and it is why the reattach below takes EnsureFrames' UPDATE
        // branch rather than its create branch.
        canvas.Workspace = other;
        canvas.Workspace = workspace;

        // A payload nothing is subscribed to is dropped where ViewportFrameSource.OnFrame's
        // `FrameAvailable?.Invoke` short-circuits, and the engine lease behind it is never returned to
        // the three-slot frame pool. Two unheard switch-backs would retire the viewport for good, with
        // no error anywhere — so the pump has to be subscribed BEFORE the re-spec, not after it.
        Assert.NotEmpty(published);
        Assert.All(published, payload => Assert.Equal(1, payload.DisposeCount));
    }

    [EditorFact]
    public void UploadRegion_ClipsDirtCoalescedFromALargerSupersededFrame_ToThisFramesExtent()
    {
        // The pump unions the dirt of every payload it displaces. On open, a full-viewport frame at the
        // first spec is followed by the fitted spec's smaller one, so the newest payload arrives
        // carrying its predecessor's larger dirt. Refusing that pairing dropped the only full frame
        // the new document would get, and the canvas stayed on its checkerboard.
        var region = CanvasControl.UploadRegion(
            dirty: new RectI(0, 0, 846, 601),
            stride: 423 * 4,
            pixelBytes: 423 * 4 * 301,
            bitmap: new SizeI(846, 601)
        );

        Assert.Equal(new RectI(0, 0, 423, 301), region);
    }

    [EditorFact]
    public void UploadRegion_KeepsDirtThatLiesInsideTheFrame()
    {
        var region = CanvasControl.UploadRegion(
            dirty: new RectI(10, 20, 30, 40),
            stride: 100 * 4,
            pixelBytes: 100 * 4 * 80,
            bitmap: new SizeI(100, 80)
        );

        Assert.Equal(new RectI(10, 20, 30, 40), region);
    }

    [EditorFact]
    public void UploadRegion_RefusesAFrameWiderThanTheBitmap()
    {
        var region = CanvasControl.UploadRegion(
            dirty: new RectI(0, 0, 200, 10),
            stride: 200 * 4,
            pixelBytes: 200 * 4 * 10,
            bitmap: new SizeI(100, 80)
        );

        Assert.Null(region);
    }

    [EditorFact]
    public void UploadRegion_RefusesAFrameTallerThanTheBitmap()
    {
        var region = CanvasControl.UploadRegion(
            dirty: new RectI(0, 0, 100, 90),
            stride: 100 * 4,
            pixelBytes: 100 * 4 * 90,
            bitmap: new SizeI(100, 80)
        );

        Assert.Null(region);
    }

    [EditorFact]
    public void UploadRegion_RefusesDirtEntirelyOutsideTheFrame()
    {
        var region = CanvasControl.UploadRegion(
            dirty: new RectI(0, 50, 10, 10),
            stride: 100 * 4,
            pixelBytes: 100 * 4 * 40,
            bitmap: new SizeI(100, 80)
        );

        Assert.Null(region);
    }

    [EditorFact]
    public void The_canvas_is_typed_into_so_a_press_activates_a_no_activate_window()
    {
        using var canvas = NewCanvas();

        Assert.True(canvas.TakesTextInputForTest);
    }

    [EditorFact]
    public void Tab_TogglesThePanels_OnlyWhileSomethingListens()
    {
        using var canvas = NewCanvas();
        int toggles = 0;

        Assert.False(canvas.WantsTabKeyForTest);
        Assert.False(canvas.HandleKeyDown(CanvasControl.TabKeyCode));

        canvas.TogglePanels = () => toggles++;

        Assert.True(canvas.WantsTabKeyForTest);
        Assert.False(canvas.WantsShiftTabKeyForTest); // Shift+Tab still moves focus off the canvas
        Assert.True(canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.Equal(1, toggles);
    }

    /// <summary>A real <c>InputRouter</c> over a window with no HWND, scoped to <paramref name="first"/> and
    /// <paramref name="second"/>, as Win32UI's <c>WantsShiftTabKeyTests.Scope</c> builds one. The router and its seams are
    /// internal to Win32UI, so they are reached by reflection.</summary>
    private static (Window Window, Func<bool, bool> Tab, Func<Control?> Focused) RouterOver(Control first, Control second)
    {
        var window = new Window { Width = 800, Height = 600 };
        var routerType = typeof(Window).Assembly.GetType("Darkraise.Win32UI.Core.InputRouter", throwOnError: true)!;
        var router = Activator.CreateInstance(routerType, window)!;
        typeof(Window)
            .GetMethod("SetInputRouterForTest", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, [router]);
        var scope = new ContainerControl();
        typeof(Control).GetProperty("OwnerWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scope, window);
        typeof(Control).GetProperty("IsVisualNode", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scope, true);
        scope.Add(first);
        scope.Add(second);
        routerType.GetMethod("PushFocusScope")!.Invoke(router, [scope, null]);
        var handleTab = routerType.GetMethod("HandleTabKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var focused = routerType.GetProperty("FocusedControl")!;
        return (window, shift => (bool)handleTab.Invoke(router, [false, shift])!, () => (Control?)focused.GetValue(router));
    }

    [EditorFact]
    public void TheRouter_HandsPlainTabToTheCanvas_AndShiftTabToTraversal()
    {
        using var canvas = NewCanvas();
        int toggles = 0;
        canvas.TogglePanels = () => toggles++;
        var other = new Button();
        var (window, tab, focused) = RouterOver(canvas, other);
        using var _ = window;
        Assert.Same(canvas, focused());

        Assert.True(tab(false));
        Assert.Equal(1, toggles);
        Assert.Same(canvas, focused());
        // A real keyboard releases Tab before the next press; without it the one-toggle-per-press latch swallows it.
        canvas.HandleKeyUp(CanvasControl.TabKeyCode);

        Assert.True(tab(true));
        Assert.Equal(1, toggles);
        Assert.Same(other, focused());
    }

    [EditorFact]
    public void HoldingTab_TogglesThePanelsOnce_UntilItIsReleased()
    {
        using var canvas = NewCanvas();
        int toggles = 0;
        canvas.TogglePanels = () => toggles++;

        Assert.True(canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.True(canvas.HandleKeyDown(CanvasControl.TabKeyCode)); // auto-repeat, still swallowed
        Assert.True(canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.Equal(1, toggles);

        canvas.HandleKeyUp(CanvasControl.TabKeyCode);
        Assert.True(canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.Equal(2, toggles);
    }

    [EditorFact]
    public void FocusLeavingWithTabHeld_DoesNotEatTheNextPress()
    {
        using var canvas = NewCanvas();
        int toggles = 0;
        canvas.TogglePanels = () => toggles++;
        canvas.HandleKeyDown(CanvasControl.TabKeyCode);

        canvas.HandleLostFocus();
        canvas.HandleGotFocus();
        canvas.HandleKeyDown(CanvasControl.TabKeyCode);

        Assert.Equal(2, toggles);
    }

    [EditorTheory]
    [InlineData(KeyModifiers.Ctrl)]
    [InlineData(KeyModifiers.Alt)]
    [InlineData(KeyModifiers.Shift)]
    public void Tab_WithAModifierHeld_IsNotAPanelToggle(KeyModifiers held)
    {
        using var canvas = NewCanvas();
        int toggles = 0;
        canvas.TogglePanels = () => toggles++;
        canvas.ModifierProbe = () => held;

        Assert.False(canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.Equal(0, toggles);
    }

    [EditorFact]
    public void Tab_StaysWithAToolThatIsTakingText()
    {
        using var canvas = NewCanvas();
        int toggles = 0;
        canvas.TogglePanels = () => toggles++;
        var tool = new TypingTool();
        canvas.ActiveTool = tool;

        Assert.False(canvas.WantsTabKeyForTest);
        Assert.False(canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.Equal(0, toggles);
        Assert.Equal([CanvasControl.TabKeyCode], tool.Keys.Select(k => k.KeyCode));
    }

    [EditorFact]
    public async Task InTheWorkspace_TabOnTheCanvas_HidesAndRestoresThePanels()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.True(workspace.Canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.True(workspace.PanelsHidden);
        Assert.False(workspace.Panels.Pane.Visible);
        workspace.Canvas.HandleKeyUp(CanvasControl.TabKeyCode);

        Assert.True(workspace.Canvas.HandleKeyDown(CanvasControl.TabKeyCode));
        Assert.False(workspace.PanelsHidden);
        Assert.True(workspace.Panels.Pane.Visible);
    }

    [EditorFact]
    public async Task InTheWorkspace_TabIsNotAShortcut()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        Assert.False(workspace.TryHandleKey(KeyChord.Parse("Tab")));
        Assert.DoesNotContain(workspace.Shortcuts.Effective, e => e.Binding.Command == CommandId.TogglePanels);
        Assert.Equal("", workspace.Status.Message);
    }

    /// <summary>A tool in a text session: it takes typed characters and declines every key it is offered.</summary>
    private sealed class TypingTool : IToolController
    {
        public List<KeyChord> Keys { get; } = [];

        public ToolId Id => ToolId.Type;
        public CustomCursor? Cursor => null;
        public CursorType SystemCursor => CursorType.IBeam;
        public ToolOptionsViewModel? Options => null;
        public bool ConsumesTypedCharacters => true;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) { }

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) { }

        public bool HandleKey(in KeyChord chord)
        {
            Keys.Add(chord);
            return false;
        }

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }

    private static CanvasControl NewCanvas() => new(post: _ => { }) { Width = LogicalWidth, Height = LogicalHeight };

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());

    private static FakeFramePayload NewPayload() => new(new byte[4], 4, new RectI(0, 0, 1, 1));
}
