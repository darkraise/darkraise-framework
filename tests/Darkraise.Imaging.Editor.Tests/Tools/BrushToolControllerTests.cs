using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public class BrushToolControllerTests
{
    private static (BrushToolController Tool, RecordingPaintPort Port, List<string> Reports) Brush(
        LayerId? target = null,
        Action? invalidate = null
    )
    {
        var port = new RecordingPaintPort();
        var reports = new List<string>();
        var tool = new BrushToolController(
            ToolId.Brush,
            BrushToolKind.Brush,
            new BrushOptionsViewModel(),
            reports.Add
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => target ?? new LayerId(3),
                Invalidate: invalidate
            )
        );
        return (tool, port, reports);
    }

    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    private static (
        BrushToolController Tool,
        RecordingPaintPort Port,
        List<string> Reports
    ) InQuickMask(ToolId id, BrushToolKind kind, LayerId? layer)
    {
        var port = new RecordingPaintPort();
        var reports = new List<string>();
        var tool = new BrushToolController(id, kind, new BrushOptionsViewModel(), reports.Add);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => layer,
                GetPaintTarget: () => PaintTargetKind.LayerMask,
                IsQuickMask: () => true
            )
        );
        return (tool, port, reports);
    }

    [Theory]
    [InlineData(ToolId.Brush, BrushToolKind.Brush)]
    [InlineData(ToolId.Pencil, BrushToolKind.Pencil)]
    [InlineData(ToolId.Eraser, BrushToolKind.Eraser)]
    public void InQuickMask_AStrokePaintsTheSelection(ToolId id, BrushToolKind kind)
    {
        var (tool, port, _) = InQuickMask(id, kind, new LayerId(3));

        tool.PointerDown(At(10, 10));
        tool.PointerUp(At(10, 10));

        Assert.Equal(PaintTargetKind.SelectionMask, port.LastSpec!.Target);
        Assert.Null(port.LastSpec.TargetLayer);
    }

    [Fact]
    public void InQuickMask_NoLayerIsNeeded()
    {
        var (tool, port, reports) = InQuickMask(ToolId.Brush, BrushToolKind.Brush, layer: null);

        tool.PointerDown(At(10, 10));

        Assert.Equal(1, port.BeginCalls);
        Assert.Empty(reports);
    }

    [Fact]
    public void OutsideQuickMask_AStrokeStillPaintsTheLayer()
    {
        var (tool, port, _) = Brush();

        tool.PointerDown(At(10, 10));

        Assert.Equal(PaintTargetKind.LayerPixels, port.LastSpec!.Target);
        Assert.Equal<LayerId?>(new LayerId(3), port.LastSpec.TargetLayer);
    }

    [Fact]
    public void IsStroking_LastsFromThePressUntilTheCommitCompletes()
    {
        var (tool, port, _) = Brush();
        var gate = new TaskCompletionSource<object?>();
        port.Handle.CommitGate = gate;
        Assert.False(tool.IsStroking);

        tool.PointerDown(At(10, 10));
        Assert.True(tool.IsStroking);
        tool.PointerUp(At(10, 10));
        Assert.True(tool.IsStroking);

        gate.SetResult(null);
        Assert.True(SpinWait.SpinUntil(() => !tool.IsStroking, 5_000));
    }

    [Fact]
    public void ADragBeginsOneStrokeExtendsItAndCommitsOnce()
    {
        var (tool, port, _) = Brush();

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(20, 15));
        tool.PointerMove(At(30, 25));
        tool.PointerUp(At(30, 25));

        Assert.Equal(1, port.BeginCalls);
        Assert.Equal(1, port.Handle.Commits);
        Assert.Equal(0, port.Handle.Cancels);
        Assert.Equal(
            [new PointD(10, 10), new PointD(20, 15), new PointD(30, 25)],
            port.Handle.Extended
        );
    }

    [Fact]
    public void AMoveWithNoPressDoesNothing()
    {
        var (tool, port, _) = Brush();

        tool.PointerMove(At(20, 15));

        Assert.Equal(0, port.BeginCalls);
        Assert.Empty(port.Handle.Extended);
    }

    [Fact]
    public void ARefusalReportsItsReasonAndStartsNothing()
    {
        var (tool, port, reports) = Brush();
        port.Refuse = "The selected layer is a group.";

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(20, 15));
        tool.PointerUp(At(20, 15));

        Assert.Equal("The selected layer is a group.", Assert.Single(reports));
        Assert.Empty(port.Handle.Extended);
        Assert.Equal(0, port.Handle.Commits);
    }

    [Fact]
    public void Deactivate_RepaintsSoTheHoverOutlineDoesNotStayOverThePicture()
    {
        int repaints = 0;
        var (tool, _, _) = Brush(invalidate: () => repaints++);
        tool.PointerMove(At(20, 15)); // the hover outline is now drawn at this point
        int beforeDeactivate = repaints;

        tool.Deactivate();

        // The rail chord that switches tools never reaches the canvas's own dispatch guard, so this
        // repaint is the only thing standing between the switch and a ring left over the picture.
        Assert.Null(tool.HoverPoint);
        Assert.True(repaints > beforeDeactivate);
    }

    [Fact]
    public void DeactivatingMidStrokeCancelsIt()
    {
        var (tool, port, _) = Brush();

        tool.PointerDown(At(10, 10));
        tool.Deactivate();

        Assert.Equal(1, port.Handle.Cancels);
        Assert.Equal(0, port.Handle.Commits);
    }

    [Fact]
    public void EscapeMidStrokeCancelsIt()
    {
        var (tool, port, _) = Brush();

        tool.PointerDown(At(10, 10));
        var handled = tool.HandleKey(new KeyChord(0x1B, false, false, false)); // VK_ESCAPE

        Assert.True(handled);
        Assert.Equal(1, port.Handle.Cancels);
    }

    [Fact]
    public void TheStrokeCarriesTheOptionsAndTheForegroundColour()
    {
        var port = new RecordingPaintPort();
        var options = new BrushOptionsViewModel
        {
            Size = 42,
            Hardness = 0.5,
            Opacity = 0.6,
            Flow = 0.7,
        };
        var colors = new ToolColorState { Foreground = new ColorRgba(10, 20, 30, 255) };
        var tool = new BrushToolController(ToolId.Brush, BrushToolKind.Brush, options);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                colors,
                () => port,
                () => new LayerId(3)
            )
        );

        tool.PointerDown(At(1, 1));
        tool.PointerUp(At(1, 1));

        var spec = Assert.IsType<StrokeSpec>(port.LastSpec);
        Assert.Equal(42, spec.Brush.DiameterPx);
        Assert.Equal(0.5f, spec.Brush.Hardness);
        Assert.Equal(new ColorRgba(10, 20, 30, 255), spec.Foreground);
        Assert.Equal(BrushToolKind.Brush, spec.Tool);
    }

    [Fact]
    public void AClickWithoutADragStillPaintsOneDab()
    {
        var (tool, port, _) = Brush();

        tool.PointerDown(At(5, 5));
        tool.PointerUp(At(5, 5));

        Assert.Equal(1, port.BeginCalls);
        Assert.Equal(1, port.Handle.Commits);
        Assert.Single(port.Handle.Extended);
    }

    [Fact]
    public void ASecondPointerDownCancelsTheFirstStrokeInsteadOfStackingIt()
    {
        var (tool, port, _) = Brush();

        tool.PointerDown(At(10, 10));
        tool.PointerDown(At(50, 50));

        Assert.Equal(2, port.BeginCalls);
        Assert.Equal(2, port.Handles.Count);
        Assert.Equal(1, port.Handles[0].Cancels);
        Assert.Equal(1, port.Handles[0].Disposals);
        Assert.Equal(0, port.Handles[1].Cancels);
        Assert.Equal([new PointD(50, 50)], port.Handles[1].Extended);
    }

    [Fact]
    public void AnEraserStrokeCarriesTheKindBackgroundLayerAndFlow()
    {
        var port = new RecordingPaintPort();
        var options = new BrushOptionsViewModel
        {
            Size = 15,
            Hardness = 0.3,
            Opacity = 0.4,
            Flow = 0.9,
        };
        var colors = new ToolColorState { Background = new ColorRgba(1, 2, 3, 255) };
        var tool = new BrushToolController(ToolId.Eraser, BrushToolKind.Eraser, options);
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                colors,
                () => port,
                () => new LayerId(9)
            )
        );

        tool.PointerDown(At(2, 2));
        tool.PointerUp(At(2, 2));

        var spec = Assert.IsType<StrokeSpec>(port.LastSpec);
        Assert.Equal(BrushToolKind.Eraser, spec.Tool);
        Assert.Equal(new ColorRgba(1, 2, 3, 255), spec.Background);
        Assert.Equal(new LayerId(9), spec.TargetLayer);
        Assert.Equal(0.4f, spec.Brush.Opacity);
        Assert.Equal(0.9f, spec.Brush.Flow);
    }

    [Fact]
    public void ARightButtonPointerDownStartsNothing()
    {
        var (tool, port, _) = Brush();

        tool.PointerDown(
            new CanvasPointerEvent(
                new PointD(5, 5),
                new PointD(5, 5),
                PointerButton.Right,
                KeyModifiers.None,
                1
            )
        );

        Assert.Equal(0, port.BeginCalls);
    }

    [Fact]
    public void ARightButtonPointerUpLeavesTheStrokeOpen()
    {
        var (tool, port, _) = Brush();
        tool.PointerDown(At(5, 5));

        tool.PointerUp(
            new CanvasPointerEvent(
                new PointD(5, 5),
                new PointD(5, 5),
                PointerButton.Right,
                KeyModifiers.None,
                1
            )
        );
        Assert.Equal(0, port.Handle.Commits);

        tool.PointerUp(At(5, 5));
        Assert.Equal(1, port.Handle.Commits);
    }

    [Fact]
    public void APressWithNoDocumentOpenSaysSo()
    {
        var reports = new List<string>();
        var tool = new BrushToolController(
            ToolId.Brush,
            BrushToolKind.Brush,
            new BrushOptionsViewModel(),
            reports.Add
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => new LayerId(3)
            )
        );

        tool.PointerDown(At(10, 10));

        Assert.Equal("Open a picture to paint on.", Assert.Single(reports));
    }

    [Fact]
    public void APressWithNoLayerSelectedSaysWhatToDoAboutIt()
    {
        // The silent branch. Every other refusal in PointerDown speaks, and this one is the likeliest
        // of them all — a freshly opened picture reaches it the moment nothing is selected.
        var port = new RecordingPaintPort();
        var reports = new List<string>();
        var tool = new BrushToolController(
            ToolId.Brush,
            BrushToolKind.Brush,
            new BrushOptionsViewModel(),
            reports.Add
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => null
            )
        );

        tool.PointerDown(At(10, 10));

        Assert.Equal("Select a layer to paint on.", Assert.Single(reports));
        Assert.Equal(0, port.BeginCalls);
    }

    [Fact]
    public void EscapeWithNoStrokeIsNotHandled()
    {
        var (tool, _, _) = Brush();

        var handled = tool.HandleKey(new KeyChord(0x1B, false, false, false)); // VK_ESCAPE

        Assert.False(handled);
    }

    [Fact]
    public void AFaultedCommitReportsItsMessageAndStillDisposes()
    {
        var (tool, port, reports) = Brush();

        tool.PointerDown(At(10, 10));
        port.Handle.CommitFault = new InvalidOperationException("disk full");
        tool.PointerUp(At(10, 10));

        Assert.Equal("disk full", Assert.Single(reports));
        Assert.Equal(1, port.Handle.Disposals);
    }

    [Fact]
    public void APointerDownDuringAPendingCommitIsRefusedAndStartsNothing()
    {
        var (tool, port, reports) = Brush();
        tool.PointerDown(At(10, 10));
        port.Handle.CommitGate = new TaskCompletionSource<object?>();
        tool.PointerUp(At(10, 10));

        tool.PointerDown(At(50, 50));

        Assert.Equal(1, port.BeginCalls);
        Assert.Equal("Finishing the previous stroke.", Assert.Single(reports));
    }

    [Fact]
    public void APointerDownAfterTheCommitCompletesIsAcceptedAgain()
    {
        var (tool, port, _) = Brush();
        tool.PointerDown(At(10, 10));
        var gate = new TaskCompletionSource<object?>();
        port.Handle.CommitGate = gate;
        tool.PointerUp(At(10, 10));

        gate.SetResult(null);
        tool.PointerDown(At(50, 50));

        Assert.Equal(2, port.BeginCalls);
    }

    [Fact]
    public void ACommittedBrushStrokeSettlesItsColour()
    {
        var port = new RecordingPaintPort();
        var settled = 0;
        var tool = NewWithSettleHook(ToolId.Brush, BrushToolKind.Brush, port, () => settled++);

        tool.PointerDown(At(10, 10));
        tool.PointerUp(At(20, 20));

        // The fake commits synchronously, so the continuation has already run by here. FR-UI-17's
        // settle point: ColorPanelViewModel.CommitRecent had ZERO production callers through v0.5, so
        // the recents strip could never fill.
        Assert.Equal(1, settled);
    }

    [Fact]
    public void AnEraserStrokeSettlesNoColour()
    {
        var port = new RecordingPaintPort();
        var settled = 0;
        var tool = NewWithSettleHook(ToolId.Eraser, BrushToolKind.Eraser, port, () => settled++);

        tool.PointerDown(At(10, 10));
        tool.PointerUp(At(20, 20));

        // An erase paints no colour, so recording the foreground as "chosen" would log a choice the
        // person never made.
        Assert.Equal(0, settled);
    }

    [Fact]
    public void AStrokeThatNeverStartedSettlesNoColour()
    {
        var port = new RecordingPaintPort { Refuse = "Select a layer to paint on." };
        var settled = 0;
        var tool = NewWithSettleHook(ToolId.Brush, BrushToolKind.Brush, port, () => settled++);

        tool.PointerDown(At(10, 10));
        tool.PointerUp(At(20, 20));

        Assert.Equal(0, settled);
    }

    private static (BrushToolController Tool, RecordingPaintPort Port) BrushWithTarget(
        PaintTargetKind target
    )
    {
        var port = new RecordingPaintPort();
        var tool = new BrushToolController(
            ToolId.Brush,
            BrushToolKind.Brush,
            new BrushOptionsViewModel()
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => new LayerId(3),
                GetPaintTarget: () => target
            )
        );
        return (tool, port);
    }

    [Fact]
    public void WithTheMaskAsTheResolvedTarget_TheStrokeTargetsTheMask()
    {
        var (tool, port) = BrushWithTarget(PaintTargetKind.LayerMask);

        tool.PointerDown(At(10, 10));

        Assert.Equal(PaintTargetKind.LayerMask, Assert.IsType<StrokeSpec>(port.LastSpec).Target);
    }

    [Fact]
    public void WithThePixelsAsTheResolvedTarget_TheStrokeTargetsThePixels()
    {
        var (tool, port) = BrushWithTarget(PaintTargetKind.LayerPixels);

        tool.PointerDown(At(10, 10));

        Assert.Equal(PaintTargetKind.LayerPixels, Assert.IsType<StrokeSpec>(port.LastSpec).Target);
    }

    [Fact]
    public void WithNoPaintTargetSeamSupplied_TheStrokeTargetsThePixels()
    {
        // Every pre-mask ToolContext construction — the rail tests, the eyedropper tests — passes no
        // seam, and must keep meaning "paint the pixels".
        var (tool, port, _) = Brush();

        tool.PointerDown(At(10, 10));

        Assert.Equal(PaintTargetKind.LayerPixels, Assert.IsType<StrokeSpec>(port.LastSpec).Target);
    }

    private static BrushToolController NewWithSettleHook(
        ToolId id,
        BrushToolKind kind,
        RecordingPaintPort port,
        Action onSettled
    )
    {
        var tool = new BrushToolController(
            id,
            kind,
            new BrushOptionsViewModel(id),
            null,
            onSettled
        );
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => port,
                () => new LayerId(1)
            )
        );
        return tool;
    }
}
