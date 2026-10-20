using System.Globalization;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Vector;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>Spec §7.7: what each drag reads on the canvas plate.</summary>
public sealed class ToolReadoutTests
{
    private static CanvasPointerEvent At(double x, double y, KeyModifiers modifiers = KeyModifiers.None) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, modifiers, 1);

    private static ToolContext Context(
        LengthUnits? units = null,
        SizeI? canvas = null,
        FakeShapePort? shapes = null,
        FakeTransformPort? transform = null
    ) =>
        new(
            () => new CanvasViewState(1.0, new PointD(0, 0)),
            _ => { },
            new ToolColorState(),
            () => null,
            () => new LayerId(1),
            GetSelection: () => new FakeSelectionPort(),
            GetTransform: transform is null ? null : () => transform,
            GetCanvasSize: canvas is null ? null : () => canvas,
            GetShapes: shapes is null ? null : () => shapes,
            GetLengthUnits: units is { } u ? () => u : null
        );

    private static void AssertRows(CanvasReadout? readout, params (string Label, string Value)[] expected)
    {
        Assert.NotNull(readout);
        Assert.Equal(expected, readout.Rows);
    }

    [Fact]
    public void AMarqueeDragReadsWidthAndHeightInTheRulerUnit()
    {
        var tool = new MarqueeToolController(ToolId.MarqueeRect, ellipse: false, new SelectionModeState());
        tool.Activate(Context(new LengthUnits(RulerUnit.Inches, 100)));
        Assert.Null(tool.Readout);

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(110, 60));

        AssertRows(tool.Readout, ("W", "1.00 in"), ("H", "0.50 in"));
    }

    [Fact]
    public void AMarqueeReadoutEndsWithItsDrag()
    {
        var tool = new MarqueeToolController(ToolId.MarqueeRect, ellipse: false, new SelectionModeState());
        tool.Activate(Context());
        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(110, 60));

        tool.PointerUp(At(110, 60));

        Assert.Null(tool.Readout);
    }

    [Fact]
    public void ACropDrawReadsTheNewRectsSizeInPixels()
    {
        var tool = new CropToolController(ToolId.Crop, new CropOptionsViewModel());
        tool.Activate(Context(canvas: new SizeI(400, 300)));
        Assert.Null(tool.Readout);

        tool.PointerDown(At(50, 50));
        Assert.Null(tool.Readout);
        tool.PointerMove(At(250, 150));

        AssertRows(tool.Readout, ("W", "200 px"), ("H", "100 px"));

        tool.PointerUp(At(250, 150));
        Assert.Null(tool.Readout);
    }

    [Fact]
    public void AShapeDragFromTheCentreReadsTwiceTheDraggedExtent()
    {
        var port = new FakeShapePort();
        var tool = new ShapesToolController(ToolId.Shapes, new ShapeOptionsViewModel());
        tool.Activate(Context(shapes: port));

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(40, 30, KeyModifiers.Alt));
        AssertRows(tool.Readout, ("W", "60 px"), ("H", "40 px"));

        tool.PointerMove(At(40, 30, KeyModifiers.Alt | KeyModifiers.Shift));
        AssertRows(tool.Readout, ("W", "60 px"), ("H", "60 px"));

        tool.PointerUp(At(40, 30));
        Assert.Null(tool.Readout);
    }

    [Fact]
    public void ALineDragReadsTheExtentOfTheLineTheEngineDraws()
    {
        var port = new FakeShapePort();
        var options = new ShapeOptionsViewModel { Kind = ShapeKind.Line };
        var tool = new ShapesToolController(ToolId.Shapes, options);
        tool.Activate(Context(shapes: port));

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(100, 5));
        AssertRows(tool.Readout, ("W", "100 px"), ("H", "5 px"));

        tool.PointerMove(At(100, 5, KeyModifiers.Shift));
        AssertRows(tool.Readout, ("W", "100 px"), ("H", "0 px"));

        tool.PointerUp(At(100, 5));
        Assert.Null(tool.Readout);
    }

    /// <summary>Shift rounds the line's angle to the nearest 45 degrees and keeps its length: (100, 90) is 134.54 long
    /// and nearest the diagonal, (30, 100) nearest the vertical, (-100, 90) the other diagonal.</summary>
    [Theory]
    [InlineData(100, 90, "95 px", "95 px")]
    [InlineData(30, 100, "0 px", "104 px")]
    [InlineData(-100, 90, "95 px", "95 px")]
    public void AShiftLineDrag_ReadsTheSnappedLinesExtent(int x, int y, string width, string height)
    {
        var port = new FakeShapePort();
        var options = new ShapeOptionsViewModel { Kind = ShapeKind.Line };
        var tool = new ShapesToolController(ToolId.Shapes, options);
        tool.Activate(Context(shapes: port));

        tool.PointerDown(At(0, 0));
        tool.PointerMove(At(x, y, KeyModifiers.Shift));

        AssertRows(tool.Readout, ("W", width), ("H", height));
    }

    [Fact]
    public void AMoveReadsItsOffset()
    {
        var port = new FakeTransformPort();
        var tool = new MoveToolController(ToolId.Move, new MoveOptionsViewModel());
        tool.Activate(Context(transform: port));

        tool.PointerDown(At(10, 10));
        Assert.Null(tool.Readout);
        tool.PointerMove(At(25, 5));

        AssertRows(tool.Readout, ("X", "15 px"), ("Y", "-5 px"));

        tool.PointerUp(At(25, 5));
        Assert.Null(tool.Readout);
    }

    [Fact]
    public void ScalingAFreeTransformReadsWidthAndHeightAsPercentages()
    {
        var port = new FakeTransformPort { SourceBounds = new RectD(0, 0, 100, 50) };
        var controller = new FreeTransformController(() => port, () => new LayerId(1), () => new FakeSelectionPort(), null);
        controller.Begin();
        Assert.Null(controller.Readout);

        controller.PointerDown(At(100, 50));
        controller.PointerMove(At(150, 75));

        AssertRows(controller.Readout, ("W", "150.0%"), ("H", "150.0%"));

        controller.PointerUp(At(150, 75));
        Assert.Null(controller.Readout);
    }

    [Fact]
    public void AFreeTransformScalePress_ReadsAHundredPercentBeforeAnyMovement()
    {
        var port = new FakeTransformPort { SourceBounds = new RectD(0, 0, 100, 50) };
        var controller = new FreeTransformController(() => port, () => new LayerId(1), () => new FakeSelectionPort(), null);
        controller.Begin();

        controller.PointerDown(At(100, 50));

        AssertRows(controller.Readout, ("W", "100.0%"), ("H", "100.0%"));
    }

    [Fact]
    public void FlippingAFreeTransformAcrossItsEdge_ReadsANegativeWidth()
    {
        var port = new FakeTransformPort { SourceBounds = new RectD(0, 0, 100, 50) };
        var controller = new FreeTransformController(() => port, () => new LayerId(1), () => new FakeSelectionPort(), null);
        controller.Begin();

        // The right edge's handle, dragged to half the width beyond the left edge.
        controller.PointerDown(At(100, 25));
        controller.PointerMove(At(-50, 25));

        AssertRows(controller.Readout, ("W", "-50.0%"), ("H", "100.0%"));
    }

    [Fact]
    public void RotatingAFreeTransformReadsTheAngle()
    {
        var port = new FakeTransformPort { SourceBounds = new RectD(0, 0, 100, 50) };
        var controller = new FreeTransformController(() => port, () => new LayerId(1), () => new FakeSelectionPort(), null);
        controller.Begin();

        // 14 document px right of the top-right corner: past the 8 px handle, inside the rotate band.
        controller.PointerDown(At(114, 0));
        // A quarter turn about the bounds centre (50, 25).
        controller.PointerMove(At(75, 89));

        var row = Assert.Single(controller.Readout!.Rows);
        Assert.Equal("Angle", row.Label);
        Assert.EndsWith("°", row.Value, StringComparison.Ordinal);
        double degrees = double.Parse(row.Value.TrimEnd('°'), CultureInfo.InvariantCulture);
        Assert.Equal(90.0, Math.Abs(degrees), 1);
    }

    [Fact]
    public void MovingAFreeTransformReadsTheOffsetInTheRulerUnit()
    {
        var port = new FakeTransformPort { SourceBounds = new RectD(0, 0, 100, 50) };
        var controller = new FreeTransformController(() => port, () => new LayerId(1), () => new FakeSelectionPort(), null)
        {
            GetLengthUnits = () => new LengthUnits(RulerUnit.Inches, 100),
        };
        controller.Begin();

        controller.PointerDown(At(40, 20));
        Assert.Null(controller.Readout);
        controller.PointerMove(At(90, 10));

        AssertRows(controller.Readout, ("X", "0.50 in"), ("Y", "-0.10 in"));

        controller.PointerUp(At(90, 10));
        Assert.Null(controller.Readout);
    }
}
