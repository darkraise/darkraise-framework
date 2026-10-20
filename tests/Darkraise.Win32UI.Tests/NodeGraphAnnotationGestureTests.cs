namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphAnnotationGestureTests
{
    public NodeGraphAnnotationGestureTests() => ThemeManager.Initialize();

    /// <summary>One annotation at (100,100) 300x200, selected.</summary>
    internal static (NodeGraph Graph, GraphAnnotation Annotation) Selected()
    {
        var graph = NodeGraphAnnotationTests.EmptyGraph();
        graph.SetDragThresholdForTests(4, 4);
        var annotation = NodeGraphAnnotationTests.Annotation("g", 100f, 100f, 300f, 200f);
        graph.Annotations.Add(annotation);
        graph.SelectAnnotation(annotation);
        return (graph, annotation);
    }

    [Fact]
    public void DoubleClickingAnAnnotationsBorderActivatesIt()
    {
        var (graph, annotation) = Selected();
        GraphAnnotation? activated = null;
        graph.AnnotationActivated += (_, e) => activated = e.Annotation;

        graph.OnMouseDoubleClickForTests(MouseButton.Left, 100, 100); // on the border band

        Assert.Same(annotation, activated);
    }

    [Fact]
    public void DoubleClickingTheBodyOfASelectedAnnotationActivatesIt()
    {
        var (graph, annotation) = Selected();
        GraphAnnotation? activated = null;
        graph.AnnotationActivated += (_, e) => activated = e.Annotation;

        graph.OnMouseDoubleClickForTests(MouseButton.Left, 250, 200); // interior, already selected

        Assert.Same(annotation, activated);
    }

    [Fact]
    public void DoubleClickingBlankCanvasActivatesNothing()
    {
        var (graph, _) = Selected();
        bool raised = false;
        graph.AnnotationActivated += (_, _) => raised = true;

        graph.OnMouseDoubleClickForTests(MouseButton.Left, 900, 900);

        Assert.False(raised);
    }

    [Fact]
    public void DraggingTheBodyOfASelectedAnnotationMovesIt()
    {
        var (graph, annotation) = Selected();
        GraphAnnotationBoundsEventArgs? raised = null;
        graph.AnnotationMoved += (_, e) => raised = e;

        graph.OnMouseDownForTests(MouseButton.Left, 250, 200); // interior
        Assert.Equal(NodeGraph.InteractionMode.AnnotationPressPending, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(270, 230);
        Assert.Equal(NodeGraph.InteractionMode.DraggingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 270, 230);

        Assert.Equal(120f, annotation.X, 3);
        Assert.Equal(130f, annotation.Y, 3);
        Assert.NotNull(raised);
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), raised.From);
        Assert.Equal(new GraphBounds(120f, 130f, 300f, 200f), raised.To);
    }

    [Fact]
    public void PressingTheBorderOfAnUnselectedAnnotationSelectsAndArmsADrag()
    {
        var graph = NodeGraphAnnotationTests.EmptyGraph();
        graph.SetDragThresholdForTests(4, 4);
        var annotation = NodeGraphAnnotationTests.Annotation("g", 100f, 100f, 300f, 200f);
        graph.Annotations.Add(annotation);

        graph.OnMouseDownForTests(MouseButton.Left, 102, 200); // left border band
        Assert.Same(annotation, graph.SelectedAnnotation);
        graph.OnMouseMoveForTests(132, 200);
        graph.OnMouseUpForTests(MouseButton.Left, 132, 200);
        Assert.Equal(130f, annotation.X, 3);
    }

    [Fact]
    public void TheInteriorOfAnUnselectedAnnotationStillMarquees()
    {
        var graph = NodeGraphAnnotationTests.EmptyGraph();
        graph.SetDragThresholdForTests(4, 4);
        graph.Annotations.Add(NodeGraphAnnotationTests.Annotation("g", 100f, 100f, 300f, 200f));
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        Assert.Equal(NodeGraph.InteractionMode.Marquee, graph.CurrentModeForTests);
    }

    [Fact]
    public void AClickWithoutMovementRaisesNothing()
    {
        var (graph, annotation) = Selected();
        int raised = 0;
        graph.AnnotationMoved += (_, _) => raised++;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseUpForTests(MouseButton.Left, 251, 200);
        Assert.Equal(0, raised);
        Assert.Equal(100f, annotation.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void EscapeRestoresThePressTimeBounds()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        Assert.Equal(150f, annotation.X, 3);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal(100f, annotation.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelFromOutsideRestoresThePressTimeBounds(bool captureLost)
    {
        var (graph, annotation) = Selected();
        int raised = 0;
        graph.AnnotationMoved += (_, _) => raised++;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        Assert.Equal(150f, annotation.X, 3);
        if (captureLost)
            graph.OnMouseCaptureLost();
        else
            graph.CancelGesture();
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), annotation.Bounds);
        Assert.Equal(0, raised);
        Assert.False(graph.HasMouseCapture);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void AnImmovableAnnotationSelectsButNeverDrags()
    {
        var (graph, annotation) = Selected();
        annotation.Movable = false;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(300, 260);
        Assert.Equal(100f, annotation.X, 3);
    }

    [Fact]
    public void ALockedGraphDoesNotDragAnnotations()
    {
        var (graph, annotation) = Selected();
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 260);
        Assert.Equal(100f, annotation.X, 3);
    }

    [Fact]
    public void RemovingTheAnnotationMidDragCancelsTheGesture()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        graph.Annotations.Remove(annotation);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 260);
    }

    [Fact]
    public void AMidDragWheelReBaselinesTheMeasurement()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(270, 200);
        graph.OnMouseWheelForTests(120, 270, 200);
        graph.OnMouseMoveForTests(270, 200);
        // No teleport: the annotation stays where the last move put it, in graph units.
        Assert.Equal(120f, annotation.X, 1);
    }

    [Fact]
    public void DraggingSnapsToTheGridWhenEnabled()
    {
        var (graph, annotation) = Selected();
        graph.Options.Viewport.SnapToGrid = true;
        graph.Options.Viewport.SnapGrid = new Size(15, 15);
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(258, 200); // 108 -> 105
        Assert.Equal(105f, annotation.X, 3);
    }

    [Fact]
    public void AutoPanCarriesTheAnnotationWithThePointer()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(800, 200);
        graph.OnFrameTickForTests(100f);
        Assert.Equal(graph.ScreenToGraph(800f, 200f).X - 150f, annotation.X, 1);
    }

    private static void PressHandle(NodeGraph graph, GraphAnnotation annotation, GraphAnnotationHandle handle)
    {
        var p = NodeGraph.AnnotationHandlePosition(annotation, handle);
        var s = graph.GraphToScreen(p.X, p.Y);
        graph.OnMouseDownForTests(MouseButton.Left, (int)MathF.Round(s.X), (int)MathF.Round(s.Y));
    }

    [Fact]
    public void ASelectedResizableAnnotationPaintsFourHandles()
    {
        var (graph, _) = Selected();
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        Assert.Equal(4, graph.AnnotationHandlePaintCountForTests);
    }

    [Fact]
    public void AnUnselectedOrUnresizableAnnotationPaintsNoHandles()
    {
        var (graph, annotation) = Selected();
        annotation.Resizable = false;
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        Assert.Equal(0, graph.AnnotationHandlePaintCountForTests);

        annotation.Resizable = true;
        graph.SelectAnnotation(null);
        VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);
        Assert.Equal(0, graph.AnnotationHandlePaintCountForTests);
    }

    [Fact]
    public void DraggingTheBottomRightHandleGrowsTheAnnotation()
    {
        var (graph, annotation) = Selected();
        GraphAnnotationBoundsEventArgs? raised = null;
        graph.AnnotationResized += (_, e) => raised = e;

        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight); // (400,300)
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(450, 340);
        graph.OnMouseUpForTests(MouseButton.Left, 450, 340);

        Assert.Equal(new GraphBounds(100f, 100f, 350f, 240f), annotation.Bounds);
        Assert.NotNull(raised);
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), raised.From);
    }

    [Fact]
    public void DraggingTheTopLeftHandleMovesTheOriginAndKeepsTheFarCorner()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.TopLeft);
        graph.OnMouseMoveForTests(130, 120);
        Assert.Equal(new GraphBounds(130f, 120f, 270f, 180f), annotation.Bounds);
    }

    [Fact]
    public void AHandleCannotCrossTheOppositeEdge()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(50, 50);
        Assert.Equal(NodeGraph.AnnotationMinSize, annotation.Width);
        Assert.Equal(NodeGraph.AnnotationMinSize, annotation.Height);
        Assert.Equal(100f, annotation.X);
    }

    [Fact]
    public void EscapeRestoresTheBoundsOfAResize()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(450, 340);
        graph.HandleKeyForTests(0x1B, shift: false);
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), annotation.Bounds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelFromOutsideRestoresTheBoundsOfAResize(bool captureLost)
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(450, 340);
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
        if (captureLost)
            graph.OnMouseCaptureLost();
        else
            graph.CancelGesture();
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), annotation.Bounds);
        Assert.False(graph.HasMouseCapture);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void HandlesWinOverTheBody()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.TopLeft);
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
    }

    [Fact]
    public void ResizeSnapsMovingEdgesToTheGrid()
    {
        var (graph, annotation) = Selected();
        graph.Options.Viewport.SnapToGrid = true;
        graph.Options.Viewport.SnapGrid = new Size(15, 15);
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(452, 300); // right 452 -> 450
        Assert.Equal(350f, annotation.Width, 3);
    }

    [Fact]
    public void AMismatchedButtonReleaseDoesNotEndTheDragOrTheResize()
    {
        var (graph, annotation) = Selected();
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        graph.OnMouseUpForTests(MouseButton.Right, 300, 260);
        Assert.Equal(NodeGraph.InteractionMode.DraggingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 300, 260);
        Assert.Equal(150f, annotation.X, 3);

        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(500, 400);
        graph.OnMouseUpForTests(MouseButton.Middle, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseUpForTests(MouseButton.Left, 500, 400);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Theory]
    [InlineData(GraphAnnotationHandle.TopRight, 450, 120, 100f, 120f, 350f, 180f)]
    [InlineData(GraphAnnotationHandle.BottomLeft, 130, 340, 130f, 100f, 270f, 240f)]
    public void TheOtherTwoCornersMoveTheirOwnEdges(
        GraphAnnotationHandle handle,
        int toX,
        int toY,
        float x,
        float y,
        float w,
        float h
    )
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, handle);
        graph.OnMouseMoveForTests(toX, toY);
        Assert.Equal(new GraphBounds(x, y, w, h), annotation.Bounds);
    }

    [Fact]
    public void AWheelMidResizeReBaselinesTheMeasurement()
    {
        var (graph, annotation) = Selected();
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(450, 300);
        graph.OnMouseWheelForTests(120, 450, 300);
        graph.OnMouseMoveForTests(450, 300);
        Assert.Equal(350f, annotation.Width, 1);
    }

    [Fact]
    public void LockingMidResizeRestoresTheBounds()
    {
        var (graph, annotation) = Selected();
        int raised = 0;
        graph.AnnotationResized += (_, _) => raised++;
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(450, 340);
        graph.Options.Interaction.Interactive = false;
        Assert.Equal(new GraphBounds(100f, 100f, 300f, 200f), annotation.Bounds);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void ReturningToTheOriginRaisesNothing()
    {
        var (graph, annotation) = Selected();
        int raised = 0;
        graph.AnnotationResized += (_, _) => raised++;
        graph.AnnotationMoved += (_, _) => raised++;
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(450, 340);
        graph.OnMouseMoveForTests(400, 300);
        graph.OnMouseUpForTests(MouseButton.Left, 400, 300);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void CornerHandlesHitAtZoomTwo()
    {
        var (graph, annotation) = Selected();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        PressHandle(graph, annotation, GraphAnnotationHandle.BottomRight); // screen (800,600)
        Assert.Equal(NodeGraph.InteractionMode.ResizingAnnotation, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(820, 600);
        Assert.Equal(310f, annotation.Width, 3);
    }

    [Fact]
    public void ASmallAnnotationKeepsItsSizeUntilGrown()
    {
        var graph = NodeGraphAnnotationTests.EmptyGraph();
        graph.SetDragThresholdForTests(4, 4);
        var small = NodeGraphAnnotationTests.Annotation("s", 100f, 100f, 20f, 20f);
        graph.Annotations.Add(small);
        graph.SelectAnnotation(small);
        PressHandle(graph, small, GraphAnnotationHandle.BottomRight);
        graph.OnMouseMoveForTests(121, 121);
        Assert.Equal(21f, small.Width, 3);
        graph.OnMouseMoveForTests(110, 110);
        Assert.Equal(20f, small.Width, 3); // clamped at its own size, not at 40
    }

    [Fact]
    public void ReplacingTheAnnotationInASelectionHandlerDropsThePendingDrag()
    {
        var (graph, annotation) = Selected();
        graph.SelectAnnotation(null);
        graph.SelectionChanged += (_, _) =>
        {
            if (graph.SelectedAnnotation is { } a && ReferenceEquals(a, annotation))
                graph.Annotations[0] = NodeGraphAnnotationTests.Annotation("g", 100f, 100f, 300f, 200f);
        };

        graph.OnMouseDownForTests(MouseButton.Left, 102, 200); // border: selects, handler swaps the instance
        graph.OnMouseMoveForTests(140, 200);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(100f, graph.Annotations["g"]!.X, 3);
    }

    [Fact]
    public void RemovalAnnouncesTheSelectionOnlyAfterTheGestureIsGone()
    {
        var (graph, annotation) = Selected();
        NodeGraph.InteractionMode? seen = null;
        graph.SelectionChanged += (_, _) => seen ??= graph.CurrentModeForTests;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        graph.OnMouseMoveForTests(300, 260);
        graph.Annotations.Remove(annotation);
        Assert.Equal(NodeGraph.InteractionMode.None, seen);
    }

    [Fact]
    public void InPanModeAPlainPressStillReachesTheAnnotation()
    {
        var (graph, annotation) = Selected();
        graph.Options.Interaction.CanvasDragMode = CanvasDragMode.Pan;
        graph.OnMouseDownForTests(MouseButton.Left, 250, 200);
        Assert.Equal(NodeGraph.InteractionMode.AnnotationPressPending, graph.CurrentModeForTests);
        graph.OnMouseMoveForTests(270, 230);
        graph.OnMouseUpForTests(MouseButton.Left, 270, 230);
        Assert.Equal(120f, annotation.X, 3);
        Assert.Equal(0f, graph.Viewport.X);
    }
}
