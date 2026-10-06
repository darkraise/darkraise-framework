using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

/// <summary>
/// WHICH gestures snap (FR-UI-09). <see cref="Canvas.SnapPolicyTests"/> covers how hard the pull is;
/// this covers the decision the spec makes about where it is applied at all — the shape create drag and
/// the Move tool, and deliberately not a brush stroke.
///
/// <para>The rule for a future tool's author: a gesture snaps when it has ONE point that means
/// something — a corner, a translation. A stroke is a continuous path whose points only mean anything
/// together, and snapping each dab would drag the line onto the nearest guide and fight the hand
/// holding it. That is why the brush's case is asserted here rather than merely left unwritten: an
/// omission and a decision look identical in code.</para>
/// </summary>
public sealed class SnappingToolTests
{
    /// <summary>Pulls anything within four document pixels of x = 100 onto it, and nothing else.</summary>
    private static PointD SnapToOneHundred(PointD point) =>
        Math.Abs(point.X - 100) <= 4 ? new PointD(100, point.Y) : point;

    private static CanvasPointerEvent At(double x, double y) =>
        new(new PointD(x, y), new PointD(x, y), PointerButton.Left, KeyModifiers.None, 1);

    [Fact]
    public void AShapeDragEndingNearAGuideLandsOnIt()
    {
        var port = new FakeShapePort();
        var tool = new ShapesToolController(ToolId.Shapes, new ShapeOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                GetShapes: () => port,
                Snap: SnapToOneHundred
            )
        );

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(103, 60));

        Assert.Contains("drag:100,60", port.Log);
        // The ANCHOR is left alone: a drag started deliberately away from a target stays where it was
        // started, and only the corner being dragged is pulled.
        Assert.Contains("begin:Rectangle@10,10", port.Log);
    }

    [Fact]
    public void AShapeDragDoesNotSnapWhenNothingIsSnapping()
    {
        var port = new FakeShapePort();
        var tool = new ShapesToolController(ToolId.Shapes, new ShapeOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => null,
                GetShapes: () => port
            )
        );

        tool.PointerDown(At(10, 10));
        tool.PointerMove(At(103, 60));

        Assert.Contains("drag:103,60", port.Log);
    }

    /// <summary>
    /// The DESTINATION snaps, not the anchor. The delta the engine receives is therefore measured from
    /// the raw press to the snapped release — snapping the anchor instead would shift the whole gesture
    /// by however far the press missed a target by, which reads as the layer jumping on mouse-down.
    /// </summary>
    [Fact]
    public void AMoveDragEndingNearAGuideLandsOnIt()
    {
        var transform = new FakeTransformPort();
        var tool = new MoveToolController(ToolId.Move, new MoveOptionsViewModel());
        tool.Activate(
            new ToolContext(
                () => new CanvasViewState(1.0, new PointD(0, 0)),
                _ => { },
                new ToolColorState(),
                () => null,
                () => new LayerId(1),
                GetTransform: () => transform,
                Snap: SnapToOneHundred
            )
        );

        tool.PointerDown(At(40, 40));
        tool.PointerMove(At(97, 60));

        var handle = Assert.Single(transform.Handles);
        Assert.Equal(new PointI(60, 20), handle.LastDelta);
    }

    /// <summary>
    /// A brush stroke does NOT snap, and this is the assertion that makes that a decision rather than an
    /// omission. The context carries a snap that WOULD move the point, and every dab still lands where
    /// the pointer was.
    /// </summary>
    [Fact]
    public void ABrushStrokeIsNotSnapped()
    {
        var paint = new RecordingPaintPort();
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
                () => paint,
                () => new LayerId(1),
                Snap: SnapToOneHundred
            )
        );

        tool.PointerDown(At(102, 50));
        tool.PointerMove(At(103, 60));

        var stroke = Assert.Single(paint.Handles);
        Assert.NotEmpty(stroke.Extended);
        Assert.All(stroke.Extended, p => Assert.NotEqual(100, p.X, 6));
    }
}
