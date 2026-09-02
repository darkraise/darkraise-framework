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

    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    private static float EdgeStrokeThickness(NodeGraph graph) =>
        Assert.Single(Paint(graph).Rects, r => r.Op == "StrokePath").Thickness;

    /// <summary>
    /// Zoomed out, a one-unit line falls below a device pixel and drops out of the raster; the
    /// floor keeps it at one pixel (four graph units at a quarter zoom) and stops mattering once
    /// the zoom carries the unit width past a pixel on its own.
    /// </summary>
    [Theory]
    [InlineData(0.25f, 4f)]
    [InlineData(1f, 1f)]
    [InlineData(2f, 1f)]
    public void AOneUnitStrokeNeverPaintsThinnerThanADevicePixel(float zoom, float expectedGraphUnits)
    {
        var graph = TwoNodes();
        graph.Edges["e"]!.StrokeWidth = 1f;
        graph.SetViewport(new GraphViewport(0f, 0f, zoom));

        Assert.Equal(expectedGraphUnits, EdgeStrokeThickness(graph), 3);
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(2f)]
    public void AZeroFloorPaintsTheGraphUnitWidthAtEveryZoom(float zoom)
    {
        var graph = TwoNodes();
        graph.Options.Edges.MinStrokeDevicePixels = 0f;
        graph.Edges["e"]!.StrokeWidth = 1f;
        graph.SetViewport(new GraphViewport(0f, 0f, zoom));

        Assert.Equal(1f, EdgeStrokeThickness(graph), 3);
    }

    [Fact]
    public void TheFloorLeavesTheMarkerAtTheGraphUnitWidth()
    {
        var graph = TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.StrokeWidth = 1f;
        edge.MarkerEnd = GraphMarker.Arrow;
        graph.SetViewport(new GraphViewport(0f, 0f, 0.25f));

        var ctx = Paint(graph);

        // The marker is two DrawLine arms meeting at the tip; constrain the match to a line whose
        // bounding box touches that tip (in the same screen space the recorder stores DrawLine
        // points in) so unrelated Border-coloured chrome elsewhere can't satisfy it.
        var graphTip = graph.MarkerPlacementForTests(edge, atEnd: true)!.Value.Tip;
        var tip = graph.GraphToScreen(graphTip.X, graphTip.Y);
        Assert.Equal(4f, Assert.Single(ctx.Rects, r => r.Op == "StrokePath").Thickness, 3);
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "DrawLine"
                && r.Color == ThemeManager.Current.Border
                && r.Thickness == 1f
                && tip.X >= r.X - 0.01f
                && tip.X <= r.X + r.W + 0.01f
                && tip.Y >= r.Y - 0.01f
                && tip.Y <= r.Y + r.H + 0.01f
        );
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "DrawLine" && r.Thickness == 4f);
    }

    [Fact]
    public void MinStrokeDevicePixelsDefaultsToOneAndRejectsANegativeValue()
    {
        var options = new GraphEdgeOptions();

        Assert.Equal(1f, options.MinStrokeDevicePixels);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MinStrokeDevicePixels = -1f);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MinStrokeDevicePixels = float.NaN);
    }

    /// <summary>
    /// The bridge jump arc strokes at the edge's plain graph-unit width with no floor of its own.
    /// Zoomed out enough, that drops the arc below a device pixel while the line beside it stays
    /// floored at one, so every crossing shows a gap with no arc drawn over it. The floor has to
    /// reach the arc the same way it reaches the line.
    /// </summary>
    [Fact]
    public void TheFloorAlsoAppliesToTheBridgeArc()
    {
        var graph = TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.CustomRouter = new BridgeTestRouter(new GraphPoint(0f, 100f), new GraphPoint(400f, 100f));
        edge.StrokeWidth = 1f;
        edge.BridgeMarks = [new GraphBridge(edge.Id, edge.Id, new GraphPoint(200f, 100f), 6f)];
        graph.SetViewport(new GraphViewport(0f, 0f, 0.25f));

        var ctx = Paint(graph);

        // The gap-erase stroke is Tokens.SurfaceSunken; the line and the arc share the edge's own
        // colour, so filtering the erase stroke out leaves exactly those two.
        var strokes = ctx.Rects.Where(r => r.Op == "StrokePath" && r.Color != ThemeManager.Current.SurfaceSunken).ToList();
        Assert.Equal(2, strokes.Count);
        float lineThickness = strokes[0].Thickness;
        float arcThickness = strokes[1].Thickness;
        Assert.Equal(4f, lineThickness, 3);
        Assert.Equal(lineThickness, arcThickness, 3);
    }

    private sealed class BridgeTestRouter(GraphPoint start, GraphPoint end) : IEdgeRouter
    {
        public EdgePath Route(in EdgeRouteContext context)
        {
            var path = new EdgePath();
            path.Add(new EdgeSegment(EdgeSegmentKind.MoveTo, start));
            path.Add(new EdgeSegment(EdgeSegmentKind.LineTo, end));
            return path;
        }
    }
}
