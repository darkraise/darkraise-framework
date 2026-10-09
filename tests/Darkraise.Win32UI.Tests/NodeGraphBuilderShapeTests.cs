namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderShapeTests
{
    public NodeGraphBuilderShapeTests() => ThemeManager.Initialize();

    [Fact]
    public void ShapeNodeAddsAPerimeterShape()
    {
        var graph = View.NodeGraph().ShapeNode("d", GraphShape.Diamond, "Ok?", 10f, 20f).Build();
        var node = graph.Nodes["d"]!;
        Assert.Equal("shape", node.Type);
        Assert.Equal(GraphShape.Diamond, node.Shape);
        Assert.Equal(EdgeAttachment.Perimeter, node.EdgeAttachment);
        Assert.Equal("Ok?", node.Label);
        Assert.Equal(10f, node.X);
    }

    [Fact]
    public void ExtensionsReturnTheirReceiver()
    {
        var node = new GraphNode { Id = "n", Type = "shape" }
            .Shape(GraphShape.Cloud)
            .Style(s => s.Dash = GraphDash.Dashed)
            .Perimeter();
        Assert.Equal(GraphShape.Cloud, node.Shape);
        Assert.Equal(GraphDash.Dashed, node.Style.Dash);

        var edge = new GraphEdge { SourceId = "a", TargetId = "b" }
            .Dash(GraphDash.Dotted)
            .Markers(GraphMarker.None, GraphMarker.TriangleHollow)
            .Waypoints(new GraphPoint(1f, 2f))
            .CornerRadius(9f);
        Assert.Equal(GraphDash.Dotted, edge.Dash);
        Assert.Equal(GraphMarker.TriangleHollow, edge.MarkerEnd);
        Assert.Single(edge.Waypoints);
        Assert.Equal(9f, edge.CornerRadius);
    }
}
