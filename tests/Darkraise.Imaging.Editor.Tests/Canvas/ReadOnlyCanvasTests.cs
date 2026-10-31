using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

public sealed class ReadOnlyCanvasTests
{
    private const string Reason = "Game files are read-only. Copy into mod to edit.";

    private sealed class ProbeTool(ToolId id, bool worksOnReadOnly) : IToolController
    {
        public List<CanvasPointerEvent> Downs { get; } = [];
        public List<CanvasPointerEvent> Moves { get; } = [];
        public List<CanvasPointerEvent> Ups { get; } = [];
        public List<KeyChord> Chords { get; } = [];
        public List<char> Chars { get; } = [];

        public ToolId Id => id;
        public CustomCursor? Cursor => null;
        public CursorType SystemCursor => CursorType.Cross;
        public ToolOptionsViewModel? Options => null;
        public bool WorksOnReadOnlyDocument => worksOnReadOnly;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) => Downs.Add(e);

        public void PointerMove(in CanvasPointerEvent e) => Moves.Add(e);

        public void PointerUp(in CanvasPointerEvent e) => Ups.Add(e);

        public bool HandleKey(in KeyChord chord)
        {
            Chords.Add(chord);
            return true;
        }

        public void HandleChar(char c) => Chars.Add(c);

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }

    private static CanvasControl NewCanvas() =>
        new(post: _ => { })
        {
            Width = 800,
            Height = 600,
            SpaceKeyProbe = () => false,
            ApplyCursorNowForTest = () => { },
        };

    private static EditorDocument NewWorkspace() => new(new FakeDocumentSurface(), "hat.tex", post: action => action());

    [Fact]
    public async Task APaintingToolPress_IsRefused_AndTheReasonIsReported()
    {
        var tool = new ProbeTool(ToolId.Brush, worksOnReadOnly: false);
        var reports = new List<string>();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace();
        workspace.ReadOnlyReason = Reason;
        canvas.Workspace = workspace;
        canvas.ActiveTool = tool;
        canvas.ReportRefusal = reports.Add;

        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseMove(120, 100);
        canvas.HandleMouseUp(MouseButton.Left, 120, 100);

        Assert.Empty(tool.Downs);
        Assert.Empty(tool.Moves);
        Assert.Empty(tool.Ups);
        Assert.Equal([Reason], reports);
    }

    [Fact]
    public async Task AToolThatOnlyViews_StillTakesItsPress()
    {
        var tool = new ProbeTool(ToolId.Hand, worksOnReadOnly: true);
        var reports = new List<string>();
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace();
        workspace.ReadOnlyReason = Reason;
        canvas.Workspace = workspace;
        canvas.ActiveTool = tool;
        canvas.ReportRefusal = reports.Add;

        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseUp(MouseButton.Left, 100, 100);

        Assert.Single(tool.Downs);
        Assert.Single(tool.Ups);
        Assert.Empty(reports);
    }

    [Fact]
    public async Task APressOnAWritableDocument_ReachesAnyTool()
    {
        var tool = new ProbeTool(ToolId.Brush, worksOnReadOnly: false);
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace();
        canvas.Workspace = workspace;
        canvas.ActiveTool = tool;

        canvas.HandleMouseDown(MouseButton.Left, 100, 100);
        canvas.HandleMouseUp(MouseButton.Left, 100, 100);

        Assert.Single(tool.Downs);
    }

    [Fact]
    public async Task TheCursorIsNotAllowedForARefusedTool_AndFollowsTheReason()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace();
        canvas.Workspace = workspace;
        canvas.ActiveTool = new ProbeTool(ToolId.Brush, worksOnReadOnly: false);
        canvas.RefreshCursor();
        Assert.Equal(CursorType.Cross, canvas.Cursor);

        workspace.ReadOnlyReason = Reason;
        Assert.Equal(CursorType.No, canvas.Cursor);

        workspace.ReadOnlyReason = null;
        Assert.Equal(CursorType.Cross, canvas.Cursor);
    }

    [Fact]
    public async Task AViewingToolKeepsItsOwnCursor_OnAReadOnlyDocument()
    {
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace();
        workspace.ReadOnlyReason = Reason;
        canvas.Workspace = workspace;
        canvas.ActiveTool = new ProbeTool(ToolId.Hand, worksOnReadOnly: true);

        canvas.RefreshCursor();

        Assert.Equal(CursorType.Cross, canvas.Cursor);
    }

    [Fact]
    public async Task KeysAndTypedCharacters_DoNotReachARefusedTool()
    {
        var refused = new ProbeTool(ToolId.Brush, worksOnReadOnly: false);
        using var canvas = NewCanvas();
        await using var workspace = NewWorkspace();
        workspace.ReadOnlyReason = Reason;
        canvas.Workspace = workspace;
        canvas.ActiveTool = refused;

        bool handled = canvas.HandleKeyDown(0x41);
        canvas.HandleChar('a');

        Assert.False(handled);
        Assert.Empty(refused.Chords);
        Assert.Empty(refused.Chars);

        var viewing = new ProbeTool(ToolId.Hand, worksOnReadOnly: true);
        canvas.ActiveTool = viewing;
        Assert.True(canvas.HandleKeyDown(0x41));
        Assert.Single(viewing.Chords);
    }

    [Fact]
    public void TheViewingControllersOptIn_AndAnEditingOneDoesNot()
    {
        Assert.True(((IToolController)new HandToolController()).WorksOnReadOnlyDocument);
        Assert.True(((IToolController)new ZoomToolController()).WorksOnReadOnlyDocument);
        Assert.True(((IToolController)new EyedropperToolController()).WorksOnReadOnlyDocument);
        Assert.False(((IToolController)new CropToolController(ToolId.Crop, new CropOptionsViewModel())).WorksOnReadOnlyDocument);
    }

    [Fact]
    public async Task EditorDocument_RaisesPropertyChangedOncePerChange_AndReadsBack()
    {
        await using var workspace = NewWorkspace();
        var raised = new List<string?>();
        workspace.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        Assert.Null(workspace.ReadOnlyReason);

        workspace.ReadOnlyReason = Reason;
        workspace.ReadOnlyReason = Reason;
        workspace.ReadOnlyReason = null;

        Assert.Equal(2, raised.Count(n => n == nameof(EditorDocument.ReadOnlyReason)));
        Assert.Null(workspace.ReadOnlyReason);
    }
}
