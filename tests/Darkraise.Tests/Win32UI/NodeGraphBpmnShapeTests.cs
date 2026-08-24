namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBpmnShapeTests
{
    public NodeGraphBpmnShapeTests() => ThemeManager.Initialize();

    private static (NodeGraph Graph, GraphNode Node) Node(GraphShape shape, float w = 40f, float h = 40f)
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        var node = new GraphNode
        {
            Id = "b",
            Type = "shape",
            Shape = shape,
            X = 50f,
            Y = 50f,
            Width = w,
            Height = h,
        };
        graph.Nodes.Add(node);
        return (graph, node);
    }

    private static RecordingDrawingContext Paint(NodeGraph graph)
    {
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(graph, ctx, 800, 600);
        return ctx;
    }

    [Fact]
    public void AnIntermediateEventPaintsTwoRings()
    {
        var (graph, _) = Node(GraphShape.BpmnIntermediateEvent);
        var ctx = Paint(graph);
        Assert.True(ctx.Rects.Count(r => r.Op == "StrokePath") + ctx.Rects.Count(r => r.Op == "DrawEllipse") >= 2);
    }

    [Fact]
    public void AnEndEventStrokesThickerThanAStartEvent()
    {
        var (startGraph, _) = Node(GraphShape.BpmnStartEvent);
        var (endGraph, _) = Node(GraphShape.BpmnEndEvent);
        float start = Paint(startGraph).Rects.Where(r => r.Op is "StrokePath" or "DrawEllipse").Max(r => r.Thickness);
        float end = Paint(endGraph).Rects.Where(r => r.Op is "StrokePath" or "DrawEllipse").Max(r => r.Thickness);
        Assert.True(end > start);
    }

    [Fact]
    public void ATimerEventPaintsItsIcon()
    {
        var (graph, node) = Node(GraphShape.BpmnStartEvent);
        node.ShapeData = new GraphShapeData { EventIcon = BpmnEventIcon.Timer };
        int without = Paint(graph).Rects.Count;
        node.ShapeData.EventIcon = BpmnEventIcon.None;
        int none = Paint(graph).Rects.Count;
        Assert.True(without > none, "the timer glyph should add paint operations");
    }

    [Fact]
    public void AParallelGatewayPaintsAPlus()
    {
        var (graph, _) = Node(GraphShape.BpmnParallelGateway, 50f, 50f);
        var ctx = Paint(graph);
        // Two lines crossing at the centre of the 50x50 box at (75,75): one horizontal, one vertical.
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.H < 1f && r.W > 10f);
        Assert.Contains(ctx.Rects, r => r.Op == "DrawLine" && r.W < 1f && r.H > 10f);
    }

    [Theory]
    [InlineData(GraphShape.BpmnStartEvent)]
    [InlineData(GraphShape.BpmnExclusiveGateway)]
    [InlineData(GraphShape.BpmnDataObject)]
    [InlineData(GraphShape.BpmnDataStore)]
    public void EventsGatewaysAndDataHavePerimetersInsideTheirBox(GraphShape shape)
    {
        var g = ShapeGeometryRegistry.For(shape);
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI / 4f;
            var p = g.PerimeterToward(60f, 60f, new GraphPoint(30f + MathF.Cos(a) * 1000f, 30f + MathF.Sin(a) * 1000f));
            Assert.InRange(p.X, -0.5f, 60.5f);
            Assert.InRange(p.Y, -0.5f, 60.5f);
        }
    }
}
