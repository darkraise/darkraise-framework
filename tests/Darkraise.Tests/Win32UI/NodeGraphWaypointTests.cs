namespace Darkraise.Tests.Win32UI;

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
        Assert.Equal([new GraphPoint(0f, 0f), new GraphPoint(100f, 0f), new GraphPoint(100f, 200f), new GraphPoint(300f, 200f)], points);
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
}
