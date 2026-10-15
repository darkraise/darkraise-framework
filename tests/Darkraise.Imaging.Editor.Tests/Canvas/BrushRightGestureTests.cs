using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

/// <summary>Spec §7.7's right-button rules over a painting tool: Alt heads-up, click picker, drag ignored.</summary>
public sealed class BrushRightGestureTests
{
    [Fact]
    public void AnAltRightDragSetsSizeAndHardness_AndTheToolSeesNothing()
    {
        var (canvas, tool, options) = Build(alt: true);
        using var owner = canvas;

        canvas.HandleMouseDown(MouseButton.Right, 100, 100);
        canvas.HandleMouseMove(140, 150);
        // Live, but not written until the release.
        Assert.Equal(20, options.Size);
        canvas.HandleMouseUp(MouseButton.Right, 140, 150);

        Assert.Equal(20 + 40 * BrushRightGesture.DiameterPerPhysicalPx, options.Size);
        Assert.Equal(1.0 - 50 * BrushRightGesture.HardnessPerPhysicalPx, options.Hardness, 9);
        Assert.Equal(0, tool.Downs);
        Assert.Equal(0, tool.Ups);
    }

    [Fact]
    public void ThePencilTakesOnlyTheSizeHalf()
    {
        var (canvas, _, options) = Build(alt: true, id: ToolId.Pencil);
        using var owner = canvas;

        canvas.HandleMouseDown(MouseButton.Right, 100, 100);
        canvas.HandleMouseMove(110, 180);
        canvas.HandleMouseUp(MouseButton.Right, 110, 180);

        Assert.Equal(20 + 10 * BrushRightGesture.DiameterPerPhysicalPx, options.Size);
        Assert.Equal(1.0, options.Hardness);
    }

    [Fact]
    public void TheHeadsUpPaintsItsReadoutWhileHeld()
    {
        var (canvas, _, _) = Build(alt: true);
        using var owner = canvas;
        canvas.HandleMouseDown(MouseButton.Right, 100, 100);
        canvas.HandleMouseMove(140, 100);

        var held = new RecordingDrawingContext();
        canvas.PaintForegroundForTest(held, new Rectangle(0, 0, canvas.Width, canvas.Height));
        canvas.HandleMouseUp(MouseButton.Right, 140, 100);
        var released = new RecordingDrawingContext();
        canvas.PaintForegroundForTest(released, new Rectangle(0, 0, canvas.Width, canvas.Height));

        Assert.Contains(held.Texts, t => t.Value == "Size");
        Assert.Contains(held.Texts, t => t.Value == "100 px");
        Assert.Contains(held.Texts, t => t.Value == "Hardness");
        Assert.Contains(held.Texts, t => t.Value == "Opacity");
        Assert.DoesNotContain(released.Texts, t => t.Value == "Size");
    }

    [Fact]
    public void ARightClickWithoutAltAsksForThePicker_AtTheReleasePoint()
    {
        var (canvas, tool, options) = Build(alt: false);
        using var owner = canvas;
        var requests = new List<(BrushOptionsViewModel Options, PointD At)>();
        canvas.BrushPickerRequested += (o, at) => requests.Add((o, at));

        canvas.HandleMouseDown(MouseButton.Right, 100, 100);
        canvas.HandleMouseMove(102, 101);
        canvas.HandleMouseUp(MouseButton.Right, 102, 101);

        var request = Assert.Single(requests);
        Assert.Same(options, request.Options);
        Assert.Equal(new PointD(102, 101), request.At);
        Assert.Equal(0, tool.Downs);
        Assert.Equal(20, options.Size);
    }

    [Fact]
    public void APlainRightDragDoesNothing()
    {
        var (canvas, tool, options) = Build(alt: false);
        using var owner = canvas;
        int requests = 0;
        canvas.BrushPickerRequested += (_, _) => requests++;

        canvas.HandleMouseDown(MouseButton.Right, 100, 100);
        canvas.HandleMouseMove(130, 100);
        canvas.HandleMouseUp(MouseButton.Right, 130, 100);

        Assert.Equal(0, requests);
        Assert.Equal(20, options.Size);
        Assert.Equal(0, tool.Downs);
        Assert.Equal(0, tool.Ups);
    }

