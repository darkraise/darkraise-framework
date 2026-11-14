using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §7.7: the canvas draws a tool's readout beside the cursor and keeps it current.</summary>
public sealed class CanvasReadoutPaintTests
{
    private const int LogicalWidth = 800;
    private const int LogicalHeight = 600;

    [EditorFact]
    public void AReadoutIsPaintedAfterThePointerHasMoved()
    {
        using var canvas = NewCanvas();
        var tool = new ReadoutTool { Readout = CanvasReadout.ForSize(120, 80, LengthUnits.Pixels) };
        canvas.ActiveTool = tool;

        canvas.HandleMouseMove(100, 80);
        var ctx = new RecordingDrawingContext();
        PaintForeground(canvas, ctx);

        Assert.Contains(ctx.Texts, t => t.Value == "120 px");
        Assert.Contains(ctx.Texts, t => t.Value == "80 px");
        // Beside the cursor, never under it: every row starts past the plate's gap from the pointer.
        Assert.All(ctx.Texts, t => Assert.True(t.X >= 100 + ReadoutPlate.CursorGap));
    }

    [EditorFact]
    public void NoPlateIsPaintedWhileTheToolHasNothingToSay()
    {
        using var canvas = NewCanvas();
        canvas.ActiveTool = new ReadoutTool();

        canvas.HandleMouseMove(100, 80);
        var ctx = new RecordingDrawingContext();
        PaintForeground(canvas, ctx);

        Assert.Empty(ctx.Texts);
    }

    [EditorFact]
    public void NoPlateIsPaintedOnceThePointerHasLeft()
    {
        using var canvas = NewCanvas();
        canvas.ActiveTool = new ReadoutTool { Readout = CanvasReadout.ForSize(120, 80, LengthUnits.Pixels) };
        canvas.HandleMouseMove(100, 80);

        canvas.HandleMouseLeave();
        var ctx = new RecordingDrawingContext();
        PaintForeground(canvas, ctx);

        Assert.Empty(ctx.Texts);
    }

    [EditorFact]
    public void AMoveRepaints_WhenTheToolHasAReadoutButNoOverlay()
    {
        using var canvas = NewCanvas();
        var tool = new ReadoutTool { Readout = CanvasReadout.ForOffset(4, 2, LengthUnits.Pixels) };
        canvas.ActiveTool = tool;
        int before = canvas.OverlayRepaintCount;

        canvas.HandleMouseMove(100, 80);

        Assert.Equal(before + 1, canvas.OverlayRepaintCount);
    }

    [EditorFact]
    public void AMoveStillDoesNotRepaint_ForAToolWithNeitherOverlayNorReadout()
    {
        using var canvas = NewCanvas();
        canvas.ActiveTool = new ReadoutTool();
        int before = canvas.OverlayRepaintCount;

        canvas.HandleMouseMove(100, 80);

        Assert.Equal(before, canvas.OverlayRepaintCount);
    }

    [EditorFact]
    public void AReadoutThatEndsWithTheGestureIsRepaintedAway()
    {
        using var canvas = NewCanvas();
        var tool = new ReadoutTool { ClearReadoutOnUp = true, Readout = CanvasReadout.ForOffset(4, 2, LengthUnits.Pixels) };
        canvas.ActiveTool = tool;
        canvas.HandleMouseDown(MouseButton.Left, 100, 80);
        int before = canvas.OverlayRepaintCount;

        canvas.HandleMouseUp(MouseButton.Left, 100, 80);

        Assert.Null(tool.Readout);
        Assert.True(canvas.OverlayRepaintCount > before);
    }

    [EditorFact]
    public void LeavingRepaints_WhenTheToolHasAReadoutButNoOverlay()
    {
        using var canvas = NewCanvas();
        canvas.ActiveTool = new ReadoutTool { Readout = CanvasReadout.ForOffset(4, 2, LengthUnits.Pixels) };
        canvas.HandleMouseMove(100, 80);
        int before = canvas.OverlayRepaintCount;

        canvas.HandleMouseLeave();

        Assert.Equal(before + 1, canvas.OverlayRepaintCount);
    }

    [EditorFact]
    public async Task TheWorkspaceHandsToolsTheRulerUnitAndTheDocumentsPpi()
    {
        await using var h = new EditorTestHost(settings =>
            settings.Update(s => s with { View = s.View with { RulerUnits = RulerUnit.Inches } })
        );
        var workspace = h.AddWorkspace();
        h.Documents.Add(new EditorDocument(new FakeDocumentSurface { Ppi = 300 }, "a.png", post: action => action()));

        var units = workspace.Tools.Context.GetLengthUnits!();

        Assert.Equal(new LengthUnits(RulerUnit.Inches, 300), units);
    }

    private static CanvasControl NewCanvas() => new(post: _ => { }) { Width = LogicalWidth, Height = LogicalHeight };

    private static void PaintForeground(CanvasControl canvas, IDrawingContext ctx) =>
        canvas.PaintForegroundForTest(ctx, new Rectangle(0, 0, canvas.Width, canvas.Height));

    private sealed class ReadoutTool : IToolController
    {
        public CanvasReadout? Readout { get; set; }

        public bool ClearReadoutOnUp { get; init; }

        public ToolId Id => ToolId.MarqueeRect;

        public CustomCursor? Cursor => null;

        public CursorType SystemCursor => CursorType.Cross;

        public ToolOptionsViewModel? Options => null;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) { }

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e)
        {
            if (ClearReadoutOnUp)
                Readout = null;
        }

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }
}
