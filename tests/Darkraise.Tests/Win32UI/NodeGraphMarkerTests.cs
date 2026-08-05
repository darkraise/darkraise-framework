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

    /// <summary>
    /// A degenerate router — every one of its points sits on top of the tip, standing in for a
    /// zero-length edge (source and target handles landing on the same graph point) or a fully
    /// collapsed Bezier control hull. There is no direction to point in, so no marker should paint.
    /// </summary>
    private sealed class CollapsedRouter : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(150f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(150f, 100f)));
            return path;
        }
    }

    [Fact]
    public void CollapsedEdgeProducesNoMarker()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new CollapsedRouter();
        edge.MarkerEnd = GraphMarker.ArrowClosed;

        Assert.Null(graph.MarkerPlacementForTests(edge, atEnd: true));

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillPath");
    }

    /// <summary>
    /// A router whose polyline repeats its final point once before the real corner, standing in for
    /// a router that emits a duplicate sample at the endpoint. The correct tangent comes from the
    /// point before the duplicate (100,25)-to-(300,225), the same 45-degree angle the straight-router
    /// test pins — proving the walk-inward skips the duplicate rather than reading atan2(0, 0) off it.
    /// </summary>
    private sealed class DuplicateFinalPointRouter : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(0f, 0f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(100f, 25f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(300f, 225f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(300f, 225f)));
            return path;
        }
    }

    [Fact]
    public void DuplicatedFinalPolylinePointDoesNotZeroTheAngle()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new DuplicateFinalPointRouter();
        edge.MarkerEnd = GraphMarker.ArrowClosed;

        var placement = graph.MarkerPlacementForTests(edge, atEnd: true);

        Assert.NotNull(placement);
        Assert.Equal(MathF.PI / 4f, placement!.Value.AngleRadians, 3);
    }
}