    [Fact]
    public void ARightPressOverAToolWithoutBrushOptionsStillReachesTheTool()
    {
        var (canvas, tool, _) = Build(alt: true, id: ToolId.Hand, withOptions: false);
        using var owner = canvas;

        canvas.HandleMouseDown(MouseButton.Right, 100, 100);

        Assert.Equal(1, tool.Downs);
    }

    [Fact]
    public void LosingFocusMidHeadsUpWritesNothing()
    {
        var (canvas, _, options) = Build(alt: true);
        using var owner = canvas;
        canvas.HandleMouseDown(MouseButton.Right, 100, 100);
        canvas.HandleMouseMove(160, 100);

        canvas.HandleLostFocus();
        canvas.HandleMouseUp(MouseButton.Right, 160, 100);

        Assert.Equal(20, options.Size);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARightClickOnTheSurround_OpensTheSurroundMenu_WhateverTheTool(bool alt)
    {
        var (canvas, tool, options) = Build(alt);
        using var owner = canvas;
        int menus = 0;
        int pickers = 0;
        canvas.SurroundMenu = () => menus++;
        canvas.BrushPickerRequested += (_, _) => pickers++;
        await using var document = new EditorDocument(
            new FakeDocumentSurface { CanvasSize = new SizeI(400, 300) },
            "photo.jpg",
            post: action => action()
        );
        canvas.Workspace = document;
        canvas.ApplyView(new CanvasViewState(1.0, new PointD(-200, -150)));
        Assert.True(canvas.IsOnSurround(10, 10));

        canvas.HandleMouseDown(MouseButton.Right, 10, 10);
        canvas.HandleMouseUp(MouseButton.Right, 10, 10);

        Assert.Equal(1, menus);
        Assert.Equal(0, pickers);

        // Inside the document rectangle the brush rules apply: a click asks for the picker, Alt starts the heads-up.
        canvas.HandleMouseDown(MouseButton.Right, 400, 300);
        canvas.HandleMouseUp(MouseButton.Right, 400, 300);

        Assert.Equal(1, menus);
        Assert.Equal(alt ? 0 : 1, pickers);
        Assert.Equal(20, options.Size);
        Assert.Equal(0, tool.Downs);
        Assert.Equal(0, tool.Ups);
    }

    [Fact]
    public void ALeftPressIsUntouchedByAnyOfThis()
    {
        var (canvas, tool, _) = Build(alt: true);
        using var owner = canvas;

        canvas.HandleMouseDown(MouseButton.Left, 100, 100);

        Assert.Equal(1, tool.Downs);
    }

    private static (CanvasControl Canvas, RecordingTool Tool, BrushOptionsViewModel Options) Build(
        bool alt,
        ToolId id = ToolId.Brush,
        bool withOptions = true
    )
    {
        var options = new BrushOptionsViewModel(id);
        var tool = new RecordingTool(id, withOptions ? options : null);
        var canvas = new CanvasControl(post: _ => { })
        {
            Width = 800,
            Height = 600,
            ActiveTool = tool,
            ModifierProbe = () => alt ? KeyModifiers.Alt : KeyModifiers.None,
        };
        return (canvas, tool, options);
    }

    private sealed class RecordingTool(ToolId id, ToolOptionsViewModel? options) : IToolController
    {
        public int Downs { get; private set; }

        public int Ups { get; private set; }

        public ToolId Id => id;

        public CustomCursor? Cursor => null;

        public CursorType SystemCursor => CursorType.Cross;

        public ToolOptionsViewModel? Options => options;

        public void Activate(ToolContext context) { }

        public void Deactivate() { }

        public void PointerDown(in CanvasPointerEvent e) => Downs++;

        public void PointerMove(in CanvasPointerEvent e) { }

        public void PointerUp(in CanvasPointerEvent e) => Ups++;

        public bool HandleKey(in KeyChord chord) => false;

        public void PaintOverlay(IDrawingContext dc, CanvasViewState view, double dpiScale) { }
    }
}
