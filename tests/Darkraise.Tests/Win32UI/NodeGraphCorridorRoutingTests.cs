namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCorridorRoutingTests
{
    public NodeGraphCorridorRoutingTests() => ThemeManager.Initialize();

    internal static NodeGraph Graph(bool route = true)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
            Options = { Edges = { RouteAroundObstacles = route } },
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    internal static GraphNode Node(string id, float x, float y) =>
        new()
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 40f,
        };

    internal static GraphEdge Edge(string id, string from, string to) =>
        new()
        {
            Id = id,
            SourceId = from,
            TargetId = to,
            Routing = GraphEdgeRouting.SmoothStep,
        };

    /// <summary>a → c in a row with b between them.</summary>
    internal static NodeGraph Row(bool route = true)
    {
        var graph = Graph(route);
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 200f, 0f));
        graph.Nodes.Add(Node("c", 400f, 0f));
        graph.Edges.Add(Edge("e", "a", "c"));
        return graph;
    }

    internal static bool RunsUnder(NodeGraph graph, string edgeId, string nodeId)
    {
        var node = graph.Nodes[nodeId]!;
        var line = graph.PolylineFor(graph.Edges[edgeId]!);
        for (int i = 1; i < line.Count; i++)
        {
            var mid = new GraphPoint((line[i - 1].X + line[i].X) / 2f, (line[i - 1].Y + line[i].Y) / 2f);
            foreach (var p in new[] { line[i - 1], line[i], mid })
                if (p.X > node.X && p.X < node.X + node.EffectiveWidth && p.Y > node.Y && p.Y < node.Y + node.EffectiveHeight)
                    return true;
        }

        return false;
    }

    internal static float VerticalRunX(NodeGraph graph, string edgeId)
    {
        var line = graph.PolylineFor(graph.Edges[edgeId]!);
        for (int i = 1; i < line.Count; i++)
            if (MathF.Abs(line[i].X - line[i - 1].X) < 0.01f && MathF.Abs(line[i].Y - line[i - 1].Y) > 1f)
                return line[i].X;
        return float.NaN;
    }

    [Fact]
    public void APortInsideItsOwnBoxIsNotWalledIn()
    {
        // A shaped card's perimeter port can sit well inside the node box; the router probes for
        // the port's cell from the box edge, so the card beside it a gap away still gets a route.
        var graph = Graph();
        var a = Node("a", 0f, 0f);
        var b = Node("b", 122f, 0f);
        a.Handles.Add(
            new GraphHandle
            {
                Id = "out",
                Kind = HandleKind.Source,
                Side = HandleSide.Right,
                Offset = new GraphPoint(-12f, 0f),
            }
        );
        b.Handles.Add(
            new GraphHandle
            {
                Id = "in",
                Kind = HandleKind.Target,
                Side = HandleSide.Left,
                Offset = new GraphPoint(12f, 0f),
            }
        );
        graph.Nodes.Add(a);
        graph.Nodes.Add(b);
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                SourceHandleId = "out",
                TargetHandleId = "in",
                Routing = GraphEdgeRouting.SmoothStep,
            }
        );
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Occluded);
        Assert.Empty(graph.LastRoutingMetrics.WalledIn);
    }

    [Fact]
    public void ALinkOneColumnOverAndSixRowsDownRoutesWithSidePorts()
    {
        // Two columns of eight 232 × 58 cards, two-gap spacing (32 / 16), a link from the top-left
        // card to the seventh card of the right column, out the right edge and in the left edge:
        // the corridor between the columns carries it. Attached at the outline instead, the same
        // link leaves through the bottom edge into a 16-px row gap and the router gives up.
        var graph = Graph();
        for (int c = 0; c < 2; c++)
        for (int r = 0; r < 8; r++)
        {
            var node = new GraphNode
            {
                Id = $"n{c}{r}",
                X = 100f + (c * (232f + 32f)),
                Y = 100f + (r * (58f + 16f)),
                Width = 232f,
                Height = 58f,
            };
            node.Handles.Add(
                new GraphHandle
                {
                    Id = "in",
                    Kind = HandleKind.Target,
                    Side = HandleSide.Left,
                }
            );
            node.Handles.Add(
                new GraphHandle
                {
                    Id = "out",
                    Kind = HandleKind.Source,
                    Side = HandleSide.Right,
                }
            );
            graph.Nodes.Add(node);
        }

        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "n00",
                TargetId = "n16",
                SourceHandleId = "out",
                TargetHandleId = "in",
                Routing = GraphEdgeRouting.SmoothStep,
            }
        );
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Occluded);
        Assert.False(RunsUnder(graph, "e", "n01"));
        Assert.False(RunsUnder(graph, "e", "n15"));
    }

    [Fact]
    public void OffByDefault_ThePlainPathRunsUnderTheCardBetween()
    {
        var graph = Row(route: false);
        Assert.True(RunsUnder(graph, "e", "b"));
        Assert.Null(graph.LastRoutingMetrics);
        graph.EnsureEdgesRouted();
        Assert.Null(graph.LastRoutingMetrics);
    }

    [Fact]
    public void RoutesRoundTheCardThePlainPathWouldCross()
    {
        var graph = Row();
        Assert.False(RunsUnder(graph, "e", "b"));
        var metrics = graph.LastRoutingMetrics;
        Assert.NotNull(metrics);
        Assert.Equal(1, metrics.Routed);
        Assert.Equal(1, metrics.Searched);
        Assert.Equal(0, metrics.Occluded);
        Assert.Equal(1, graph.CorridorBuildCountForTests);
    }

    [Fact]
    public void RelativeObstacleReroutesAndInvalidatesCachedCorridors()
    {
        var graph = Graph();
        var label = Node("label", 200f, 100f);
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(label);
        graph.Nodes.Add(Node("c", 400f, 0f));
        graph.Edges.Add(Edge("e", "a", "c"));
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Searched);

        label.RelativeObstacle = new GraphRect(0f, -90f, 100f, 100f);

        Assert.Equal(new GraphRect(200f, 10f, 100f, 100f), label.ObstacleBounds);
        Assert.Null(graph.LastRoutingMetrics);
        graph.EnsureEdgesRouted();
        Assert.Equal(1, graph.LastRoutingMetrics!.Searched);
        Assert.False(GraphGeometry.PolylineIntersectsRect(graph.PolylineFor(graph.Edges["e"]!), label.ObstacleBounds));
        Assert.Equal(2, graph.CorridorBuildCountForTests);
    }

    [Fact]
    public void AnUnobstructedEdgeAloneKeepsItsPath()
    {
        var plain = Graph(route: false);
        plain.Nodes.Add(Node("a", 0f, 0f));
        plain.Nodes.Add(Node("b", 200f, 100f));
        plain.Edges.Add(Edge("e", "a", "b"));
        var routed = Graph();
        routed.Nodes.Add(Node("a", 0f, 0f));
        routed.Nodes.Add(Node("b", 200f, 100f));
        routed.Edges.Add(Edge("e", "a", "b"));
        Assert.Equal(plain.PolylineFor(plain.Edges["e"]!), routed.PolylineFor(routed.Edges["e"]!));
        Assert.Equal(0, routed.LastRoutingMetrics!.Searched);
    }

    [Fact]
    public void AWalledInEdgeKeepsThePlainPathAndIsCounted()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 104f, 0f));
        graph.Nodes.Add(Node("c", 300f, 0f));
        graph.Edges.Add(Edge("e", "a", "c"));
        graph.EnsureEdgesRouted();
        Assert.Equal(1, graph.LastRoutingMetrics!.Occluded);
        var plain = Graph(route: false);
        plain.Nodes.Add(Node("a", 0f, 0f));
        plain.Nodes.Add(Node("b", 104f, 0f));
        plain.Nodes.Add(Node("c", 300f, 0f));
        plain.Edges.Add(Edge("e", "a", "c"));
        Assert.Equal(plain.PolylineFor(plain.Edges["e"]!), graph.PolylineFor(graph.Edges["e"]!));
    }

    [Fact]
    public void AHiddenNodeIsNotAnObstacle()
    {
        var graph = Row();
        graph.Nodes["b"]!.Visible = false;
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Searched);
    }

    [Fact]
    public void WaypointBezierAndSelfLoopEdgesAreNotRouted()
    {
        var graph = Row();
        graph.Edges["e"]!.Waypoints.Add(new GraphPoint(250f, 100f));
        graph.Edges.Add(Edge("loop", "a", "a"));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "bez",
                SourceId = "a",
                TargetId = "c",
                Routing = GraphEdgeRouting.Bezier,
            }
        );
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Routed);
    }

    [Fact]
    public void ParallelEdgesGetDistinctLanes()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 200f, 100f));
        graph.Edges.Add(Edge("e1", "a", "b"));
        graph.Edges.Add(Edge("e2", "a", "b"));
        float x1 = VerticalRunX(graph, "e1"),
            x2 = VerticalRunX(graph, "e2");
        Assert.False(float.IsNaN(x1) || float.IsNaN(x2));
        Assert.NotEqual(x1, x2);
    }

    [Fact]
    public void TheRouterWinsOverSpreadStepEdges()
    {
        var graph = Graph();
        graph.Options.Edges.SpreadStepEdges = true;
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 0f, 100f));
        graph.Nodes.Add(Node("c", 0f, 200f));
        // Off every source row, so all three edges have a vertical run in the gap.
        graph.Nodes.Add(Node("t", 200f, 50f));
        graph.Edges.Add(Edge("e1", "a", "t"));
        graph.Edges.Add(Edge("e2", "b", "t"));
        graph.Edges.Add(Edge("e3", "c", "t"));
        var xs = new[] { VerticalRunX(graph, "e1"), VerticalRunX(graph, "e2"), VerticalRunX(graph, "e3") };
        Assert.Equal(3, xs.Distinct().Count());
        Assert.True(xs[0] < xs[1] && xs[1] < xs[2]);
        Assert.Equal(1, graph.CorridorBuildCountForTests);
        Assert.Equal(3, graph.LastRoutingMetrics!.Routed);
    }

    // Production mutation caught: restoring legacy BundleFanIn's identical trunk makes at least
    // one pair retain a collinear interior segment instead of distinct lanes in one corridor.
    [Fact]
    public void BundleFanInSharesACorridorConceptWithoutSharedInteriorSegments()
    {
        var graph = Graph();
        graph.Options.Edges.BundleFanIn = true;
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 0f, 100f));
        graph.Nodes.Add(Node("c", 0f, 200f));
        // Off every source row, so all three edges have a vertical run in the gap.
        graph.Nodes.Add(Node("t", 200f, 50f));
        graph.Edges.Add(Edge("e1", "a", "t"));
        graph.Edges.Add(Edge("e2", "b", "t"));
        graph.Edges.Add(Edge("e3", "c", "t"));
        var routes = new[] { "e1", "e2", "e3" }.Select(id => graph.PolylineFor(graph.Edges[id]!)).ToList();
        foreach (var pair in routes.SelectMany((route, index) => routes.Skip(index + 1).Select(other => (route, other))))
        {
            Assert.DoesNotContain(
                GraphGeometry.PolylineIntersections(pair.route, pair.other),
                intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap
            );
        }
    }

    [Fact]
    public void StepEdgesRouteWithSquareCorners()
    {
        var graph = Row();
        graph.Edges["e"]!.Routing = GraphEdgeRouting.Step;
        var path = graph.PathForTests("e");
        Assert.NotNull(path);
        Assert.DoesNotContain(path.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
        Assert.False(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void ANarrowerMarginOpensCorridorsTheDefaultWallsIn()
    {
        // Cards 8 apart: the 6-unit default grows them into each other, so a's right port is
        // walled in; at 2 there is a corridor of 4 between them and the edge goes round b.
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 108f, 0f));
        graph.Nodes.Add(Node("c", 216f, 0f));
        graph.Edges.Add(Edge("e", "a", "c"));
        graph.EnsureEdgesRouted();
        Assert.Equal(1, graph.LastRoutingMetrics!.Occluded);

        graph.Options.Edges.CorridorMargin = 2f;
        Assert.Null(graph.LastRoutingMetrics);
        graph.EnsureEdgesRouted();
        Assert.Equal(0, graph.LastRoutingMetrics!.Occluded);
        Assert.False(RunsUnder(graph, "e", "b"));
        Assert.Equal(2f, graph.Options.Edges.CorridorMargin);
    }

    [Fact]
    public void SameGeometryRoutesIdenticallyWhateverTheInsertionOrder()
    {
        var forward = Graph();
        var reversed = Graph();
        foreach (var g in new[] { forward, reversed })
        {
            g.Nodes.Add(Node("a", 0f, 0f));
            g.Nodes.Add(Node("b", 0f, 100f));
            g.Nodes.Add(Node("m", 200f, 50f));
            g.Nodes.Add(Node("t", 400f, 100f));
        }

        forward.Edges.Add(Edge("e1", "a", "t"));
        forward.Edges.Add(Edge("e2", "b", "t"));
        reversed.Edges.Add(Edge("e2", "b", "t"));
        reversed.Edges.Add(Edge("e1", "a", "t"));
        foreach (var id in new[] { "e1", "e2" })
            Assert.Equal(forward.PolylineFor(forward.Edges[id]!), reversed.PolylineFor(reversed.Edges[id]!));
    }

    [Fact]
    public void AutoUsesTheUnifiedExactStraightCandidate()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 240f, 120f));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "auto",
                SourceId = "a",
                TargetId = "b",
                Routing = GraphEdgeRouting.Auto,
            }
        );

        Assert.Equal([new GraphPoint(100f, 20f), new GraphPoint(240f, 140f)], graph.PolylineFor(graph.Edges["auto"]!));
        Assert.Equal(1, graph.LastRoutingMetrics!.Routed);
        Assert.Equal(0, graph.LastRoutingMetrics.Occluded);
    }

    [Fact]
    public void ObstructedStraightIsCountedWithoutChangingItsStyle()
    {
        var graph = Row();
        graph.Edges["e"]!.Routing = GraphEdgeRouting.Straight;

        graph.EnsureEdgesRouted();

        Assert.Equal(1, graph.LastRoutingMetrics!.Routed);
        Assert.Equal(1, graph.LastRoutingMetrics.Occluded);
        Assert.True(RunsUnder(graph, "e", "b"));
    }

    [Fact]
    public void ChangingResidualMetadataRebuildsAnExistingRouteBatch()
    {
        var graph = Row();
        graph.EnsureEdgesRouted();
        int before = graph.CorridorBuildCountForTests;

        graph.Edges["e"]!.IsResidualRoute = true;
        graph.EnsureEdgesRouted();

        Assert.Equal(before + 1, graph.CorridorBuildCountForTests);
    }

    [Fact]
    public void ChangingSemanticPriorityRebuildsAnExistingRouteBatch()
    {
        var graph = Row();
        graph.EnsureEdgesRouted();
        int before = graph.CorridorBuildCountForTests;

        graph.Edges["e"]!.SemanticRoutingPriority = 7;
        graph.EnsureEdgesRouted();

        Assert.Equal(before + 1, graph.CorridorBuildCountForTests);
    }

    // Production mutation caught: omitting Owner.OnEdgeChanged from any Task 11 metadata setter
    // leaves the old route and geometry-validation caches authoritative after topology changes.
    [Theory]
    [InlineData("accepted")]
    [InlineData("parallel")]
    [InlineData("self-loop")]
    [InlineData("bridge")]
    public void ChangingTask11MetadataInvalidatesRouteAndValidationCaches(string metadata)
    {
        var graph = Row();
        graph.EnsureEdgesRouted();
        _ = graph.ValidateGeometry();
        int before = graph.CorridorBuildCountForTests;
        var edge = graph.Edges["e"]!;

        if (metadata == "accepted")
            edge.IsPlanarAcceptedRoute = true;
        else if (metadata == "parallel")
            edge.ParallelRouteIds = ["e", "peer"];
        else if (metadata == "self-loop")
            edge.IsSelfLoopRoute = true;
        else
            edge.BridgeMarks = [new GraphBridge("e", "peer", new GraphPoint(0f, 0f), 6f)];

        Assert.Null(graph.LastRoutingMetrics);
        Assert.Null(graph.LastGeometryMetrics);
        graph.EnsureEdgesRouted();
        Assert.Equal(before + 1, graph.CorridorBuildCountForTests);
    }

    // Production mutation caught: dropping UnifiedRouteResult.Bridges at the NodeGraph cache
    // boundary makes the validator report the residual crossing as unmarked.
    [Fact]
    public void OneResidualIntersectionIsReportedAsOneMarkedCrossing()
    {
        var graph = Graph();
        GraphNode PortNode(string id, float x, float y, HandleSide side, HandleKind kind)
        {
            var node = new GraphNode
            {
                Id = id,
                X = x,
                Y = y,
                Width = 40f,
                Height = 40f,
            };
            node.Handles.Add(
                new GraphHandle
                {
                    Id = "port",
                    Side = side,
                    Kind = kind,
                }
            );
            return node;
        }

        graph.Nodes.Add(PortNode("left", -120f, -20f, HandleSide.Right, HandleKind.Source));
        graph.Nodes.Add(PortNode("right", 120f, -20f, HandleSide.Left, HandleKind.Target));
        graph.Nodes.Add(PortNode("top", -20f, -120f, HandleSide.Bottom, HandleKind.Source));
        graph.Nodes.Add(PortNode("bottom", -20f, 120f, HandleSide.Top, HandleKind.Target));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "horizontal",
                SourceId = "left",
                TargetId = "right",
                Routing = GraphEdgeRouting.Straight,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "vertical",
                SourceId = "top",
                TargetId = "bottom",
                Routing = GraphEdgeRouting.Straight,
                IsResidualRoute = true,
            }
        );

        graph.EnsureEdgesRouted();
        var geometry = graph.ValidateGeometry();

        Assert.Equal(1, graph.LastRoutingMetrics!.Crossings);
        Assert.Equal(1, geometry.Crossings);
        Assert.Equal(1, geometry.Bridges);
        Assert.Equal(0, geometry.UnmarkedCrossings);
    }

    [Fact]
    public void ObstructedStraightWithValidPortsIsNotWalledIn()
    {
        var graph = Row();
        graph.Edges["e"]!.Routing = GraphEdgeRouting.Straight;

        graph.EnsureEdgesRouted();

        Assert.Equal(["e"], graph.LastRoutingMetrics!.OccludedEdges);
        Assert.Empty(graph.LastRoutingMetrics.WalledIn);
    }

    [Fact]
    public void PerimeterEllipseKeepsItsExactOutlineEndpoint()
    {
        var graph = Graph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "ellipse",
                X = 0f,
                Y = 0f,
                Width = 120f,
                Height = 80f,
                Shape = GraphShape.Ellipse,
                EdgeAttachment = EdgeAttachment.Perimeter,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "target",
                X = 300f,
                Y = 140f,
                Width = 40f,
                Height = 40f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "edge",
                SourceId = "ellipse",
                TargetId = "target",
                Routing = GraphEdgeRouting.Auto,
            }
        );

        var points = graph.PolylineFor(graph.Edges["edge"]!);

        Assert.Equal(new GraphPoint(108f, 64f), points[0]);
    }

    [Fact]
    public void RelativeObstacleDoesNotReplaceTheShapeOutlineEndpoint()
    {
        var graph = Graph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "source",
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 40f,
                EdgeAttachment = EdgeAttachment.Perimeter,
                RelativeObstacle = new GraphRect(20f, -10f, 60f, 60f),
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "blocker",
                X = 90f,
                Y = -20f,
                Width = 60f,
                Height = 80f,
            }
        );
        graph.Nodes.Add(Node("target", 300f, 0f));
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "edge",
                SourceId = "source",
                TargetId = "target",
                Routing = GraphEdgeRouting.Auto,
            }
        );

        var points = graph.PolylineFor(graph.Edges["edge"]!);

        Assert.Equal(new GraphPoint(50f, 0f), points[0]);
    }

    [Fact]
    public void AcceptedCyclicIncidencesChooseShapePortsInOneStableRotationMutation()
    {
        static NodeGraph Create(bool reverse)
        {
            var graph = Graph();
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = "hub",
                    X = 300f,
                    Y = 260f,
                    Width = 120f,
                    Height = 80f,
                    Shape = GraphShape.Ellipse,
                    EdgeAttachment = EdgeAttachment.Perimeter,
                }
            );
            (string Id, float X, float Y, int Rotation)[] leaves =
            [
                ("east", 620f, 280f, 0),
                ("south", 300f, 500f, 1),
                ("west", 20f, 280f, 2),
                ("north", 340f, 20f, 3),
            ];
            foreach (var leaf in leaves)
            {
                graph.Nodes.Add(
                    new GraphNode
                    {
                        Id = leaf.Id,
                        X = leaf.X,
                        Y = leaf.Y,
                        Width = 40f,
                        Height = 40f,
                        EdgeAttachment = EdgeAttachment.Perimeter,
                    }
                );
            }

            foreach (var leaf in (reverse ? leaves.Reverse() : leaves))
            {
                graph.Edges.Add(
                    new GraphEdge
                    {
                        Id = $"hub-{leaf.Id}",
                        SourceId = "hub",
                        TargetId = leaf.Id,
                        Routing = GraphEdgeRouting.Auto,
                        IsPlanarAcceptedRoute = true,
                        SourceRotationIndex = leaf.Rotation,
                        SourceRotationCount = leaves.Length,
                    }
                );
            }
            graph.EnsureEdgesRouted();
            return graph;
        }

        static (string EdgeId, GraphPoint Point)[] Ports(NodeGraph graph) =>
            graph
                .Edges.Select(edge => (edge.Id, graph.PolylineFor(edge)[0]))
                .OrderBy(item => item.Id, StringComparer.Ordinal)
                .ToArray();

        NodeGraph forward = Create(reverse: false);
        NodeGraph reversed = Create(reverse: true);
        var ports = Ports(forward);

        Assert.Equal(ports, Ports(reversed));
        Assert.Equal(4, forward.LastRoutingMetrics!.Routed);
        Assert.Equal(0, forward.LastRoutingMetrics.Occluded);
        Assert.All(
            ports,
            item =>
            {
                float nx = (item.Point.X - 360f) / 60f;
                float ny = (item.Point.Y - 300f) / 40f;
                Assert.InRange(MathF.Abs((nx * nx) + (ny * ny) - 1f), 0f, 0.001f);
            }
        );

        var rotation = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["hub-east"] = 0,
            ["hub-south"] = 1,
            ["hub-west"] = 2,
            ["hub-north"] = 3,
        };
        var angles = ports.ToDictionary(
            item => item.EdgeId,
            item => Normalize(MathF.Atan2(item.Point.Y - 300f, item.Point.X - 360f)),
            StringComparer.Ordinal
        );
        float phase = angles["hub-east"];
        Assert.All(
            angles,
            pair =>
                Assert.InRange(
                    MathF.Abs(CircularDifference(pair.Value, phase + (MathF.Tau * rotation[pair.Key] / rotation.Count))),
                    0f,
                    0.001f
                )
        );

        static float Normalize(float angle)
        {
            float result = angle % MathF.Tau;
            return result < 0f ? result + MathF.Tau : result;
        }

        static float CircularDifference(float left, float right)
        {
            float difference = Normalize(left - right);
            return difference > MathF.PI ? difference - MathF.Tau : difference;
        }
    }
}
