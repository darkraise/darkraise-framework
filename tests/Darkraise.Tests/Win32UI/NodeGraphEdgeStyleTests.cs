namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeStyleTests
{
    public NodeGraphEdgeStyleTests() => ThemeManager.Initialize();

    internal static NodeGraph TwoNodes(GraphEdgeRouting routing = GraphEdgeRouting.Straight)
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
                X = 0f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 300f,
                Y = 200f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
                Routing = routing,
            }
        );
        return graph;
    }

    [Fact]
    public void ADashedEdgeStrokesWithADashStyle()
    {
        var graph = TwoNodes();
        graph.Edges["e"]!.Dash = GraphDash.Dashed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Dashes, d => !d.Equals(DashStyle.Solid));
    }

    [Fact]
    public void ASolidEdgeRecordsNoDash()
    {
        var graph = TwoNodes();
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Empty(ctx.Dashes);
    }

    [Fact]
    public void DashIsARestyleNotAReroute()
    {
        var graph = TwoNodes();
        var edge = graph.Edges["e"]!;
        _ = graph.PathFor(edge);
        int rebuilds = graph.EdgeGeometryRebuildCountForTests;
        int restyles = graph.RestyleCountForTests;

        edge.Dash = GraphDash.Dotted;
        _ = graph.PathFor(edge);

        Assert.Equal(rebuilds, graph.EdgeGeometryRebuildCountForTests);
        Assert.Equal(restyles + 1, graph.RestyleCountForTests);
    }

    [Fact]
    public void CornerRadiusReachesTheSmoothStepRouter()
    {
        var graph = TwoNodes(GraphEdgeRouting.SmoothStep);
        var edge = graph.Edges["e"]!;
        var before = graph.PathFor(edge)!;
        edge.CornerRadius = 0f;
        var after = graph.PathFor(edge)!;

        Assert.Contains(before.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
        Assert.DoesNotContain(after.Segments, s => s.Kind == EdgeSegmentKind.ArcTo);
    }

    [Fact]
    public void CornerRadiusRejectsNegative()
    {
        var edge = new GraphEdge { SourceId = "a", TargetId = "b" };
        Assert.Throws<ArgumentOutOfRangeException>(() => edge.CornerRadius = -1f);
    }
}
