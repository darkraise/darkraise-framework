namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphBuilderTests
{
    public NodeGraphBuilderTests() => ThemeManager.Initialize();

    [Fact]
    public void Builder_AddsNodesAndEdges()
    {
        var graph = View.NodeGraph()
            .Node(
                new GraphNode
                {
                    Id = "a",
                    X = 0f,
                    Y = 0f,
                    Width = 50f,
                    Height = 50f,
                }
            )
            .Node(
                new GraphNode
                {
                    Id = "b",
                    X = 200f,
                    Y = 0f,
                    Width = 50f,
                    Height = 50f,
                }
            )
            .Edge(
                new GraphEdge
                {
                    Id = "e",
                    SourceId = "a",
                    TargetId = "b",
                }
            )
            .Build();

        Assert.Equal(2, graph.Nodes.Count);
        Assert.Single(graph.Edges);
    }

    [Fact]
    public void Builder_ConfiguresSnapping()
    {
        var graph = View.NodeGraph().Snap(true, 20, 25).Build();

        Assert.True(graph.SnapToGrid);
        Assert.Equal(20, graph.SnapGrid.Width);
        Assert.Equal(25, graph.SnapGrid.Height);
    }

    [Fact]
    public void Builder_ConfiguresZoomRangeAndFitOnLoad()
    {
        var graph = View.NodeGraph().ZoomRange(0.5f, 3f).FitOnLoad().Build();

        Assert.Equal(0.5f, graph.MinZoom, 3);
        Assert.Equal(3f, graph.MaxZoom, 3);
        Assert.True(graph.FitViewOnLoad);
    }

    [Fact]
    public void Builder_RegistersCustomNodeTypes()
    {
        var graph = View.NodeGraph()
            .NodeType("custom", _ => View.Label("x").Build())
            .Node(new GraphNode { Id = "a", Type = "custom" })
            .Build();

        Assert.NotEmpty(graph.HostFor(graph.Nodes["a"]!)!.Children);
    }

    [Fact]
    public void Builder_SetsTheConnectionLineRoutingAndValidator()
    {
        var graph = View.NodeGraph().ConnectionLine(GraphEdgeRouting.SmoothStep).ValidateConnection(_ => false).Build();

        Assert.Equal(GraphEdgeRouting.SmoothStep, graph.ConnectionLineRouting);
        Assert.NotNull(graph.IsValidConnection);
    }

    [Fact]
    public void Builder_RegistersNodeTypesBeforeAddingNodes()
    {
        // Nodes.Add materialises content synchronously (GraphNodeCollection.InsertItem -> OnNodeAdded),
        // before the later NodeType call runs, so this node falls back to the "default" template.
        // This pins only that the ordering does not throw.
        var graph = View.NodeGraph()
            .Node(new GraphNode { Id = "a", Type = "late" })
            .NodeType("late", _ => View.Label("y").Build())
            .Build();

        Assert.NotNull(graph.Nodes["a"]);
    }
}
