namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphWaypointTests
{
    public NodeGraphWaypointTests() => ThemeManager.Initialize();

    private static EdgeRouteContext LeftToRight(params GraphPoint[] waypoints) =>
        new(new GraphPoint(0f, 0f), HandleSide.Right, new GraphPoint(300f, 200f), HandleSide.Left, Waypoints: waypoints);

    [Fact]
    public void StraightRoutesThroughEveryWaypointInOrder()
    {
        var path = StraightEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(100f, 0f), new GraphPoint(100f, 200f)));
        var points = path.Segments.Select(s => s.To).ToArray();
        Assert.Equal(
            [new GraphPoint(0f, 0f), new GraphPoint(100f, 0f), new GraphPoint(100f, 200f), new GraphPoint(300f, 200f)],
            points
        );
    }

    [Fact]
    public void StepBendsOrthogonallyAtEachWaypoint()
    {
        var path = StepEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(150f, 100f)));
        var points = path.Segments.Select(s => s.To).ToList();
        Assert.Contains(new GraphPoint(150f, 100f), points);
        for (int i = 1; i < points.Count; i++)
            Assert.True(
                MathF.Abs(points[i].X - points[i - 1].X) < 0.001f || MathF.Abs(points[i].Y - points[i - 1].Y) < 0.001f,
                "a step segment must be axis-aligned"
            );
    }

    [Fact]
    public void SmoothStepFilletsTheWaypointBends()
    {
        var path = SmoothStepEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(150f, 100f)));
        Assert.True(path.Segments.Count(s => s.Kind == EdgeSegmentKind.ArcTo) >= 2);
    }

    [Fact]
    public void BezierIgnoresWaypoints()
    {
        var with = BezierEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(150f, 100f)));
        var without = BezierEdgeRouter.Instance.Route(LeftToRight());
        Assert.Equal(without.Segments.Count, with.Segments.Count);
        Assert.Equal(without.Segments[1].Control1, with.Segments[1].Control1);
    }

    [Fact]
    public void NoWaypointsRoutesExactlyAsBefore()
    {
        var path = StraightEdgeRouter.Instance.Route(LeftToRight());
        Assert.Equal(2, path.Segments.Count);
    }

    [Fact]
    public void ChangingWaypointsReroutesTheEdge()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        _ = graph.PathFor(edge);
        int rebuilds = graph.EdgeGeometryRebuildCountForTests;

        edge.Waypoints.Add(new GraphPoint(150f, 20f));
        var path = graph.PathFor(edge)!;

        Assert.Equal(rebuilds + 1, graph.EdgeGeometryRebuildCountForTests);
        Assert.Contains(path.Segments, s => s.To == new GraphPoint(150f, 20f));
    }

    [Fact]
    public void APerimeterEndAimsAtTheNearestWaypoint()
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
                Type = "shape",
                Shape = GraphShape.Rectangle,
                EdgeAttachment = EdgeAttachment.Perimeter,
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 100f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                Type = "shape",
                Shape = GraphShape.Rectangle,
                EdgeAttachment = EdgeAttachment.Perimeter,
                X = 300f,
                Y = 0f,
                Width = 100f,
                Height = 100f,
            }
        );
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        edge.Waypoints.Add(new GraphPoint(50f, 300f)); // straight below a's centre

        var start = graph.PathFor(edge)!.Segments[0].To;

        Assert.Equal(50f, start.X, 1);
        Assert.Equal(100f, start.Y, 1); // a's bottom edge, not its right edge
    }

    private static (NodeGraph Graph, GraphEdge Edge) SelectedStraightEdge()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        graph.SelectEdge(edge);
        return (graph, edge);
    }

    [Fact]
    public void ASelectedEdgeOffersAMidpointGrip()
    {
        var (graph, edge) = SelectedStraightEdge();
        // Straight edge from a's out handle (100,25) to b's in handle (300,225): midpoint (200,125).
        var grip = graph.WaypointGripAtForTests(200f, 125f);
        Assert.NotNull(grip);
        Assert.True(grip.Value.IsMidpoint);
        Assert.Same(edge, grip.Value.Edge);
    }

    [Fact]
    public void DraggingAMidpointGripInsertsAWaypointAndRaisesTheEvent()
    {
        var (graph, edge) = SelectedStraightEdge();
        GraphEdgeWaypointsEventArgs? raised = null;
        graph.EdgeWaypointsChanged += (_, e) => raised = e;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        graph.OnMouseMoveForTests(200, 60);
        graph.OnMouseUpForTests(MouseButton.Left, 200, 60);

        var wp = Assert.Single(edge.Waypoints);
        Assert.Equal(200f, wp.X, 1);
        Assert.Equal(60f, wp.Y, 1);
        Assert.NotNull(raised);
        Assert.Empty(raised.From);
        Assert.Single(raised.To);
    }

    [Fact]
    public void DraggingAWaypointGripMovesIt()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));

        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(220, 80);
        graph.OnMouseUpForTests(MouseButton.Left, 220, 80);

        Assert.Equal(new GraphPoint(220f, 80f), edge.Waypoints[0]);
    }

    [Fact]
    public void EscapeRestoresTheWaypointsAndRaisesNothing()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        int raised = 0;
        graph.EdgeWaypointsChanged += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(250, 90);
        graph.HandleKeyForTests(0x1B, shift: false);

        Assert.Equal(new GraphPoint(200f, 60f), edge.Waypoints[0]);
        Assert.Equal(0, raised);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void DoubleClickingAWaypointRemovesIt()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));

        graph.OnMouseDoubleClickForTests(MouseButton.Left, 200, 60);

        Assert.Empty(edge.Waypoints);
    }

    [Fact]
    public void GripsPaintOnlyForSelectedEdges()
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        var idle = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, idle, 800, 600);

        graph.SelectEdge(edge);
        var selected = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, selected, 800, 600);

        // One filled waypoint grip plus two hollow midpoint grips = three more ellipse fills.
        Assert.Equal(idle.Rects.Count(r => r.Op == "FillEllipse") + 3, selected.Rects.Count(r => r.Op == "FillEllipse"));
    }

    [Fact]
    public void ARealDoubleClickRemovesOnceAndLeavesTheGestureClean()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        int raised = 0;
        graph.EdgeWaypointsChanged += (_, _) => raised++;

        // Win32 order: down, up, down (the double-click message also arrives as a press),
        // double-click, a one-pixel jitter, up.
        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseUpForTests(MouseButton.Left, 200, 60);
        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseDoubleClickForTests(MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(201, 61);
        graph.OnMouseUpForTests(MouseButton.Left, 201, 61);

        Assert.Empty(edge.Waypoints);
        Assert.Equal(1, raised);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void LosingCaptureMidWaypointDragPutsTheWaypointBack()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        int raised = 0;
        graph.EdgeWaypointsChanged += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(250, 90);
        Assert.Equal(NodeGraph.InteractionMode.DraggingWaypoint, graph.CurrentModeForTests);

        graph.OnMouseCaptureLost();

        var wp = Assert.Single(edge.Waypoints);
        Assert.Equal(200f, wp.X, 1);
        Assert.Equal(60f, wp.Y, 1);
        Assert.Equal(0, raised);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
    }

    [Fact]
    public void DeletingTheEdgeMidDragCancelsTheGesture()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(200f, 60f));
        int raised = 0;
        graph.EdgeWaypointsChanged += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 60);
        graph.OnMouseMoveForTests(230, 90);
        graph.HandleKeyForTests(0x2E, shift: false);

        Assert.Empty(graph.Edges);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void AClickOnAMidpointGripInsertsNothing()
    {
        var (graph, edge) = SelectedStraightEdge();
        int raised = 0;
        graph.EdgeWaypointsChanged += (_, _) => raised++;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 125);
        graph.OnMouseUpForTests(MouseButton.Left, 200, 125);

        Assert.Empty(edge.Waypoints);
        Assert.Equal(0, raised);
    }

    [Fact]
    public void AWaypointOverANodeIsStillGrabbableFromTheHost()
    {
        var (graph, edge) = SelectedStraightEdge();
        edge.Waypoints.Add(new GraphPoint(350f, 225f)); // inside node b (300..400, 200..250)
        var host = graph.HostFor(graph.Nodes["b"]!)!;

        graph.OnHostPressedForTests(host, MouseButton.Left, 50, 25);

        Assert.Equal(NodeGraph.InteractionMode.DraggingWaypoint, graph.CurrentModeForTests);
    }

    [Fact]
    public void AHiddenEndpointHidesTheGrips()
    {
        var (graph, _) = SelectedStraightEdge();
        graph.Nodes["a"]!.Visible = false;

        Assert.Null(graph.WaypointGripAtForTests(200f, 125f));
    }

    [Fact]
    public void SmoothStepKeepsTheExitOffsetForAWaypointBehindTheSource()
    {
        // Step (no fillet) so the first LineTo lands exactly on the corner rather than 5 units short of it.
        var path = StepEdgeRouter.Instance.Route(LeftToRight(new GraphPoint(-50f, 100f)));
        // The first run after the source is the 20-unit exit to the right, never a reversal.
        Assert.Equal(20f, path.Segments[1].To.X, 1);
        Assert.Equal(0f, path.Segments[1].To.Y, 1);
    }
}
