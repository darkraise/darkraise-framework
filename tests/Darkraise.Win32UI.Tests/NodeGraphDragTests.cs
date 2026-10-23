namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphDragTests
{
    public NodeGraphDragTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodes()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 100f,
                Y = 100f,
                Width = 80f,
                Height = 40f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 300f,
                Width = 80f,
                Height = 40f,
            }
        );
        return graph;
    }

    [Fact]
    public void DraggingANode_MovesItByTheScreenDelta()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 130);
        graph.OnMouseUp(MouseButton.Left, 150, 130);

        Assert.Equal(140f, node.X, 3);
        Assert.Equal(120f, node.Y, 3);
    }

    /// <summary>
    /// Locking a graph mid-gesture must abandon the gesture, not merely stop new ones. The
    /// mouse-up handlers never consult Interactive, so an armed drag would otherwise still commit
    /// its move on release — and the keyboard guard swallows Escape, so the user could not abandon
    /// it by hand either.
    /// </summary>
    [Fact]
    public void LockingMidDragRestoresTheNodeAndTheReleaseCommitsNothing()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        int completed = 0;
        graph.NodeDragCompleted += (_, _) => completed++;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 130);
        graph.Options.Interaction.Interactive = false;
        graph.OnMouseUp(MouseButton.Left, 150, 130);

        Assert.Equal(100f, node.X, 3);
        Assert.Equal(100f, node.Y, 3);
        Assert.Equal(0, completed);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void DragDeltasAreDividedByZoom()
    {
        var graph = TwoNodes();
        graph.SetViewport(new GraphViewport(0f, 0f, 2f));
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 200, 200);
        graph.OnMouseMove(240, 200);
        graph.OnMouseUp(MouseButton.Left, 240, 200);

        // 40 device pixels at 2x zoom is 20 graph units.
        Assert.Equal(120f, node.X, 3);
    }

    [Fact]
    public void DraggingMovesTheWholeSelection()
    {
        var graph = TwoNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(130, 110);
        graph.OnMouseUp(MouseButton.Left, 130, 110);

        Assert.Equal(120f, graph.Nodes["a"]!.X, 3);
        Assert.Equal(320f, graph.Nodes["b"]!.X, 3);
    }

    [Fact]
    public void UndraggableNodesDoNotMove()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        node.Draggable = false;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(200, 200);
        graph.OnMouseUp(MouseButton.Left, 200, 200);

        Assert.Equal(100f, node.X, 3);
    }

    [Fact]
    public void SnapToGrid_QuantisesThePrimaryNode()
    {
        var graph = TwoNodes();
        graph.Options.Viewport.SnapToGrid = true;
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(118, 110);
        graph.OnMouseUp(MouseButton.Left, 118, 110);

        // 100 + 8 = 108 snaps to the nearest multiple of 15, which is 105.
        Assert.Equal(105f, node.X, 3);
    }

    [Fact]
    public void SnapToGrid_PreservesRelativeLayoutOfTheSelection()
    {
        var graph = TwoNodes();
        graph.Options.Viewport.SnapToGrid = true;
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        float before = graph.Nodes["b"]!.X - graph.Nodes["a"]!.X;

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(118, 110);
        graph.OnMouseUp(MouseButton.Left, 118, 110);

        Assert.Equal(before, graph.Nodes["b"]!.X - graph.Nodes["a"]!.X, 3);
    }

    [Fact]
    public void EscapeCancelsTheDragAndRestoresPositions()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(300, 300);
        graph.CancelDragForTests();

        Assert.Equal(100f, node.X, 3);
        Assert.Equal(100f, node.Y, 3);
    }

    [Fact]
    public void NodeDragCompleted_ReportsBothPositions()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        GraphNodeDragEventArgs? captured = null;
        graph.NodeDragCompleted += (_, e) => captured = e;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        graph.OnMouseUp(MouseButton.Left, 150, 110);

        Assert.NotNull(captured);
        Assert.Single(captured!.Nodes);
        Assert.Equal(new GraphPoint(100f, 100f), captured.From[0]);
        Assert.Equal(new GraphPoint(140f, 100f), captured.To[0]);
    }

    [Fact]
    public void ACancelledDragRaisesNoCompletionEvent()
    {
        var graph = TwoNodes();
        int fired = 0;
        graph.NodeDragCompleted += (_, _) => fired++;

        graph.BeginNodeDragForTests(graph.Nodes["a"]!, 110, 110);
        graph.OnMouseMove(200, 200);
        graph.CancelDragForTests();

        Assert.Equal(0, fired);
    }

    [Fact]
    public void DraggingMovesTheHostedControlToo()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 130);
        graph.OnMouseUp(MouseButton.Left, 150, 130);

        Assert.Equal(140, graph.HostFor(node)!.X);
        Assert.Equal(120, graph.HostFor(node)!.Y);
    }

    [Fact]
    public void MiddlePressDuringNodeDrag_DoesNotHijackTheGesture()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        var viewportBefore = graph.Viewport;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseDownForTests(MouseButton.Middle, 400, 400);

        Assert.Equal(NodeGraph.InteractionMode.DraggingNodes, graph.CurrentModeForTests);
        Assert.Equal(viewportBefore, graph.Viewport);

        graph.OnMouseMove(150, 130);
        graph.OnMouseUp(MouseButton.Left, 150, 130);

        Assert.Equal(140f, node.X, 3);
        Assert.Equal(120f, node.Y, 3);
    }

    [Fact]
    public void ReleasingADifferentButton_DoesNotCommitTheDrag()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        int fired = 0;
        graph.NodeDragCompleted += (_, _) => fired++;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 130);
        graph.OnMouseUp(MouseButton.Right, 150, 130);

        Assert.Equal(NodeGraph.InteractionMode.DraggingNodes, graph.CurrentModeForTests);
        Assert.Equal(0, fired);

        graph.OnMouseUp(MouseButton.Left, 150, 130);

        Assert.Equal(140f, node.X, 3);
        Assert.Equal(1, fired);
    }

    [Fact]
    public void WheelZoomMidDrag_RebaselinesInsteadOfTeleporting()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        Assert.Equal(140f, node.X, 3);

        graph.OnMouseWheelForTests(delta: 120, x: 150, y: 110);
        float zoom = graph.Viewport.Zoom;

        graph.OnMouseMove(162, 110);
        graph.OnMouseUp(MouseButton.Left, 162, 110);

        // Only the 12 post-wheel device pixels are divided by the new zoom; the 40 pixels
        // accumulated before the wheel stay interpreted at the zoom they happened under.
        Assert.Equal(140f + 12f / zoom, node.X, 3);
    }

    [Fact]
    public void WheelZoomMidDrag_FromStillReportsThePressPosition()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        GraphNodeDragEventArgs? captured = null;
        graph.NodeDragCompleted += (_, e) => captured = e;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        graph.OnMouseWheelForTests(delta: 120, x: 150, y: 110);
        graph.OnMouseMove(162, 110);
        graph.OnMouseUp(MouseButton.Left, 162, 110);

        Assert.NotNull(captured);
        Assert.Equal(new GraphPoint(100f, 100f), captured!.From[0]);
        Assert.Equal(new GraphPoint(node.X, node.Y), captured.To[0]);
    }

    [Fact]
    public void WheelZoomThenReleaseWithoutMoving_StillReportsTheMove()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        GraphNodeDragEventArgs? captured = null;
        graph.NodeDragCompleted += (_, e) => captured = e;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        graph.OnMouseWheelForTests(delta: 120, x: 150, y: 110);
        graph.OnMouseUp(MouseButton.Left, 150, 110);

        // The pre-wheel move must not vanish from the event stream just because the release
        // happened at the re-baselined measurement point.
        Assert.NotNull(captured);
        Assert.Equal(new GraphPoint(100f, 100f), captured!.From[0]);
        Assert.Equal(new GraphPoint(140f, 100f), captured.To[0]);
    }

    [Fact]
    public void EscapeAfterAMidDragZoom_RestoresThePressPositions()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        graph.OnMouseWheelForTests(delta: 120, x: 150, y: 110);
        graph.CancelDragForTests();

        Assert.Equal(100f, node.X, 3);
        Assert.Equal(100f, node.Y, 3);
    }

    [Fact]
    public void PressAndReleaseWithoutMoving_RaisesNoDragCompletedEvent()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        int fired = 0;
        graph.NodeDragCompleted += (_, _) => fired++;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseUp(MouseButton.Left, 110, 110);

        Assert.Equal(0, fired);
        Assert.Equal(100f, node.X, 3);
    }

    /// <summary>
    /// Presses arrive through the host, which is the only path the threshold sits on -
    /// BeginNodeDragForTests deliberately bypasses it, so the older drag tests are unaffected.
    /// The threshold is pinned rather than read from the host machine's mouse settings.
    /// </summary>
    private static (NodeGraph Graph, GraphNode Node, GraphNodeHost Host) PressableNode()
    {
        var graph = TwoNodes();
        graph.SetDragThresholdForTests(2, 2);
        var node = graph.Nodes["a"]!;
        return (graph, node, graph.HostFor(node)!);
    }

    [Fact]
    public void PressingANode_ArmsADragWithoutStartingIt()
    {
        var (graph, node, host) = PressableNode();

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);

        Assert.Equal(NodeGraph.InteractionMode.PressPending, graph.CurrentModeForTests);
        Assert.True(node.Selected);
        Assert.Equal(100f, node.X, 3);
    }

    [Fact]
    public void MovingInsideTheThreshold_LeavesTheNodeWhereItWas()
    {
        var (graph, node, host) = PressableNode();
        int fired = 0;
        graph.NodeDragCompleted += (_, _) => fired++;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10); // screen (110, 110)
        graph.OnMouseMove(112, 112);
        graph.OnMouseUp(MouseButton.Left, 112, 112);

        Assert.Equal(100f, node.X, 3);
        Assert.Equal(100f, node.Y, 3);
        Assert.Equal(0, fired);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void LosingCaptureMidDrag_PutsTheNodeBack()
    {
        var (graph, node, host) = PressableNode();
        int fired = 0;
        graph.NodeDragCompleted += (_, _) => fired++;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10); // screen (110, 110)
        graph.OnMouseMove(140, 130);
        Assert.Equal(NodeGraph.InteractionMode.DraggingNodes, graph.CurrentModeForTests);
        Assert.Equal(130f, node.X, 3);

        graph.OnMouseCaptureLost();

        Assert.Equal(100f, node.X, 3);
        Assert.Equal(100f, node.Y, 3);
        Assert.Equal(0, fired);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>
    /// Crossing the threshold measures from the PRESS point, not from the crossing point, so the
    /// grab point stays under the cursor and the node covers the whole 3 units the pointer did -
    /// not 3 minus the 2 it spent inside the rectangle.
    /// </summary>
    [Fact]
    public void CrossingTheThreshold_StartsTheDragMeasuredFromThePressPoint()
    {
        var (graph, node, host) = PressableNode();

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10); // screen (110, 110)
        graph.OnMouseMove(113, 110);

        Assert.Equal(NodeGraph.InteractionMode.DraggingNodes, graph.CurrentModeForTests);
        Assert.Equal(103f, node.X, 3);
    }

    [Fact]
    public void CrossingTheThreshold_ThenReleasing_ReportsTheDrag()
    {
        var (graph, node, host) = PressableNode();
        GraphNodeDragEventArgs? seen = null;
        graph.NodeDragCompleted += (_, e) => seen = e;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.OnMouseMove(140, 130);
        graph.OnMouseUp(MouseButton.Left, 140, 130);

        Assert.NotNull(seen);
        Assert.Equal(100f, seen!.From[0].X, 3);
        Assert.Equal(130f, seen.To[0].X, 3);
        Assert.Equal(130f, node.X, 3);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void EscapeDuringAPendingPress_EndsTheGesture()
    {
        var (graph, node, host) = PressableNode();

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.HandleKeyForTests(0x1B, shift: false); // VK_ESCAPE

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(100f, node.X, 3);
    }

    [Fact]
    public void DeletingDuringAPendingPress_RemovesTheNodeAndEndsTheGesture()
    {
        var (graph, _, host) = PressableNode();

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.HandleKeyForTests(0x2E, shift: false); // VK_DELETE

        Assert.Null(graph.Nodes["a"]);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>
    /// The press holds only a reference, so a node removed between press and threshold must not be
    /// dragged - it is detached, and nothing paints it any more.
    /// </summary>
    [Fact]
    public void ANodeRemovedBeforeTheThreshold_IsNotDragged()
    {
        var (graph, node, host) = PressableNode();

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.Nodes.Remove(node);
        graph.OnMouseMove(140, 130);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(100f, node.X, 3);
    }

    [Fact]
    public void PressingANonDraggableNode_EndsTheGestureAtTheThreshold()
    {
        var (graph, node, host) = PressableNode();
        node.Draggable = false;

        graph.OnHostPressedForTests(host, MouseButton.Left, 10, 10);
        graph.OnMouseMove(140, 130);

        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(100f, node.X, 3);
    }

    /// <summary>
    /// Guards the metric read itself: a zero tolerance would make the faintest jitter a drag, which
    /// is the entire thing the threshold exists to prevent.
    /// </summary>
    [Fact]
    public void TheSystemThresholdIsAtLeastOneLogicalUnit()
    {
        Assert.True(SystemDragThreshold.X >= 1, $"X was {SystemDragThreshold.X}");
        Assert.True(SystemDragThreshold.Y >= 1, $"Y was {SystemDragThreshold.Y}");
    }

    /// <summary>
    /// An application refreshing its model from async data while the user drags is ordinary, and
    /// only the press-pending promotion checked for it. An active drag went on placing a detached
    /// node and then announced the move, putting an object that is not in the graph into the very
    /// undo stream this event exists to feed.
    /// </summary>
    [Fact]
    public void RemovingADraggedNodeMidDrag_CancelsInsteadOfReportingTheMove()
    {
        var graph = TwoNodes();
        var node = graph.Nodes["a"]!;
        GraphNodeDragEventArgs? reported = null;
        graph.NodeDragCompleted += (_, e) => reported = e;

        graph.BeginNodeDragForTests(node, 110, 110);
        graph.OnMouseMove(150, 110);
        graph.Nodes.Remove(node);
        graph.OnMouseUp(MouseButton.Left, 150, 110);

        Assert.Null(reported);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    /// <summary>
    /// The pressed node is the one under the hand. Treating a non-draggable one as a mere member of
    /// the selection let a grab on a pinned node move everything around it while the node itself
    /// stayed put — grabbing one thing and moving another. xyflow does not start the drag at all.
    /// </summary>
    [Fact]
    public void DraggingFromANonDraggableNodeInASelection_MovesNothing()
    {
        var graph = TwoNodes();
        var pinned = graph.Nodes["a"]!;
        var other = graph.Nodes["b"]!;
        pinned.Draggable = false;
        graph.SelectNode(pinned);
        graph.SelectNode(other, additive: true);
        float pinnedX = pinned.X;
        float otherX = other.X;

        graph.BeginNodeDragForTests(pinned, 110, 110);
        graph.OnMouseMove(220, 110);

        Assert.Equal(pinnedX, pinned.X, 3);
        Assert.Equal(otherX, other.X, 3);
    }
}
