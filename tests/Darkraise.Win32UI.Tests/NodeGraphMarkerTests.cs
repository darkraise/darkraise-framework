namespace Darkraise.Win32UI.Tests;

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

    // ── Stroke trimmed under the marker head (spec item 8) ──

    /// <summary>
    /// The edge stroke is the first StrokePath op in a two-node render (nodes paint no paths). The
    /// fake's PathPoints run parallel to its path ops, so walk the ops counting only path ops.
    /// </summary>
    private static IReadOnlyList<(float X, float Y)> EdgeStrokePoints(RecordingDrawingContext ctx)
    {
        int pathIndex = 0;
        foreach (var rect in ctx.Rects)
        {
            if (rect.Op is not ("StrokePath" or "FillPath"))
                continue;
            if (rect.Op == "StrokePath")
                return ctx.PathPoints[pathIndex];
            pathIndex++;
        }

        throw new Xunit.Sdk.XunitException("No edge stroke was recorded.");
    }

    private static GraphPoint PointBackFromEnd(RenderedEdgePath path, float distance)
    {
        for (int i = path.Segments.Count - 1; i >= 0; i--)
        {
            var segment = path.Segments[i];
            float dx = segment.End.X - segment.Start.X;
            float dy = segment.End.Y - segment.Start.Y;
            float length = MathF.Sqrt(dx * dx + dy * dy);
            if (length > distance)
            {
                float t = distance / length;
                return new GraphPoint(segment.End.X - dx * t, segment.End.Y - dy * t);
            }

            distance -= length;
        }

        throw new Xunit.Sdk.XunitException("The rendered path is shorter than the trim.");
    }

    private static GraphPoint PointForwardFromStart(RenderedEdgePath path, float distance)
    {
        foreach (var segment in path.Segments)
        {
            float dx = segment.End.X - segment.Start.X;
            float dy = segment.End.Y - segment.Start.Y;
            float length = MathF.Sqrt(dx * dx + dy * dy);
            if (length > distance)
            {
                float t = distance / length;
                return new GraphPoint(segment.Start.X + dx * t, segment.Start.Y + dy * t);
            }

            distance -= length;
        }

        throw new Xunit.Sdk.XunitException("The rendered path is shorter than the trim.");
    }

    /// <summary>
    /// Default width 2 gives a 10-unit head; the open arrow's arms start 1.4 heads back, so the
    /// line stops there rather than showing between them. The route is untouched: the tip still
    /// sits on the rendered endpoint.
    /// </summary>
    [Theory]
    [InlineData(GraphEdgeRouting.Straight, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.Bezier, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.Step, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.SmoothStep, GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphEdgeRouting.Straight, GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphEdgeRouting.Bezier, GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphEdgeRouting.Step, GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphEdgeRouting.SmoothStep, GraphMarker.ArrowOpen, 14f)]
    public void TheStrokeStopsShortOfTheEndMarker(GraphEdgeRouting routing, GraphMarker marker, float extent)
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = routing;
        edge.MarkerEnd = marker;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var rendered = graph.RenderedPathFor(edge);
        var expected = PointBackFromEnd(rendered, extent);
        var last = EdgeStrokePoints(ctx)[^1];
        Assert.Equal(expected.X, last.X, 2);
        Assert.Equal(expected.Y, last.Y, 2);
        Assert.Equal(rendered.Segments[^1].End, graph.MarkerPlacementForTests(edge, atEnd: true)!.Value.Tip);
    }

    [Fact]
    public void TheStrokeStartsPastTheStartMarker()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.MarkerStart = GraphMarker.ArrowClosed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var rendered = graph.RenderedPathFor(edge);
        var expected = PointForwardFromStart(rendered, 10f);
        var first = EdgeStrokePoints(ctx)[0];
        Assert.Equal(expected.X, first.X, 2);
        Assert.Equal(expected.Y, first.Y, 2);
        Assert.Equal(rendered.Segments[0].Start, graph.MarkerPlacementForTests(edge, atEnd: false)!.Value.Tip);
    }

    [Theory]
    [InlineData(GraphEdgeRouting.Straight)]
    [InlineData(GraphEdgeRouting.Bezier)]
    [InlineData(GraphEdgeRouting.Step)]
    [InlineData(GraphEdgeRouting.SmoothStep)]
    public void ABarMarkerLeavesTheStrokeAtTheEndpoint(GraphEdgeRouting routing)
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = routing;
        edge.MarkerEnd = GraphMarker.Bar;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var end = graph.RenderedPathFor(edge).Segments[^1].End;
        var last = EdgeStrokePoints(ctx)[^1];
        Assert.Equal(end.X, last.X, 3);
        Assert.Equal(end.Y, last.Y, 3);
    }

    /// <summary>A two-unit route: shorter than two heads plus the one-unit guard, so it is stroked whole.</summary>
    private sealed class TwoUnitRouter : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(150f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(152f, 100f)));
            return path;
        }
    }

    [Fact]
    public void APathShorterThanBothHeadsIsStrokedUntrimmed()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new TwoUnitRouter();
        edge.MarkerStart = GraphMarker.ArrowClosed;
        edge.MarkerEnd = GraphMarker.ArrowClosed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var points = EdgeStrokePoints(ctx);
        Assert.Equal(2, points.Count);
        Assert.Equal((150f, 100f), points[0]);
        Assert.Equal((152f, 100f), points[1]);
    }

    /// <summary>The cut walks whole segments off the end before shortening the one it lands in.</summary>
    [Fact]
    public void TrimForMarkersWalksAcrossShortTrailingSegments()
    {
        RenderedEdgeSegment[] segments =
        [
            new(new GraphPoint(0f, 0f), new GraphPoint(10f, 0f), StartsSubpath: true),
            new(new GraphPoint(10f, 0f), new GraphPoint(14f, 0f), StartsSubpath: false),
            new(new GraphPoint(14f, 0f), new GraphPoint(16f, 0f), StartsSubpath: false),
        ];

        var trimmed = NodeGraph.TrimForMarkers(segments, startTrim: 0f, endTrim: 5f);

        Assert.Equal(2, trimmed.Count);
        Assert.Equal(new GraphPoint(10f, 0f), trimmed[1].Start);
        Assert.Equal(11f, trimmed[1].End.X, 3);
        Assert.Equal(0f, trimmed[1].End.Y, 3);
    }

    /// <summary>Two subpaths built the way NodeGraphGeometryValidatorTests.MultiMoveRouter does — a
    /// real MoveTo boundary, not a hand-set flag. The second subpath is shorter than the end
    /// marker's extent, so the walk must stop there instead of eating into the first.</summary>
    private sealed class TwoSubpathRouter : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(0f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(100f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(300f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(303f, 100f)));
            return path;
        }
    }

    [Fact]
    public void TrimAtASubpathBoundaryLeavesTheEarlierSubpathUntouched()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new TwoSubpathRouter();
        edge.MarkerEnd = GraphMarker.ArrowClosed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var rendered = graph.RenderedPathFor(edge);
        Assert.Equal(2, rendered.Segments.Count);
        Assert.True(rendered.Segments[1].StartsSubpath);

        var points = EdgeStrokePoints(ctx);
        Assert.Equal(2, points.Count);
        Assert.Equal((0f, 100f), points[0]);
        Assert.Equal((100f, 100f), points[1]);
    }

    /// <summary>Mirrors <see cref="TwoSubpathRouter"/> on the start side: a real MoveTo boundary,
    /// with the FIRST subpath short enough that the whole start trim budget is spent inside it,
    /// leaving nothing to bleed into the second subpath.</summary>
    private sealed class ShortLeadingSubpathRouter : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(0f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(3f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, new GraphPoint(200f, 100f)));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, new GraphPoint(300f, 100f)));
            return path;
        }
    }

    [Fact]
    public void TrimAtASubpathBoundaryLeavesTheLaterSubpathUntouched()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new ShortLeadingSubpathRouter();
        edge.MarkerStart = GraphMarker.ArrowClosed;
        var ctx = new RecordingDrawingContext();

        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        var rendered = graph.RenderedPathFor(edge);
        Assert.Equal(2, rendered.Segments.Count);
        Assert.True(rendered.Segments[1].StartsSubpath);

        var points = EdgeStrokePoints(ctx);
        Assert.Equal(2, points.Count);
        Assert.Equal((200f, 100f), points[0]);
        Assert.Equal((300f, 100f), points[1]);
    }

    [Theory]
    [InlineData(GraphMarker.None, 0f)]
    [InlineData(GraphMarker.Arrow, 10f)]
    [InlineData(GraphMarker.ArrowOpen, 14f)]
    [InlineData(GraphMarker.ArrowClosed, 10f)]
    [InlineData(GraphMarker.TriangleHollow, 10f)]
    [InlineData(GraphMarker.DiamondFilled, 20f)]
    [InlineData(GraphMarker.DiamondHollow, 20f)]
    [InlineData(GraphMarker.Circle, 10f)]
    [InlineData(GraphMarker.CircleHollow, 10f)]
    [InlineData(GraphMarker.Square, 10f)]
    [InlineData(GraphMarker.Bar, 0f)]
    [InlineData(GraphMarker.CrowsFoot, 0f)]
    public void MarkerExtentMatchesThePainterAtTheReferenceWidth(GraphMarker marker, float expected)
    {
        Assert.Equal(expected, NodeGraph.MarkerExtent(marker, 2f), 3);
        Assert.Equal(expected * 2f, NodeGraph.MarkerExtent(marker, 4f), 3);
    }

    // ── Eviction: the trim depends on the painted width, so width and selection rebuild it ──

    private static void RenderOnce(NodeGraph graph) => VisualTreeRenderer.Render(graph, new RecordingDrawingContext(), 800, 600);

    private static void AssertLastStrokePointIs(NodeGraph graph, GraphEdge edge, RecordingDrawingContext ctx, float extent)
    {
        var expected = PointBackFromEnd(graph.RenderedPathFor(edge), extent);
        var last = EdgeStrokePoints(ctx)[^1];
        Assert.Equal(expected.X, last.X, 2);
        Assert.Equal(expected.Y, last.Y, 2);
    }

    [Fact]
    public void ChangingTheStrokeWidthRebuildsTheTrimmedStroke()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.MarkerEnd = GraphMarker.ArrowClosed;
        RenderOnce(graph);
        int builds = graph.EdgeStrokeGeometryBuildCountForTests;
        RenderOnce(graph);
        Assert.Equal(builds, graph.EdgeStrokeGeometryBuildCountForTests);

        edge.StrokeWidth = 4f;
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);

        Assert.Equal(builds + 1, graph.EdgeStrokeGeometryBuildCountForTests);
        AssertLastStrokePointIs(graph, edge, ctx, 20f);
    }

    [Fact]
    public void SelectingAndDeselectingTheEdgeRebuildsTheTrimmedStroke()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        edge.Routing = GraphEdgeRouting.Straight;
        edge.MarkerEnd = GraphMarker.ArrowClosed;
        RenderOnce(graph);
        int builds = graph.EdgeStrokeGeometryBuildCountForTests;

        graph.SelectEdge(edge);
        var selected = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, selected, 800, 600);

        Assert.Equal(builds + 1, graph.EdgeStrokeGeometryBuildCountForTests);
        AssertLastStrokePointIs(graph, edge, selected, 12.5f);

        graph.ClearSelection();
        var cleared = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, cleared, 800, 600);

        Assert.Equal(builds + 2, graph.EdgeStrokeGeometryBuildCountForTests);
        AssertLastStrokePointIs(graph, edge, cleared, 10f);
    }

    [Fact]
    public void AWidthChangeIsStillARestyleNotAReroute()
    {
        var graph = TwoConnectedNodes();
        var edge = graph.Edges["e"]!;
        _ = graph.PathFor(edge);
        int reroutes = graph.EdgeGeometryRebuildCountForTests;
        int restyles = graph.RestyleCountForTests;

        edge.StrokeWidth = 3f;
        _ = graph.PathFor(edge);

        Assert.Equal(reroutes, graph.EdgeGeometryRebuildCountForTests);
        Assert.Equal(restyles + 1, graph.RestyleCountForTests);
    }
}
