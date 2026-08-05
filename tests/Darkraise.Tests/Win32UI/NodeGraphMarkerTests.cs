namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphMarkerTests
{
    public NodeGraphMarkerTests() => ThemeManager.Initialize();

    // Copied from NodeGraphEdgeRenderingTests.TwoConnectedNodes() — the expected angle depends on
    // these exact node coordinates (source handle (100,25) to target handle (300,225)).
    private static NodeGraph TwoConnectedNodes()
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
            }
        );
        return graph;
    }

    /// <summary>
    /// Orientation comes from the tangent at the endpoint, taken from the last two polyline points -
    /// which is why it works for the filleted smooth-step router with no per-router special case.
    /// </summary>
    [Fact]
    public void MarkerPointsAlongTheEdgeAtTheTargetHandle()
    {
        var graph = TwoConnectedNodes(); // a(0,0,100x50) -> b(300,200,100x50)
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.MarkerEnd = GraphMarker.ArrowClosed;

        var placement = graph.MarkerPlacementForTests(edge, atEnd: true);

        Assert.NotNull(placement);
        Assert.Equal(300f, placement!.Value.Tip.X, 3);
        Assert.Equal(225f, placement.Value.Tip.Y, 3);
        // Source handle (100,25) to target handle (300,225): atan2(200, 200) = 45 degrees.
        Assert.Equal(MathF.PI / 4f, placement.Value.AngleRadians, 3);
    }

    [Fact]
    public void NoMarkerIsPlacedWhenTheEndIsNone()
    {
        var graph = TwoConnectedNodes();

        Assert.Null(graph.MarkerPlacementForTests(graph.Edges["e"]!, atEnd: true));
    }

    [Fact]
    public void AClosedMarkerFillsATriangleAtTheTip()
    {
        var graph = TwoConnectedNodes();
        graph.Edges["e"]!.MarkerEnd = GraphMarker.ArrowClosed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Contains(ctx.Rects, r => r.Op == "FillPath");
    }
}
