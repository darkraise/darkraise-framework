namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphGeometryValidatorTests
{
    public NodeGraphGeometryValidatorTests() => ThemeManager.Initialize();

    [Theory]
    [MemberData(nameof(ObstacleStyles))]
    public void EveryRenderedStyleReportsTheMiddleObstacle(GraphEdgeRouting routing, IEdgeRouter? customRouter)
    {
        var graph = ObstacleGraph(routing, customRouter);

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.EdgeNodeIntersections);
        Assert.Contains(
            metrics.Issues,
            i => i.Kind == GraphGeometryIssueKind.EdgeNode && i.PrimaryId == "e" && i.SecondaryId == "middle"
        );
        Assert.Same(metrics, graph.LastGeometryMetrics);
    }

    public static IEnumerable<object?[]> ObstacleStyles()
    {
        yield return [GraphEdgeRouting.Straight, null];
        yield return [GraphEdgeRouting.SmoothStep, null];
        yield return [GraphEdgeRouting.Bezier, StraightEdgeRouter.Instance];
    }

    [Fact]
    public void ReportsNodeAndPresentationFootprintOverlapsSeparately()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 80f, 0f));
        graph.Nodes.Add(Node("c", 300f, 0f, new GraphRect(-170f, 0f, 200f, 40f)));

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.NodeOverlaps);
        Assert.Equal(2, metrics.FootprintOverlaps);
        Assert.Equal(
            [
                (GraphGeometryIssueKind.NodeNode, "a", "b"),
                (GraphGeometryIssueKind.FootprintFootprint, "a", "b"),
                (GraphGeometryIssueKind.FootprintFootprint, "b", "c"),
            ],
            metrics.Issues.Select(i => (i.Kind, i.PrimaryId, i.SecondaryId))
        );
    }

    [Theory]
    [InlineData(128f)]
    [InlineData(-128f)]
    public void IndexedNodeBroadPhaseMatchesEpsilonPredicateAcrossCellBoundariesMutation(float boundary)
    {
        float lowerEdge = boundary - 0.00004f;
        float upperEdge = boundary + 0.00004f;
        var graph = Graph();
        GraphNode lower = Node("lower", 0f, lowerEdge - 10f, new GraphRect(0f, 0f, 20f, 10f));
        lower.Width = 20f;
        lower.Height = 10f;
        GraphNode upper = Node("upper", 0f, upperEdge, new GraphRect(0f, 0f, 20f, 10f));
        upper.Width = 20f;
        upper.Height = 10f;
        graph.Nodes.Add(lower);
        graph.Nodes.Add(upper);

        GraphGeometryMetrics metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.NodeOverlaps);
        Assert.Equal(1, metrics.FootprintOverlaps);
    }

    [Theory]
    [InlineData(128f)]
    [InlineData(-128f)]
    public void IndexedEdgeNodeBroadPhaseMatchesExactPredicateAcrossCellBoundariesMutation(float boundary)
    {
        float lowerEdge = boundary - 0.00004f;
        float upperEdge = boundary + 0.00004f;
        var obstacle = new GraphRect(0f, 0f, 20f, 10f);
        var graph = Graph();
        graph.Nodes.Add(Node("source", 300f, 0f));
        graph.Nodes.Add(Node("middle", 0f, lowerEdge - 10f, obstacle));
        graph.Nodes.Add(Node("target", 500f, 0f));
        graph.Edges.Add(
            Edge(
                "e",
                "source",
                "target",
                GraphEdgeRouting.Bezier,
                new FixedLineRouter(new GraphPoint(0f, upperEdge), new GraphPoint(20f, upperEdge))
            )
        );
        Assert.True(
            GraphGeometry.SegmentIntersectsRect(
                new GraphPoint(0f, upperEdge),
                new GraphPoint(20f, upperEdge),
                new GraphRect(0f, lowerEdge - 10f, 20f, 10f)
            )
        );

        GraphGeometryMetrics metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.EdgeNodeIntersections);
    }

    [Theory]
    [InlineData(128f)]
    [InlineData(-128f)]
    public void IndexedEdgeContactsMatchExhaustivePredicatesAcrossCellBoundariesMutation(float boundary)
    {
        float lowerEdge = boundary - 0.00004f;
        float upperEdge = boundary + 0.00004f;
        AssertContact(
            new GraphPoint(0f, lowerEdge),
            new GraphPoint(100f, lowerEdge),
            new GraphPoint(0f, upperEdge),
            new GraphPoint(100f, upperEdge),
            SegmentIntersectionKind.CollinearOverlap,
            expectBridge: false
        );
        AssertContact(
            new GraphPoint(0f, lowerEdge),
            new GraphPoint(100f, lowerEdge),
            new GraphPoint(50f, upperEdge),
            new GraphPoint(50f, upperEdge + 20f),
            SegmentIntersectionKind.EndpointOnInterior,
            expectBridge: true
        );
        AssertContact(
            new GraphPoint(0f, boundary),
            new GraphPoint(100f, boundary),
            new GraphPoint(50f, boundary - 20f),
            new GraphPoint(50f, boundary + 20f),
            SegmentIntersectionKind.Proper,
            expectBridge: true
        );

        static void AssertContact(
            GraphPoint a,
            GraphPoint b,
            GraphPoint c,
            GraphPoint d,
            SegmentIntersectionKind expected,
            bool expectBridge
        )
        {
            Assert.Equal(expected, GraphGeometry.IntersectSegments(a, b, c, d));
            var graph = RoutedPair(new FixedLineRouter(a, b), new FixedLineRouter(c, d));
            graph.Edges["e2"]!.IsResidualRoute = expectBridge;

            GraphGeometryMetrics metrics = graph.ValidateGeometry();

            Assert.Equal(expected == SegmentIntersectionKind.CollinearOverlap ? 1 : 0, metrics.EdgeOverlaps);
            Assert.Equal(expected == SegmentIntersectionKind.CollinearOverlap ? 0 : 1, metrics.Crossings);
            Assert.Equal(expectBridge ? 1 : 0, GraphGeometryValidator.BuildRenderedBridges(graph, 6f).Count);
        }
    }

    [Fact]
    public void ReportsCollinearInteriorEdgeOverlap()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 200f)),
            new FixedLineRouter(new(50f, 200f), new(150f, 200f))
        );

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.EdgeOverlaps);
        Assert.Contains(
            metrics.Issues,
            i => i.Kind == GraphGeometryIssueKind.EdgeOverlap && i.PrimaryId == "e1" && i.SecondaryId == "e2"
        );
    }

    [Fact]
    public void ReportsAnObstacleHitAfterAnEarlierSegmentOnlyPassedItsBroadPhase()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("source", 300f, 0f));
        graph.Nodes.Add(Node("middle", 40f, 70f, new GraphRect(0f, 0f, 20f, 10f)));
        graph.Nodes.Add(Node("target", 500f, 0f));
        graph.Edges.Add(
            Edge(
                "e",
                "source",
                "target",
                GraphEdgeRouting.Bezier,
                new FixedPolylineRouter(new(0f, 0f), new(100f, 100f), new(50f, 75f))
            )
        );

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.EdgeNodeIntersections);
        Assert.Contains(
            metrics.Issues,
            i => i.Kind == GraphGeometryIssueKind.EdgeNode && i.PrimaryId == "e" && i.SecondaryId == "middle"
        );
    }

    /// <summary>Two edges a planar embedding accepted must not cross. That crossing is a broken
    /// embedding, so it is reported rather than hidden under a jump.</summary>
    [Fact]
    public void ReportsAnUnmarkedProperCrossingBetweenTwoAcceptedRoutes()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 300f)),
            new FixedLineRouter(new(0f, 300f), new(100f, 200f))
        );
        graph.Edges["e1"]!.IsPlanarAcceptedRoute = true;
        graph.Edges["e2"]!.IsPlanarAcceptedRoute = true;

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.UnmarkedCrossings);
        Assert.Contains(
            metrics.Issues,
            i => i.Kind == GraphGeometryIssueKind.UnmarkedCrossing && i.PrimaryId == "e1" && i.SecondaryId == "e2"
        );
    }

    /// <summary>A layout that publishes no planarity classification claims nothing about which
    /// crossings were avoidable, so every crossing it draws is a retained proper crossing and earns
    /// a jump. Hierarchical and Tree publish no classification, and without this their drawings are
    /// refused for crossings they were never given a way to mark.</summary>
    /// <summary>An unmarked crossing is a broken promise. A layout that classified nothing made no
    /// promise, so its crossings are ordinary drawing rather than defects - otherwise Hierarchical
    /// and Tree are refused for crossings they were never given any way to mark.</summary>
    [Fact]
    public void ACrossingIsNotUnmarkedWhenNoRouteClaimsPlanarity()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 300f)),
            new FixedLineRouter(new(0f, 300f), new(100f, 200f))
        );

        GraphGeometryMetrics metrics = graph.ValidateGeometry();

        Assert.Equal((1, 0, 0), (metrics.Crossings, metrics.Bridges, metrics.UnmarkedCrossings));
        Assert.DoesNotContain(metrics.Issues, i => i.Kind == GraphGeometryIssueKind.UnmarkedCrossing);
    }

    /// <summary>The claim is per graph, not per edge: once any route is classified the promise is
    /// live, and an unclassified edge crossing an accepted one is still reported.</summary>
    [Fact]
    public void ACrossingIsUnmarkedOnceAnyRouteClaimsPlanarity()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 300f)),
            new FixedLineRouter(new(0f, 300f), new(100f, 200f))
        );
        graph.Edges["e1"]!.IsPlanarAcceptedRoute = true;

        GraphGeometryMetrics metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.UnmarkedCrossings);
        Assert.Contains(metrics.Issues, i => i.Kind == GraphGeometryIssueKind.UnmarkedCrossing);
    }

    [Fact]
    public void RenderedBridgeUsesTheRobustShortSegmentContactUnderReversalMutation()
    {
        var horizontal = (A: new GraphPoint(0f, 0f), B: new GraphPoint(0.04f, 0f));
        var vertical = (A: new GraphPoint(0.02f, -0.001f), B: new GraphPoint(0.02f, 0.001f));
        Assert.Equal(
            SegmentIntersectionKind.Proper,
            GraphGeometry.IntersectSegments(horizontal.A, horizontal.B, vertical.A, vertical.B)
        );

        GraphPoint? canonical = null;
        foreach (bool reverseHorizontal in new[] { false, true })
        foreach (bool reverseVertical in new[] { false, true })
        foreach (bool reverseInsertion in new[] { false, true })
        {
            var h = reverseHorizontal ? (horizontal.B, horizontal.A) : horizontal;
            var v = reverseVertical ? (vertical.B, vertical.A) : vertical;
            NodeGraph graph = ShortCrossingGraph(h, v, reverseInsertion);

            GraphBridge bridge = Assert.Single(GraphGeometryValidator.BuildRenderedBridges(graph, 6f));

            Assert.True(float.IsFinite(bridge.At.X) && float.IsFinite(bridge.At.Y));
            Assert.Equal(0.02f, bridge.At.X, 6);
            Assert.Equal(0f, bridge.At.Y, 6);
            canonical ??= bridge.At;
            Assert.Equal(canonical.Value, bridge.At);
        }
    }

    // Production mutation caught: validator contact coalescing by rounded At merges these two
    // physically distinct crossings, so one of their two identical display bridge marks is stale.
    [Fact]
    public void RenderedBridgesRetainTwoExactContactsWithOneToOneMarksMutation()
    {
        GraphPoint x0y0 = new(Float(1199570954), Float(1199570954));
        float unit = MathF.BitIncrement(x0y0.X) - x0y0.X;
        var a = new GraphPoint(x0y0.X - (3f * unit), x0y0.Y);
        var b = new GraphPoint(x0y0.X + unit, x0y0.Y + unit);
        var e = new GraphPoint(x0y0.X - (2f * unit), x0y0.Y);
        var c = x0y0;
        var d = new GraphPoint(x0y0.X, x0y0.Y + unit);
        IReadOnlyList<GraphBridge>? canonical = null;

        foreach (bool reversePolyline in new[] { false, true })
        foreach (bool reverseLine in new[] { false, true })
        foreach (bool reverseInsertion in new[] { false, true })
        {
            GraphPoint[] polyline = reversePolyline ? [e, b, a] : [a, b, e];
            GraphPoint[] line = reverseLine ? [d, c] : [c, d];
            var graph = Graph();
            graph.Nodes.Add(Node("a", 300f, 0f));
            graph.Nodes.Add(Node("b", 500f, 0f));
            graph.Nodes.Add(Node("c", 300f, 100f));
            graph.Nodes.Add(Node("d", 500f, 100f));
            GraphEdge accepted = Edge("e1", "a", "b", GraphEdgeRouting.Bezier, new FixedPolylineRouter(polyline));
            accepted.IsPlanarAcceptedRoute = true;
            GraphEdge residual = Edge("e2", "c", "d", GraphEdgeRouting.Bezier, new FixedLineRouter(line[0], line[1]));
            residual.IsResidualRoute = true;
            if (reverseInsertion)
            {
                graph.Edges.Add(residual);
                graph.Edges.Add(accepted);
            }
            else
            {
                graph.Edges.Add(accepted);
                graph.Edges.Add(residual);
            }

            IReadOnlyList<GraphBridge> bridges = GraphGeometryValidator.BuildRenderedBridges(graph, 6f);
            Assert.Equal(2, bridges.Count);
            Assert.Equal(bridges[0], bridges[1]);
            canonical ??= bridges;
            Assert.Equal(canonical, bridges);

            graph.Edges[bridges[0].OverEdgeId]!.BridgeMarks = bridges;
            GraphGeometryMetrics metrics = graph.ValidateGeometry();
            Assert.Equal((2, 2, 0), (metrics.Crossings, metrics.Bridges, metrics.UnmarkedCrossings));
        }

        static float Float(int bits) => BitConverter.Int32BitsToSingle(bits);
    }

    // Production mutation caught: treating every segment encounter as a new contact publishes two
    // bridges when adjacent polyline segments meet the same other edge at their shared vertex.
    [Fact]
    public void SharedPolylineVertexContactIsCoalescedOnceMutation()
    {
        var graph = RoutedPair(
            new FixedPolylineRouter(new(-1f, 0f), new(0f, 0f), new(1f, 0f)),
            new FixedLineRouter(new(0f, -1f), new(0f, 1f))
        );
        graph.Edges["e2"]!.IsResidualRoute = true;

        GraphBridge bridge = Assert.Single(GraphGeometryValidator.BuildRenderedBridges(graph, 6f));
        graph.Edges[bridge.OverEdgeId]!.BridgeMarks = [bridge];
        GraphGeometryMetrics metrics = graph.ValidateGeometry();

        Assert.Equal((1, 1, 0), (metrics.Crossings, metrics.Bridges, metrics.UnmarkedCrossings));
    }

    [Fact]
    public void ValidatorRejectsAShortSegmentEndpointBridgeMutation()
    {
        var horizontal = (A: new GraphPoint(0f, 0f), B: new GraphPoint(0.04f, 0f));
        var vertical = (A: new GraphPoint(0.02f, -0.001f), B: new GraphPoint(0.02f, 0.001f));
        NodeGraph graph = ShortCrossingGraph(horizontal, vertical, reverseInsertion: false);
        graph.Edges["e1"]!.BridgeMarks = [new GraphBridge("e1", "e2", horizontal.B, 6f)];

        GraphGeometryMetrics metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.Crossings);
        Assert.True(metrics.UnmarkedCrossings > 0);
        Assert.Contains(
            metrics.Issues,
            issue =>
                issue.Kind == GraphGeometryIssueKind.UnmarkedCrossing
                && MathF.Abs(issue.At.X - 0.02f) <= 0.000001f
                && MathF.Abs(issue.At.Y) <= 0.000001f
        );
    }

    [Fact]
    public void ReportsEndpointOnInteriorAsAnUnmarkedCrossing()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 200f)),
            new FixedLineRouter(new(50f, 100f), new(50f, 200f))
        );
        graph.Edges["e1"]!.IsPlanarAcceptedRoute = true;

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.UnmarkedCrossings);
        Assert.Contains(
            metrics.Issues,
            i => i.Kind == GraphGeometryIssueKind.UnmarkedCrossing && i.PrimaryId == "e1" && i.SecondaryId == "e2"
        );
    }

    [Fact]
    public void ExemptsEdgesThatActuallyShareAnEndpoint()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 300f, -100f));
        graph.Nodes.Add(Node("c", 300f, 100f));
        graph.Edges.Add(Edge("e1", "a", "b", GraphEdgeRouting.Straight));
        graph.Edges.Add(Edge("e2", "a", "c", GraphEdgeRouting.Straight));

        var metrics = graph.ValidateGeometry();

        Assert.Equal(0, metrics.EdgeOverlaps);
        Assert.Equal(0, metrics.Crossings);
        Assert.Equal(0, metrics.UnmarkedCrossings);
        Assert.Empty(metrics.Issues);
    }

    [Fact]
    public void CustomCubicValidationUsesThePaintedTessellation()
    {
        var graph = FixedRouteGraph(
            new CubicRouter(new(0f, 0f), new(0f, 100f), new(100f, 100f), new(100f, 0f)),
            new GraphRect(45f, 70f, 10f, 10f)
        );

        var rendered = graph.RenderedPathFor(graph.Edges["e"]!);
        var metrics = graph.ValidateGeometry();

        Assert.NotEmpty(rendered.Segments);
        Assert.Equal(1, metrics.EdgeNodeIntersections);
    }

    [Fact]
    public void SmoothArcValidationUsesThePaintedTessellation()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("source", 0f, 0f));
        graph.Nodes.Add(Node("middle", 120f, 15f, new GraphRect(0f, 0f, 10f, 10f)));
        graph.Nodes.Add(Node("target", 200f, 4f));
        graph.Edges.Add(Edge("e", "source", "target", GraphEdgeRouting.SmoothStep));

        var rendered = graph.RenderedPathFor(graph.Edges["e"]!);
        var metrics = graph.ValidateGeometry();

        Assert.True(rendered.Segments.Count > 2, "the smooth-step fillet must be tessellated for painting and validation");
        Assert.Equal(1, metrics.EdgeNodeIntersections);
    }

    [Fact]
    public void MoveToStartsANewSubpathInsteadOfCreatingAPhantomContact()
    {
        var graph = FixedRouteGraph(
            new MultiMoveRouter(new(0f, 200f), new(100f, 200f), new(0f, 300f), new(100f, 300f)),
            new GraphRect(45f, 245f, 10f, 10f)
        );

        var rendered = graph.RenderedPathFor(graph.Edges["e"]!);
        var metrics = graph.ValidateGeometry();

        Assert.Equal(2, rendered.Segments.Count);
        Assert.True(rendered.Segments[1].StartsSubpath);
        Assert.Equal(0, metrics.EdgeNodeIntersections);
    }

    [Fact]
    public void CoalescesAVertexCrossingIntoOneLogicalContact()
    {
        var graph = RoutedPair(
            new FixedPolylineRouter(new(0f, 200f), new(50f, 200f), new(100f, 200f)),
            new FixedLineRouter(new(50f, 100f), new(50f, 300f))
        );

        // Claimed, so the coalescing is observable on the unmarked count too: one logical contact
        // must raise one issue, not one per touching segment.
        graph.Edges["e1"]!.IsPlanarAcceptedRoute = true;

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.UnmarkedCrossings);
    }

    [Fact]
    public void CoalescesSplitCollinearRunsIntoOneLogicalOverlap()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 200f)),
            new FixedPolylineRouter(new(25f, 200f), new(50f, 200f), new(75f, 200f))
        );

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.EdgeOverlaps);
    }

    [Fact]
    public void RetainsSeparatePhysicalContactsBetweenTheSameTwoEdges()
    {
        var graph = RoutedPair(
            new FixedPolylineRouter(new(0f, 100f), new(100f, 100f), new(0f, 300f)),
            new FixedLineRouter(new(50f, 50f), new(50f, 350f))
        );
        graph.Edges["e1"]!.IsPlanarAcceptedRoute = true;

        var metrics = graph.ValidateGeometry();

        Assert.Equal(2, metrics.Crossings);
        Assert.Equal(2, metrics.UnmarkedCrossings);
    }

    [Fact]
    public void SkipsZeroLengthRenderedSegments()
    {
        var graph = RoutedPair(
            new FixedPolylineRouter(new(0f, 200f), new(0f, 200f), new(100f, 200f)),
            new FixedLineRouter(new(50f, 100f), new(50f, 300f))
        );

        var rendered = graph.RenderedPathFor(graph.Edges["e1"]!);
        var metrics = graph.ValidateGeometry();

        Assert.Single(rendered.Segments);
        Assert.Equal(1, metrics.Crossings);
    }

    [Theory]
    [MemberData(nameof(GeometryMutations))]
    public void GeometryMutationsClearTheCachedMetrics(Action<NodeGraph> mutate)
    {
        var graph = BasicGraph();
        Assert.NotNull(graph.ValidateGeometry());

        mutate(graph);

        Assert.Null(graph.LastGeometryMetrics);
    }

    public static IEnumerable<object[]> GeometryMutations()
    {
        yield return [new Action<NodeGraph>(graph => graph.Nodes["source"]!.X += 1f)];
        yield return [new Action<NodeGraph>(graph => graph.Nodes["middle"]!.Visible = false)];
        yield return [new Action<NodeGraph>(graph => graph.Nodes.Add(Node("added", 500f, 200f)))];
        yield return [new Action<NodeGraph>(graph => graph.Nodes.Remove(graph.Nodes["middle"]!))];
        yield return
        [
            new Action<NodeGraph>(graph => graph.Edges.Add(Edge("added-edge", "source", "target", GraphEdgeRouting.Straight))),
        ];
        yield return [new Action<NodeGraph>(graph => graph.Edges.Remove(graph.Edges["e"]!))];
        yield return [new Action<NodeGraph>(graph => graph.Edges["e"]!.CustomRouter = StraightEdgeRouter.Instance)];
        yield return [new Action<NodeGraph>(graph => graph.Edges["e"]!.Waypoints.Add(new GraphPoint(200f, 100f)))];
    }

    private static NodeGraph ObstacleGraph(GraphEdgeRouting routing, IEdgeRouter? customRouter)
    {
        var graph = Graph();
        graph.Nodes.Add(Node("source", 0f, 0f));
        graph.Nodes.Add(Node("middle", 150f, 0f));
        graph.Nodes.Add(Node("target", 300f, 0f));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "source",
                TargetId = "target",
                Routing = routing,
                CustomRouter = customRouter,
            }
        );
        return graph;
    }

    private static NodeGraph BasicGraph() => ObstacleGraph(GraphEdgeRouting.Straight, null);

    private static NodeGraph FixedRouteGraph(IEdgeRouter router, GraphRect obstacle)
    {
        var graph = Graph();
        graph.Nodes.Add(Node("source", 300f, 0f));
        graph.Nodes.Add(Node("middle", obstacle.X, obstacle.Y, new GraphRect(0f, 0f, obstacle.Width, obstacle.Height)));
        graph.Nodes.Add(Node("target", 500f, 0f));
        graph.Edges.Add(Edge("e", "source", "target", GraphEdgeRouting.Bezier, router));
        return graph;
    }

    private static NodeGraph RoutedPair(IEdgeRouter first, IEdgeRouter second)
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 300f, 0f));
        graph.Nodes.Add(Node("b", 500f, 0f));
        graph.Nodes.Add(Node("c", 300f, 100f));
        graph.Nodes.Add(Node("d", 500f, 100f));
        graph.Edges.Add(Edge("e1", "a", "b", GraphEdgeRouting.Bezier, first));
        graph.Edges.Add(Edge("e2", "c", "d", GraphEdgeRouting.Bezier, second));
        return graph;
    }

    private static NodeGraph ShortCrossingGraph(
        (GraphPoint A, GraphPoint B) horizontal,
        (GraphPoint A, GraphPoint B) vertical,
        bool reverseInsertion
    )
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 300f, 0f));
        graph.Nodes.Add(Node("b", 500f, 0f));
        graph.Nodes.Add(Node("c", 300f, 100f));
        graph.Nodes.Add(Node("d", 500f, 100f));
        GraphEdge accepted = Edge("e1", "a", "b", GraphEdgeRouting.Bezier, new FixedLineRouter(horizontal.A, horizontal.B));
        accepted.IsPlanarAcceptedRoute = true;
        GraphEdge residual = Edge("e2", "c", "d", GraphEdgeRouting.Bezier, new FixedLineRouter(vertical.A, vertical.B));
        residual.IsResidualRoute = true;
        if (reverseInsertion)
        {
            graph.Edges.Add(residual);
            graph.Edges.Add(accepted);
        }
        else
        {
            graph.Edges.Add(accepted);
            graph.Edges.Add(residual);
        }
        return graph;
    }

    private static NodeGraph Graph()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    private static GraphNode Node(string id, float x, float y, GraphRect? obstacle = null)
    {
        var node = new GraphNode
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 40f,
            RelativeObstacle = obstacle,
        };
        node.Handles.Add(
            new GraphHandle
            {
                Id = "out",
                Kind = HandleKind.Source,
                Side = HandleSide.Right,
            }
        );
        node.Handles.Add(
            new GraphHandle
            {
                Id = "in",
                Kind = HandleKind.Target,
                Side = HandleSide.Left,
            }
        );
        return node;
    }

    private static GraphEdge Edge(
        string id,
        string source,
        string target,
        GraphEdgeRouting routing,
        IEdgeRouter? router = null
    ) =>
        new()
        {
            Id = id,
            SourceId = source,
            TargetId = target,
            SourceHandleId = "out",
            TargetHandleId = "in",
            Routing = routing,
            CustomRouter = router,
        };

    private sealed class FixedLineRouter(GraphPoint start, GraphPoint end) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, start));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, end));
            return path;
        }
    }

    private sealed class FixedPolylineRouter(params GraphPoint[] points) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, points[0]));
            foreach (var point in points.Skip(1))
                path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, point));
            return path;
        }
    }

    private sealed class CubicRouter(GraphPoint start, GraphPoint control1, GraphPoint control2, GraphPoint end) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, start));
            path.Add(new EdgeSegment(EdgeSegmentKind.CubicTo, end, control1, control2));
            return path;
        }
    }

    private sealed class MultiMoveRouter(GraphPoint firstStart, GraphPoint firstEnd, GraphPoint secondStart, GraphPoint secondEnd)
        : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, firstStart));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, firstEnd));
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, secondStart));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, secondStart));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, secondEnd));
            return path;
        }
    }
}
