namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The opt-in reconnect switches the quest canvas uses: ten-unit perimeter dots that take a re-pointed end
/// without ever starting a connection, self-edges by reconnect, a drop reach, and grips set back along the path.</summary>
[Collection("ThemeManager")]
public class NodeGraphReconnectOptionsTests
{
    public NodeGraphReconnectOptionsTests() => ThemeManager.Initialize();

    /// <summary>Ten-unit perimeter dots at y 0..10, as the quest canvas draws locations: a at x 0, b at <paramref name="bX"/>,
    /// c at 400, d at 440; edge e runs a to b, straight, selected.</summary>
    private static NodeGraph Dots(bool acceptsReconnect = true, float bX = 200f)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        foreach (var (id, x) in new[] { ("a", 0f), ("b", bX), ("c", 400f), ("d", 440f) })
            graph.Nodes.Add(Dot(id, x, acceptsReconnect));
        var edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(edge);
        graph.SelectEdge(edge);
        return graph;
    }

    private static GraphNode Dot(string id, float x, bool acceptsReconnect) =>
        new()
        {
            Id = id,
            Type = "shape",
            Shape = GraphShape.Ellipse,
            X = x,
            Y = 0f,
            Width = 10f,
            Height = 10f,
            EdgeAttachment = EdgeAttachment.Perimeter,
            Connectable = false,
            AcceptsReconnect = acceptsReconnect,
        };

    private static GraphEdge Edge(NodeGraph graph) => graph.Edges["e"]!;

    /// <summary>Grabs e's target end where it meets b's outline (200, 5) and releases at a point.</summary>
    private static void DragTargetEndTo(NodeGraph graph, int x, int y)
    {
        graph.OnMouseDownForTests(MouseButton.Left, 200, 5);
        graph.OnMouseMove(x, y);
        graph.OnMouseUp(MouseButton.Left, x, y);
    }

    [Fact]
    public void AnOptedInDotThatIsNotConnectableTakesTheDrop()
    {
        var graph = Dots();
        GraphEdgeReconnectEventArgs? reconnecting = null;
        bool reconnected = false;
        graph.EdgeReconnecting += (_, e) => reconnecting = e;
        graph.EdgeReconnected += (_, _) => reconnected = true;

        DragTargetEndTo(graph, 405, 5);

        Assert.NotNull(reconnecting);
        Assert.Equal("c", reconnecting!.To.TargetId);
        Assert.True(reconnected);
        Assert.Equal("a", Edge(graph).SourceId);
        Assert.Equal("c", Edge(graph).TargetId);
    }

    [Fact]
    public void WithoutTheOptInANonConnectableDotRefusesTheDrop()
    {
        var graph = Dots(acceptsReconnect: false);
        bool raised = false;
        graph.EdgeReconnecting += (_, _) => raised = true;

        DragTargetEndTo(graph, 405, 5);

        Assert.False(raised);
        Assert.Equal("b", Edge(graph).TargetId);
    }

    [Fact]
    public void AnOptedInDotStartsNoConnection()
    {
        var graph = Dots();
        graph.ClearSelection();

        graph.OnMouseDownForTests(MouseButton.Left, 410, 5);
        graph.OnMouseMove(500, 100);

        Assert.False(graph.IsConnectingForTests);
        graph.OnMouseUp(MouseButton.Left, 500, 100);
        Assert.Single(graph.Edges);
    }

    [Fact]
    public void AnOptedInDotPaintsNoConnectGrip()
    {
        var graph = Dots();
        graph.UpdateHover(405, 5);

        Darkraise.Win32UI.Graphics.VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

        Assert.Equal(0, NodeGraphCenterConnectTests.HostOf(graph, "c").HandlePaintCountForTests);
    }

    [Fact]
    public void ASelfReconnectNeedsTheOption()
    {
        var graph = Dots();
        DragTargetEndTo(graph, 5, 5);
        Assert.Equal("b", Edge(graph).TargetId);

        graph.Options.Interaction.AllowSelfReconnect = true;
        graph.SelectEdge(Edge(graph));
        DragTargetEndTo(graph, 5, 5);

        Assert.Equal("a", Edge(graph).SourceId);
        Assert.Equal("a", Edge(graph).TargetId);
    }

    [Fact]
    public void TheDropRadiusReachesPastTheDot()
    {
        var graph = Dots();
        DragTargetEndTo(graph, 415, 5);
        Assert.Equal("b", Edge(graph).TargetId);

        graph.Options.Interaction.ReconnectDropRadius = 12f;
        graph.SelectEdge(Edge(graph));
        DragTargetEndTo(graph, 418, 5);
        Assert.Equal("b", Edge(graph).TargetId);

        graph.SelectEdge(Edge(graph));
        DragTargetEndTo(graph, 415, 5);
        Assert.Equal("c", Edge(graph).TargetId);
    }

    [Fact]
    public void TheNearerDotWinsWithinTheDropRadius()
    {
        var graph = Dots();
        graph.Options.Interaction.ReconnectDropRadius = 30f;

        DragTargetEndTo(graph, 428, 5);

        Assert.Equal("d", Edge(graph).TargetId);
    }

    /// <summary>f overlaps c and is added last, so it is topmost; both contain the release point, and c's centre is
    /// nearer.</summary>
    [Fact]
    public void WithADropRadiusTheNearestCentreWinsOverTheTopmostContainingDot()
    {
        var graph = Dots();
        graph.Nodes.Add(Dot("f", 403f, acceptsReconnect: true));
        graph.Options.Interaction.ReconnectDropRadius = 12f;

        DragTargetEndTo(graph, 404, 5);

        Assert.Equal("c", Edge(graph).TargetId);
    }

    [Fact]
    public void WithADropRadiusTheReleasePointDecidesTheDrop()
    {
        var graph = Dots();
        graph.Options.Interaction.ReconnectDropRadius = 12f;

        graph.OnMouseDownForTests(MouseButton.Left, 200, 5);
        graph.OnMouseMove(405, 5);
        graph.OnMouseUp(MouseButton.Left, 600, 300);

        Assert.Equal("a", Edge(graph).SourceId);
        Assert.Equal("b", Edge(graph).TargetId);
    }

    [Fact]
    public void TheDropRadiusRejectsANegativeOrNonFiniteValue()
    {
        var options = new NodeGraph().Options.Interaction;
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ReconnectDropRadius = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.ReconnectDropRadius = float.NaN);
    }

    private static NodeGraph GripDots(float bX = 200f)
    {
        var graph = Dots(bX: bX);
        graph.Options.Edges.ReconnectGripRadius = 6f;
        graph.Options.Edges.ReconnectGripOffset = 12f;
        return graph;
    }

    private static (int X, int Y) Screen(GraphPoint p) => ((int)MathF.Round(p.X), (int)MathF.Round(p.Y));

    [Fact]
    public void APressAndReleaseInPlaceOnAGripRepointsNothing()
    {
        var graph = GripDots();
        graph.Options.Interaction.ReconnectDropRadius = 12f;
        var neighbour = Dot("f", 185f, acceptsReconnect: true);
        neighbour.Y = 10f;
        graph.Nodes.Add(neighbour);
        bool reconnecting = false;
        graph.EdgeReconnecting += (_, _) => reconnecting = true;
        var (x, y) = Screen(graph.ReconnectGrips(Edge(graph))!.Value.Target);

        graph.OnMouseDownForTests(MouseButton.Left, x, y);
        graph.OnMouseUp(MouseButton.Left, x, y);

        Assert.Equal("b", Edge(graph).TargetId);
        Assert.False(reconnecting);
    }

    [Fact]
    public void GripsSitTheOffsetAlongThePath()
    {
        var graph = GripDots();
        var line = graph.RenderedPolylineFor("e");

        var grips = graph.ReconnectGrips(Edge(graph));

        Assert.NotNull(grips);
        Assert.Equal(line[0].X + 12f, grips!.Value.Source.X, 3);
        Assert.Equal(line[^1].X - 12f, grips.Value.Target.X, 3);
        Assert.Equal(5f, grips.Value.Target.Y, 3);
    }

    [Fact]
    public void APressOnTheTargetGripBeginsTheReconnect()
    {
        var graph = GripDots();
        var (x, y) = Screen(graph.ReconnectGrips(Edge(graph))!.Value.Target);

        graph.OnMouseDownForTests(MouseButton.Left, x, y);

        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    [Fact]
    public void WithAGripOffsetThePlainEndpointNoLongerGrabs()
    {
        var graph = GripDots();

        graph.OnMouseDownForTests(MouseButton.Left, 200, 5);

        Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    [Fact]
    public void APressOnTheDotBodyThroughItsHostMovesNoEnd()
    {
        var graph = GripDots();

        NodeGraphCenterConnectTests.PressAt(graph, "b", 205f, 5f);

        Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    /// <summary>With b at x 16 the path a to b runs 10..16, so both grips clamp to a third of its 6 units and their discs
    /// reach into b; a press inside b arrives through b's host, and the target end is tested first.</summary>
    [Fact]
    public void AGripOverlappingTheDotGrabsThroughTheHostAndTheTargetEndWins()
    {
        var graph = GripDots(bX: 16f);

        NodeGraphCenterConnectTests.PressAt(graph, "b", 17f, 5f);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        graph.OnMouseMove(405, 5);
        graph.OnMouseUp(MouseButton.Left, 405, 5);

        Assert.Equal("a", Edge(graph).SourceId);
        Assert.Equal("c", Edge(graph).TargetId);
    }

    /// <summary>Legs 28.8 units long, so both grips sit 12 along their leg, about 11.7 apart: each press lands within
    /// its own grip's radius of 6 and outside the other's.</summary>
    [Fact]
    public void ASelfEdgeWithALoopRouterHasTwoSeparateGrips()
    {
        var graph = GripDots();
        var loop = new GraphEdge
        {
            Id = "loop",
            SourceId = "c",
            TargetId = "c",
            CustomRouter = new TestLoopRouter(new GraphPoint(405f, 5f)),
        };
        graph.Edges.Add(loop);
        graph.SelectEdge(loop);

        var grips = graph.ReconnectGrips(loop);

        Assert.NotNull(grips);
        Assert.True(
            grips!.Value.Target.X - grips.Value.Source.X > 10f,
            $"grips at {grips.Value.Source} and {grips.Value.Target}"
        );
        var (sx, sy) = Screen(grips.Value.Source);
        var (tx, ty) = Screen(grips.Value.Target);
        Assert.Equal<(GraphEdge, bool)?>((loop, false), graph.ReconnectTargetAt(sx, sy));
        Assert.Equal<(GraphEdge, bool)?>((loop, true), graph.ReconnectTargetAt(tx, ty));

        graph.OnMouseDownForTests(MouseButton.Left, sx, sy);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        graph.CancelActiveGestureForTests();
        graph.SelectEdge(loop);
        graph.OnMouseDownForTests(MouseButton.Left, tx, ty);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    /// <summary>Two subpaths, 60 and 6 units: the target grip sits 12 back from the end of the painted line, at
    /// (100, 154), not on the unpainted jump between the subpaths.</summary>
    [Fact]
    public void GripsWalkThePaintedSegmentsAndSkipTheGapBetweenSubpaths()
    {
        var graph = GripDots();
        Edge(graph).CustomRouter = new TestTwoPieceRouter();

        var grips = graph.ReconnectGrips(Edge(graph));

        Assert.NotNull(grips);
        Assert.Equal(100f, grips!.Value.Source.X, 3);
        Assert.Equal(112f, grips.Value.Source.Y, 3);
        Assert.Equal(100f, grips.Value.Target.X, 3);
        Assert.Equal(154f, grips.Value.Target.Y, 3);
    }

    [Fact]
    public void EverySelectedEdgePaintsTwoGripDiscsAndNoneWhileReconnecting()
    {
        var graph = GripDots();
        var second = new GraphEdge
        {
            Id = "e2",
            SourceId = "c",
            TargetId = "d",
            Routing = GraphEdgeRouting.Straight,
        };
        graph.Edges.Add(second);
        graph.SelectEdge(second, additive: true);

        var ctx = new RecordingDrawingContext();
        graph.OnPaintForeground(ctx, new Rectangle(0, 0, 800, 600));

        foreach (var edge in new[] { Edge(graph), second })
        {
            var grips = graph.ReconnectGrips(edge)!.Value;
            Assert.Equal(1, DiscsAt(ctx, grips.Source));
            Assert.Equal(1, DiscsAt(ctx, grips.Target));
        }

        var moving = graph.ReconnectGrips(Edge(graph))!.Value;
        var (x, y) = Screen(moving.Target);
        graph.OnMouseDownForTests(MouseButton.Left, x, y);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        var during = new RecordingDrawingContext();
        graph.OnPaintForeground(during, new Rectangle(0, 0, 800, 600));

        Assert.Equal(0, DiscsAt(during, moving.Source));
        Assert.Equal(0, DiscsAt(during, moving.Target));
    }

    /// <summary>Filled ellipses centred on a graph point (zoom 1 at the origin, so graph and screen agree).</summary>
    private static int DiscsAt(RecordingDrawingContext ctx, GraphPoint at) =>
        ctx.Rects.Count(r =>
            r.Op == "FillEllipse" && MathF.Abs(r.X + r.W / 2f - at.X) < 0.5f && MathF.Abs(r.Y + r.H / 2f - at.Y) < 0.5f
        );

    [Fact]
    public void AGripOffsetNeedsARadiusFirst()
    {
        var edges = new NodeGraph().Options.Edges;
        Assert.Throws<InvalidOperationException>(() => edges.ReconnectGripOffset = 12f);
        edges.ReconnectGripRadius = 6f;
        edges.ReconnectGripOffset = 12f;
        Assert.Throws<InvalidOperationException>(() => edges.ReconnectGripRadius = 0f);
        Assert.Throws<ArgumentOutOfRangeException>(() => edges.ReconnectGripOffset = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => edges.ReconnectGripRadius = float.PositiveInfinity);
    }

    [Fact]
    public void OnlySelectedReconnectableEdgesPaintGripsAndOnlyWithAnOffset()
    {
        var graph = Dots();
        Assert.Empty(graph.ReconnectGripEdges());

        graph.Options.Edges.ReconnectGripRadius = 6f;
        graph.Options.Edges.ReconnectGripOffset = 12f;
        Assert.Equal(new[] { Edge(graph) }, graph.ReconnectGripEdges());

        Edge(graph).Reconnectable = false;
        Assert.Empty(graph.ReconnectGripEdges());
        Edge(graph).Reconnectable = true;
        graph.ClearSelection();
        Assert.Empty(graph.ReconnectGripEdges());
    }

    [Fact]
    public void ReconnectingEdgeNamesTheEdgeInFlightAndItsGripsStopPainting()
    {
        var graph = GripDots();
        Assert.Null(graph.ReconnectingEdge);
        var (x, y) = Screen(graph.ReconnectGrips(Edge(graph))!.Value.Target);

        graph.OnMouseDownForTests(MouseButton.Left, x, y);

        Assert.Same(Edge(graph), graph.ReconnectingEdge);
        Assert.Empty(graph.ReconnectGripEdges());
        graph.OnMouseUp(MouseButton.Left, 300, 300);
        Assert.Null(graph.ReconnectingEdge);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AModifierPressOnASetBackGripIsLeftToSelection(bool shift, bool control)
    {
        var graph = GripDots();
        var (x, y) = Screen(graph.ReconnectGrips(Edge(graph))!.Value.Target);

        graph.OnMouseDownForTests(MouseButton.Left, x, y, shift: shift, control: control);

        Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        if (control)
            Assert.Empty(graph.SelectedEdges);
        else
        {
            Assert.Equal(new[] { Edge(graph) }, graph.SelectedEdges);
            Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        }
    }

    /// <summary>With b at x 16 the target grip's disc reaches into b (see the overlapping-grip test above), so this press
    /// arrives through b's host, which must read Shift as well as Ctrl.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AModifierPressOnASetBackGripThroughTheHostIsLeftToSelection(bool shift, bool control)
    {
        var graph = GripDots(bX: 16f);
        var host = NodeGraphCenterConnectTests.HostOf(graph, "b");
        var b = graph.Nodes["b"]!;

        graph.OnHostPressedForTests(host, MouseButton.Left, 17 - host.X, 5 - host.Y, control: control, shift: shift);

        Assert.NotEqual(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        if (control)
        {
            Assert.Contains(b, graph.SelectedNodes);
            Assert.Equal(new[] { Edge(graph) }, graph.SelectedEdges);
        }
        else
        {
            // The path a to b is only 6 units long, so this press also lands on the selected edge's midpoint grip.
            // Only Ctrl skips the waypoint grips, so Shift starts a waypoint drag, as the same press off the grip would.
            Assert.Empty(graph.SelectedNodes);
            Assert.Equal(new[] { Edge(graph) }, graph.SelectedEdges);
            Assert.Equal(NodeGraph.InteractionMode.DraggingWaypoint, graph.CurrentModeForTests);
        }
    }

    [Fact]
    public void WithoutAGripOffsetAControlPressStillReconnects()
    {
        var graph = Dots();

        graph.OnMouseDownForTests(MouseButton.Left, 200, 5, control: true);

        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
    }

    [Fact]
    public void ADoubleClickOnAGripEndsTheReconnectBeforeOpeningTheEdge()
    {
        var graph = GripDots();
        GraphEdge? opened = null;
        NodeGraph.InteractionMode? modeWhenOpened = null;
        bool? capturedWhenOpened = null;
        graph.EdgeActivated += (_, e) =>
        {
            opened = e.Edge;
            modeWhenOpened = graph.CurrentModeForTests;
            capturedWhenOpened = graph.HasMouseCapture;
        };
        var (x, y) = Screen(graph.ReconnectGrips(Edge(graph))!.Value.Target);
        graph.OnMouseDownForTests(MouseButton.Left, x, y);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);
        Assert.True(graph.HasMouseCapture);

        graph.OnMouseDoubleClick(MouseButton.Left, x, y);

        Assert.Same(Edge(graph), opened);
        Assert.Equal(NodeGraph.InteractionMode.None, modeWhenOpened);
        Assert.False(capturedWhenOpened);
        Assert.Null(graph.ReconnectingEdge);
    }

    /// <summary>A waypoint under the target grip: the press starts a reconnect (the grip wins the press), and the
    /// double-click that removes the waypoint must end that reconnect too, not only a waypoint drag.</summary>
    [Fact]
    public void ADoubleClickThatRemovesAWaypointUnderAGripEndsTheReconnect()
    {
        var graph = GripDots();
        Edge(graph).Waypoints.Add(graph.ReconnectGrips(Edge(graph))!.Value.Target);
        var (x, y) = Screen(graph.ReconnectGrips(Edge(graph))!.Value.Target);
        graph.OnMouseDownForTests(MouseButton.Left, x, y);
        Assert.Equal(NodeGraph.InteractionMode.Reconnecting, graph.CurrentModeForTests);

        graph.OnMouseDoubleClick(MouseButton.Left, x, y);

        Assert.Empty(Edge(graph).Waypoints);
        Assert.Equal(NodeGraph.InteractionMode.None, graph.CurrentModeForTests);
        Assert.False(graph.HasMouseCapture);
        Assert.Null(graph.ReconnectingEdge);
        Assert.Equal("b", Edge(graph).TargetId);
    }

    /// <summary>A teardrop under a dot, legs 10 units either side of its centre and apex 30 units below, as the quest
    /// canvas's loop router draws a self-jump; the routing context is ignored.</summary>
    private sealed class TestLoopRouter(GraphPoint centre) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(centre.X - 10f, centre.Y + 3f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(centre.X, centre.Y + 30f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(centre.X + 10f, centre.Y + 3f)));
            return path;
        }
    }

    /// <summary>(100, 100) to (100, 160), then a separate subpath (200, 160) to (200, 154); the context is ignored.</summary>
    private sealed class TestTwoPieceRouter : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(100f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(100f, 160f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(200f, 160f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(200f, 154f)));
            return path;
        }
    }
}
