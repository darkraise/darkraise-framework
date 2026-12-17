using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>
/// CanvasControl.Apply is the one place a reduced CanvasInputOutcome reaches the rest of the app. These
/// drive the same internal Handle* twins as <see cref="CanvasInputWiringTests"/>, so a routing defect
/// that only shows up once Apply runs for real — as opposed to one visible from CanvasInputReducerTests,
/// which never touches CanvasControl at all — is caught here.
/// </summary>
public sealed class CanvasToolRoutingTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    [Fact]
    public async Task ADragAtNonUnitZoomReachesTheToolInDocumentCoordinates()
    {
        var tool = new RecordingTool();
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(2.0, new PointD(0, 0)));
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseMove(120, 100);
        canvas.HandleMouseUp(MouseButton.Left, 120, 100);

        Assert.Single(tool.Downs);
        Assert.Single(tool.Moves);
        Assert.Single(tool.Ups);
        // At 2x zoom a 20px screen move is a 10px document move.
        Assert.Equal(10.0, tool.Moves[^1].Document.X - tool.Downs[0].Document.X, 3);
    }

    /// <summary>
    /// The release of a drag interrupted by a lost capture or a lost focus never reaches the canvas. The tool hears the
    /// end of its press anyway, where the pointer was last seen, and nothing after it counts as part of that drag.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnInterruptedDrag_EndsOnceAtTheLastPoint(bool focusLost)
    {
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(new FakeDocumentSurface());
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(0, 0)));
        canvas.ActiveTool = tool;
        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseMove(120, 110);

        if (focusLost)
            canvas.HandleLostFocus();
        else
            canvas.HandleCaptureLost();
        canvas.HandleMouseMove(300, 300);

        var up = Assert.Single(tool.Ups);
        Assert.Equal(PointerButton.Left, up.Button);
        Assert.Equal(new PointD(120, 110), up.Document);
        Assert.Equal(PointerButton.None, tool.Moves[^1].Button);
    }

    [Fact]
    public async Task MiddleDragWithAnActiveTool_StillPans_AndDoesNotReachTheTool()
    {
        var tool = new RecordingTool();
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(100, 100)));
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Middle, 400, 300);
        canvas.HandleMouseMove(430, 320);

        Assert.Equal(70.0, workspace.View.DocumentOrigin.X, 6);
        Assert.Empty(tool.Downs);
        Assert.Empty(tool.Moves);
    }

    [Fact]
    public void WithNoActiveTool_PointerEventsAreIgnoredWithoutError()
    {
        using var canvas = NewCanvas();

        canvas.HandleMouseDown(MouseButton.Left, 10, 10);
        canvas.HandleMouseMove(20, 20);
        canvas.HandleMouseUp(MouseButton.Left, 20, 20);
    }

    [Fact]
    public void RefreshCursor_UsesTheActiveToolsSystemCursor()
    {
        using var canvas = NewCanvas();
        canvas.ActiveTool = new RecordingTool();

        canvas.RefreshCursor();

        Assert.Equal(CursorType.Cross, canvas.Cursor);
    }

    [Fact]
    public void RefreshCursor_PrefersThePanCursorOverTheActiveTool()
    {
        using var canvas = NewCanvas();
        canvas.ActiveTool = new RecordingTool();
        canvas.Input.BeginTemporaryPan();

        canvas.RefreshCursor();

        Assert.Equal(CursorType.Hand, canvas.Cursor);
    }

    [Fact]
    public void RefreshCursor_SetsCustomCursorFromTheActiveTool()
    {
        using var custom = CustomCursor.FromBgra(new byte[4], 1, 1, 0, 0);
        using var canvas = NewCanvas();
        canvas.ActiveTool = new RecordingTool { Cursor = custom };

        canvas.RefreshCursor();

        Assert.Same(custom, canvas.CustomCursor);
    }

    [Fact]
    public void RefreshCursor_ClearsCustomCursor_WhenTheActiveToolHasNone()
    {
        using var custom = CustomCursor.FromBgra(new byte[4], 1, 1, 0, 0);
        using var canvas = NewCanvas();
        canvas.ActiveTool = new RecordingTool { Cursor = custom };
        canvas.RefreshCursor();
        Assert.Same(custom, canvas.CustomCursor); // the premise: a previous tool really did set one

        canvas.ActiveTool = new RecordingTool { Cursor = null };
        canvas.RefreshCursor();

        Assert.Null(canvas.CustomCursor);
    }

    [Fact]
    public async Task ARefusedPress_ReachesNeitherTheDownNorTheMovesNorTheUp()
    {
        var tool = new RecordingTool();
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ActiveTool = tool;
        var asked = new List<ToolId>();
        canvas.RefusePointerDown = id =>
        {
            asked.Add(id);
            return true;
        };

        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseMove(120, 100);
        canvas.HandleMouseUp(MouseButton.Left, 120, 100);

        Assert.Equal([ToolId.Brush], asked);
        Assert.Empty(tool.Downs);
        Assert.Empty(tool.Moves);
        Assert.Empty(tool.Ups);
    }

    [Fact]
    public async Task AfterARefusedPress_TheNextAcceptedPressReachesTheTool()
    {
        var tool = new RecordingTool();
        var surface = new FakeDocumentSurface();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace(surface);
        canvas.Workspace = workspace;
        canvas.ActiveTool = tool;
        bool refuse = true;
        canvas.RefusePointerDown = _ => refuse;
        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseUp(MouseButton.Left, 100, 100);

        refuse = false;
        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseMove(120, 100);
        canvas.HandleMouseUp(MouseButton.Left, 120, 100);

        Assert.Single(tool.Downs);
        Assert.Single(tool.Moves);
        Assert.Single(tool.Ups);
    }

    private static CanvasControl NewCanvas() =>
        new(post: _ => { })
        {
            Width = LogicalWidth,
            Height = LogicalHeight,
            SpaceKeyProbe = () => false,
        };

    private static EditorDocument NewWorkspace(FakeDocumentSurface surface) =>
        new(surface, "photo.jpg", post: action => action());

    [Fact]
    public void AKeyDownReachesTheActiveToolAsAChord()
    {
        var tool = new RecordingTool { Handles = true };
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        // Escape. IToolController.HandleKey was written, tested and had NO production caller at all
        // through v0.5 — BrushToolController's Escape-cancels-a-stroke gesture was unreachable by any
        // keystroke. This is that caller.
        bool handled = canvas.HandleKeyDown(0x1B);

        Assert.True(handled);
        Assert.Equal(0x1B, Assert.Single(tool.Chords).KeyCode);
    }

    [Fact]
    public void AKeyTheToolDeclinesIsNotSwallowed()
    {
        var tool = new RecordingTool { Handles = false };
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        // Returning false is what lets focus routing continue to whatever else wants the key; a canvas
        // that swallowed every key press would take Tab traversal and the menu mnemonics with it.
        Assert.False(canvas.HandleKeyDown(0x41));
        Assert.Single(tool.Chords);
    }

    [Fact]
    public void WithNoToolSelectedTheKeyIsLeftAlone()
    {
        using var canvas = NewCanvas();

        Assert.False(canvas.HandleKeyDown(0x1B));
    }

    // ---- the canvas's own gesture-end repaint guard, exercised with the tool's context Invalidate
    // deliberately absent: what these pin is that the canvas repaints a finished or abandoned overlay
    // itself, whether or not the controller's author remembered to ask. ----

    [Fact]
    public void APointerUpUnderAStillPaintingTool_Repaints_WithoutTheToolAsking()
    {
        // Crop's PaintsOverlay is permanently true while a document is open, so an overlay flip can
        // never mark its gesture end — and the up point can differ from the last painted move (a
        // coalesced or synthetic event), finalizing a rect no move ever painted.
        var tool = new CropToolController(ToolId.Crop, new CropOptionsViewModel());
        tool.Activate(CropContext(new SizeI(400, 300)));
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 50, 40);
        canvas.HandleMouseMove(150, 140);
        int afterMove = canvas.OverlayRepaintCount;
        canvas.HandleMouseUp(MouseButton.Left, 160, 150);

        Assert.Equal(new RectD(50, 40, 110, 110), tool.CropRect);
        Assert.True(canvas.OverlayRepaintCount > afterMove);
    }

    [Fact]
    public void AnOverlayThatClearsOnPointerUp_IsRepaintedAway_WithoutTheToolAsking()
    {
        var tool = new OverlayFlipTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 10, 10);
        canvas.HandleMouseMove(30, 30);
        int afterMove = canvas.OverlayRepaintCount;
        canvas.HandleMouseUp(MouseButton.Left, 30, 30);

        Assert.False(((IToolController)tool).PaintsOverlay);
        Assert.True(canvas.OverlayRepaintCount > afterMove);
    }

    [Fact]
    public void AnOverlayThatClearsOnAClaimedKey_IsRepaintedAway_WithoutTheToolAsking()
    {
        var tool = new OverlayFlipTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;
        canvas.HandleMouseDown(MouseButton.Left, 10, 10);
        int beforeKey = canvas.OverlayRepaintCount;

        canvas.HandleKeyDown(0x1B);

        Assert.False(((IToolController)tool).PaintsOverlay);
        Assert.True(canvas.OverlayRepaintCount > beforeKey);
    }

    [Fact]
    public void ATypedCharacterReachesTheActiveTool()
    {
        // WM_CHAR is the only input path that carries a LAYOUT-RESOLVED character. OnKeyDown carries a
        // virtual-key code, which is a key position: on a French keyboard the key at VK 'A' types "q".
        // A type tool built on key codes would type the wrong letters on every non-US layout.
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        canvas.HandleChar('q');

        Assert.Equal("q", new string([.. tool.Chars]));
    }

    [Fact]
    public void ATypedCharacterWithNoActiveTool_IsDroppedRatherThanThrown()
    {
        using var canvas = NewCanvas();

        canvas.HandleChar('q'); // the welcome view is up and nothing is selected

        Assert.Null(canvas.ActiveTool);
    }

    [Fact]
    public void ControlCharactersAreNotForwardedAsText()
    {
        // Every one of these arrives as a WM_CHAR of its own alongside the key-down a tool already
        // handles through HandleKey: Backspace 0x08, Tab 0x09, Enter 0x0D, Escape 0x1B, Ctrl+V 0x16,
        // and Ctrl+Backspace 0x7F. Forwarding them as text would insert control codes into a text
        // layer on top of whatever the key-down had already done.
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        foreach (char c in "\b\t\r\u001b\u0016\u007f")
            canvas.HandleChar(c);
        canvas.HandleChar(' '); // the boundary: a space IS text

        Assert.Equal(" ", new string([.. tool.Chars]));
    }

    [Fact]
    public void AnActiveGestureTakesTypedCharacters_AheadOfTheActiveTool()
    {
        // Matches HandleKeyDown, which routes through Driver for the same reason: Free Transform is a
        // gesture layered OVER the selected tool, and while it is up the selected tool is not driving.
        var gesture = new RecordingTool();
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;
        canvas.ActiveGesture = gesture;

        canvas.HandleChar('q');

        Assert.Equal("q", new string([.. gesture.Chars]));
        Assert.Empty(tool.Chars);
    }

    [Fact]
    public void EveryToolThatDoesNotWantCharacters_InheritsAHarmlessNoOp()
    {
        // The seam is a default interface method precisely so the other seventeen controllers are
        // untouched by it. This drives the default implementation on a controller that declares nothing.
        IToolController silent = new OverlayFlipTool();

        silent.HandleChar('q');
    }

    [Fact]
    public void AFrameTickReachesTheActiveTool()
    {
        // The type tool's blinking caret rides this. Nothing else in the canvas would deliver it:
        // before v0.12 the tick existed solely for the marching ants and returned early without one.
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        ((IFrameTickable)canvas).OnFrameTick(16f);

        Assert.Equal(16f, Assert.Single(tool.Ticks));
    }

    [Fact]
    public void AToolThatWantsTicksGetsThemEvenWithNoSelectionUp()
    {
        // The gate used to be "are there marching ants", so a caret would have blinked only over a
        // document that happened to also have a selection.
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        canvas.InvalidateOverlay(); // the signal every tool-chrome change already comes through
        ((IFrameTickable)canvas).OnFrameTick(8f);

        Assert.Single(tool.Ticks);
    }

    [Fact]
    public void ADoubleClickReachesTheToolAsAPressCarryingAClickCountOfTwo()
    {
        // CanvasPointerEvent.ClickCount has documented this pass since v0.5 and every canvas
        // press was hardcoded to 1, so no tool could tell a double-click from a single one.
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDoubleClick(MouseButton.Left, 30, 40);

        Assert.Equal(2, Assert.Single(tool.Downs).ClickCount);
    }

    [Fact]
    public void AnOrdinaryPressStillCarriesAClickCountOfOne()
    {
        var tool = new RecordingTool();
        using var canvas = NewCanvas();
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 30, 40);

        Assert.Equal(1, Assert.Single(tool.Downs).ClickCount);
    }

    private static ToolContext CropContext(SizeI canvasSize) =>
        // Invalidate is deliberately omitted: only the canvas's own guard can repaint in these tests.
        new(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => null,
            () => null,
            GetCanvasSize: () => canvasSize
        );

    private sealed class RecordingTool : IToolController
    {
        public List<CanvasPointerEvent> Downs { get; } = [];
        public List<CanvasPointerEvent> Moves { get; } = [];
        public List<CanvasPointerEvent> Ups { get; } = [];
        public List<KeyChord> Chords { get; } = [];
        public List<char> Chars { get; } = [];
        public List<float> Ticks { get; } = [];

        /// <summary>What <see cref="HandleKey"/> returns — i.e. whether this tool claims the key.</summary>
        public bool Handles { get; init; }

        public ToolId Id => ToolId.Brush;
        public CustomCursor? Cursor { get; init; }
        public CursorType SystemCursor => CursorType.Cross;
        public ToolOptionsViewModel? Options => null;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) => Downs.Add(e);

        public void PointerMove(in CanvasPointerEvent e) => Moves.Add(e);

        public void PointerUp(in CanvasPointerEvent e) => Ups.Add(e);

        public bool HandleKey(in KeyChord chord)
        {
            Chords.Add(chord);
            return Handles;
        }

        public void HandleChar(char c) => Chars.Add(c);

        public bool WantsFrameTicks => true;

        public void OnFrameTick(float deltaMs) => Ticks.Add(deltaMs);

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }

    /// <summary>
    /// A marquee-shaped double: the overlay is live from press until release or a claimed Escape, and
    /// it never asks for a repaint itself — the guard tests above prove the canvas no longer needs it
    /// to.
    /// </summary>
    private sealed class OverlayFlipTool : IToolController
    {
        private bool _live;

        public ToolId Id => ToolId.MarqueeRect;
        public CustomCursor? Cursor => null;
        public CursorType SystemCursor => CursorType.Cross;
        public ToolOptionsViewModel? Options => null;
        public bool PaintsOverlay => _live;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) => _live = true;

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) => _live = false;

        public bool HandleKey(in KeyChord chord)
        {
            if (!_live)
                return false;
            _live = false;
            return true;
        }

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }
}
