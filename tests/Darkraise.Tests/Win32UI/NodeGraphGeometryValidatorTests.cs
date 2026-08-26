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
        Assert.Contains(metrics.Issues, i =>
            i.Kind == GraphGeometryIssueKind.EdgeNode && i.PrimaryId == "e" && i.SecondaryId == "middle");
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
            metrics.Issues.Select(i => (i.Kind, i.PrimaryId, i.SecondaryId)));
    }

    [Fact]
    public void ReportsCollinearInteriorEdgeOverlap()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 200f)),
            new FixedLineRouter(new(50f, 200f), new(150f, 200f)));

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.EdgeOverlaps);
        Assert.Contains(metrics.Issues, i => i.Kind == GraphGeometryIssueKind.EdgeOverlap && i.PrimaryId == "e1" && i.SecondaryId == "e2");
    }

    [Fact]
    public void ReportsAnObstacleHitAfterAnEarlierSegmentOnlyPassedItsBroadPhase()
    {
        var graph = Graph();
        graph.Nodes.Add(Node("source", 300f, 0f));
        graph.Nodes.Add(Node("middle", 40f, 70f, new GraphRect(0f, 0f, 20f, 10f)));
        graph.Nodes.Add(Node("target", 500f, 0f));
        graph.Edges.Add(Edge("e", "source", "target", GraphEdgeRouting.Bezier,
            new FixedPolylineRouter(new(0f, 0f), new(100f, 100f), new(50f, 75f))));

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.EdgeNodeIntersections);
        Assert.Contains(metrics.Issues, i => i.Kind == GraphGeometryIssueKind.EdgeNode && i.PrimaryId == "e" && i.SecondaryId == "middle");
    }

    [Fact]
    public void ReportsAnUnmarkedProperCrossing()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 300f)),
            new FixedLineRouter(new(0f, 300f), new(100f, 200f)));

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.UnmarkedCrossings);
        Assert.Contains(metrics.Issues, i => i.Kind == GraphGeometryIssueKind.UnmarkedCrossing && i.PrimaryId == "e1" && i.SecondaryId == "e2");
    }

    [Fact]
    public void ReportsEndpointOnInteriorAsAnUnmarkedCrossing()
    {
        var graph = RoutedPair(
            new FixedLineRouter(new(0f, 200f), new(100f, 200f)),
            new FixedLineRouter(new(50f, 100f), new(50f, 200f)));

        var metrics = graph.ValidateGeometry();

        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.UnmarkedCrossings);
        Assert.Contains(metrics.Issues, i => i.Kind == GraphGeometryIssueKind.UnmarkedCrossing && i.PrimaryId == "e1" && i.SecondaryId == "e2");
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

    private static NodeGraph ObstacleGraph(GraphEdgeRouting routing, IEdgeRouter? customRouter)
    {
        var graph = Graph();
        graph.Nodes.Add(Node("source", 0f, 0f));
        graph.Nodes.Add(Node("middle", 150f, 0f));
        graph.Nodes.Add(Node("target", 300f, 0f));
        graph.Edges.Add(new GraphEdge
        {
            Id = "e",
            SourceId = "source",
            TargetId = "target",
            Routing = routing,
            CustomRouter = customRouter,
        });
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

    private static NodeGraph Graph()
    {
        var graph = new NodeGraph { Width = 800, Height = 600, IsVisualNode = true };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    private static GraphNode Node(string id, float x, float y, GraphRect? obstacle = null)
    {
        var node = new GraphNode { Id = id, X = x, Y = y, Width = 100f, Height = 40f, RelativeObstacle = obstacle };
        node.Handles.Add(new GraphHandle { Id = "out", Kind = HandleKind.Source, Side = HandleSide.Right });
        node.Handles.Add(new GraphHandle { Id = "in", Kind = HandleKind.Target, Side = HandleSide.Left });
        return node;
    }

    private static GraphEdge Edge(string id, string source, string target, GraphEdgeRouting routing, IEdgeRouter? router = null) => new()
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
}
