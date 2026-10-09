namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphMarkerSetTests
{
    public NodeGraphMarkerSetTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphEdge Edge) Edge(GraphMarker end, float strokeWidth = 2f)
    {
        var graph = NodeGraphEdgeStyleTests.TwoNodes();
        var edge = graph.Edges["e"]!;
        edge.MarkerEnd = end;
        edge.StrokeWidth = strokeWidth;
        return (graph, edge);
    }

    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Theory]
    [InlineData(GraphMarker.ArrowOpen)]
    [InlineData(GraphMarker.TriangleHollow)]
    [InlineData(GraphMarker.DiamondFilled)]
    [InlineData(GraphMarker.DiamondHollow)]
    [InlineData(GraphMarker.Circle)]
    [InlineData(GraphMarker.CircleHollow)]
    [InlineData(GraphMarker.Bar)]
    [InlineData(GraphMarker.CrowsFoot)]
    [InlineData(GraphMarker.Square)]
    public void EveryMarkerPaintsSomethingBeyondTheLine(GraphMarker marker)
    {
        var (plain, _) = Edge(GraphMarker.None);
        var (marked, _) = Edge(marker);
        Assert.True(Paint(marked).Rects.Count > Paint(plain).Rects.Count, $"{marker} painted nothing");
    }

    [Fact]
    public void HollowMarkersFillWithTheCanvasColour()
    {
        var (graph, _) = Edge(GraphMarker.TriangleHollow);
        var ctx = Paint(graph);
        Assert.Contains(ctx.Rects, r => r.Op == "FillPath" && r.Color == ThemeManager.Current.SurfaceSunken);
    }

    [Fact]
    public void MarkerSizeScalesWithStrokeWidth()
    {
        var (thin, _) = Edge(GraphMarker.ArrowClosed, 2f);
        var (thick, _) = Edge(GraphMarker.ArrowClosed, 4f);
        float thinW = Paint(thin).Rects.Where(r => r.Op == "FillPath").Max(r => MathF.Max(r.W, r.H));
        float thickW = Paint(thick).Rects.Where(r => r.Op == "FillPath").Max(r => MathF.Max(r.W, r.H));
        Assert.Equal(thinW * 2f, thickW, 1);
    }

    [Fact]
    public void TheDefaultWidthKeepsTheOriginalArrowSize()
    {
        var (graph, edge) = Edge(GraphMarker.ArrowClosed, 2f);
        var placement = graph.MarkerPlacementForTests(edge, atEnd: true)!.Value;
        var ctx = Paint(graph);
        var head = ctx.Rects.Where(r => r.Op == "FillPath").OrderByDescending(r => r.Sequence).First();
        // A 10-long, 10-wide arrowhead on a diagonal edge spans at most ~14 in either axis.
        Assert.InRange(MathF.Max(head.W, head.H), 8f, 15f);
        Assert.NotEqual(0f, placement.AngleRadians);
    }
}
