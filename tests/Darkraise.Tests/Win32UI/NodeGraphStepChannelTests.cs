namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphStepChannelTests
{
    public NodeGraphStepChannelTests() => ThemeManager.Initialize();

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

    private static GraphNode Node(string id, float x, float y) =>
        new()
        {
            Id = id,
            X = x,
            Y = y,
            Width = 100f,
            Height = 40f,
        };

    private static GraphEdge Edge(string id, string from, string to) =>
        new()
        {
            Id = id,
            SourceId = from,
            TargetId = to,
            Routing = GraphEdgeRouting.SmoothStep,
        };

    /// <summary>The x of the vertical run: the one segment whose two ends share an x but not a y.</summary>
    private static float StepX(NodeGraph graph, string edgeId)
    {
        var line = graph.PolylineFor(graph.Edges[edgeId]!);
        for (int i = 1; i < line.Count; i++)
            if (MathF.Abs(line[i].X - line[i - 1].X) < 0.01f && MathF.Abs(line[i].Y - line[i - 1].Y) > 1f)
                return line[i].X;
        return float.NaN;
    }

    /// <summary>Three sources in one column feeding one column: three distinct verticals inside the gap.</summary>
    private static NodeGraph FanIn(bool spread)
    {
        var graph = Graph();
        graph.Options.Edges.SpreadStepEdges = spread;
        graph.Nodes.Add(Node("a", 0f, 0f));
        graph.Nodes.Add(Node("b", 0f, 100f));
        graph.Nodes.Add(Node("c", 0f, 200f));
        graph.Nodes.Add(Node("t1", 200f, 50f));
        graph.Nodes.Add(Node("t2", 200f, 150f));
        graph.Edges.Add(Edge("e1", "a", "t2"));
        graph.Edges.Add(Edge("e2", "b", "t1"));
        graph.Edges.Add(Edge("e3", "c", "t1"));
        return graph;
    }

    [Fact]
    public void StepAt_PlacesTheVerticalRunAtTheGivenCoordinate()
    {
        var context = new EdgeRouteContext(
            new GraphPoint(100f, 20f),
            HandleSide.Right,
            new GraphPoint(200f, 170f),
            HandleSide.Left,
            BorderRadius: 0f,
            StepAt: 130f
        );

        var path = SmoothStepEdgeRouter.Instance.Route(context);

        var xs = path.Segments.Select(s => s.To.X).ToList();
        Assert.Contains(xs, x => MathF.Abs(x - 130f) < 0.01f);
        Assert.DoesNotContain(xs, x => x > 130f && x < 200f);
    }

    [Fact]
    public void OffByDefault_ParallelStepsShareTheMidpoint()
    {
        var graph = FanIn(spread: false);

        Assert.Equal(150f, StepX(graph, "e1"), 0.01f);
        Assert.Equal(150f, StepX(graph, "e2"), 0.01f);
        Assert.Equal(150f, StepX(graph, "e3"), 0.01f);
    }

    [Fact]
    public void Spread_GivesEachEdgeItsOwnChannelInsideTheGap()
    {
        var graph = FanIn(spread: true);

        float x1 = StepX(graph, "e1"),
            x2 = StepX(graph, "e2"),
            x3 = StepX(graph, "e3");
        Assert.True(x1 > 100f && x1 < 200f);
        Assert.True(x2 > 100f && x2 < 200f);
        Assert.True(x3 > 100f && x3 < 200f);
        Assert.Equal(3, new[] { x1, x2, x3 }.Distinct().Count());

        // Ordered by source row so the verticals do not cross each other on the way.
        Assert.True(x1 < x2 && x2 < x3);
    }

    [Fact]
    public void Spread_LeavesEdgesWithWaypointsOrOtherRoutingsAlone()
    {
        var graph = FanIn(spread: true);
        graph.Edges["e2"]!.Routing = GraphEdgeRouting.Bezier;
        graph.Edges["e3"]!.Waypoints.Add(new GraphPoint(150f, 300f));

        // e1 is now the only channelled edge, and a group of one sits on the corridor's midpoint.
        Assert.Equal(150f, StepX(graph, "e1"), 0.01f);
    }

    [Fact]
    public void Spread_FallsBackToTheMidpointWhenTheGapHasNoRoom()
    {
        var graph = FanIn(spread: true);
        foreach (var id in new[] { "t1", "t2" })
            graph.Nodes[id]!.SetPosition(104f, graph.Nodes[id]!.Y);

        float x1 = StepX(graph, "e1");
        Assert.False(float.IsNaN(x1));
        Assert.True(x1 >= 100f && x1 <= 104f);
    }

    [Fact]
    public void Spread_ReassignsTheWholeGroupWhenOneSourceMoves()
    {
        var graph = FanIn(spread: true);
        float before = StepX(graph, "e3");

        // Moving c above a makes its edge the first channel; e1 and e2 must shift over.
        graph.Nodes["c"]!.SetPosition(0f, -100f);

        Assert.True(StepX(graph, "e3") < before);
        Assert.True(StepX(graph, "e3") < StepX(graph, "e1"));
        Assert.True(StepX(graph, "e1") < StepX(graph, "e2"));
    }
}
