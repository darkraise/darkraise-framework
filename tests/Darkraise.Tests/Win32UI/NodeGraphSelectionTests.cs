namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphSelectionTests
{
    public NodeGraphSelectionTests() => ThemeManager.Initialize();

    private static NodeGraph ThreeNodes()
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
                X = 200f,
                Y = 0f,
                Width = 100f,
                Height = 50f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "c",
                X = 400f,
                Y = 0f,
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
                Routing = GraphEdgeRouting.Straight,
            }
        );
        return graph;
    }

    [Fact]
    public void SelectNode_ReplacesTheSelectionByDefault()
    {
        var graph = ThreeNodes();

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
        Assert.False(graph.Nodes["a"]!.Selected);
    }

    [Fact]
    public void SelectNode_Additive_AccumulatesAndToggles()
    {
        var graph = ThreeNodes();

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        Assert.Equal(2, graph.SelectedNodes.Count);

        graph.SelectNode(graph.Nodes["a"]!, additive: true);
        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
    }

    [Fact]
    public void UnselectableNodes_AreNeverSelected()
    {
        var graph = ThreeNodes();
        graph.Nodes["a"]!.Selectable = false;

        graph.SelectNode(graph.Nodes["a"]!);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void SelectEdge_ClearsNodeSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.SelectEdge(graph.Edges["e"]!);

        Assert.Empty(graph.SelectedNodes);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void ClearSelection_EmptiesBothSets()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectEdge(graph.Edges["e"]!, additive: true);

        graph.ClearSelection();

        Assert.Empty(graph.SelectedNodes);
        Assert.Empty(graph.SelectedEdges);
    }

    [Fact]
    public void SelectAll_TakesEveryNodeAndEdge()
    {
        var graph = ThreeNodes();

        graph.SelectAll();

        Assert.Equal(3, graph.SelectedNodes.Count);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void SelectionChanged_FiresOnceForEachRealChange()
    {
        var graph = ThreeNodes();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["a"]!);
        graph.ClearSelection();

        Assert.Equal(2, fired);
    }

    [Fact]
    public void PressingBlankCanvas_ClearsTheSelection()
    {
        var graph = ThreeNodes();
        graph.SelectNode(graph.Nodes["a"]!);

        graph.OnMouseDown(MouseButton.Left, 700, 500);
        graph.OnMouseUp(MouseButton.Left, 700, 500);

        Assert.Empty(graph.SelectedNodes);
    }

    [Fact]
    public void PressingAnEdge_SelectsIt()
    {
        var graph = ThreeNodes();

        // The straight edge runs from (100, 25) to (200, 25).
        graph.OnMouseDown(MouseButton.Left, 150, 25);
        graph.OnMouseUp(MouseButton.Left, 150, 25);

        Assert.Single(graph.SelectedEdges);
        Assert.Equal("e", graph.SelectedEdges[0].Id);
    }

    [Fact]
    public void PressingANodeHost_SelectsItsNode()
    {
        var graph = ThreeNodes();
        var host = graph.HostFor(graph.Nodes["b"]!)!;

        host.OnMouseDown(MouseButton.Left, 10, 10);
        host.OnMouseUp(MouseButton.Left, 10, 10);

        Assert.Single(graph.SelectedNodes);
        Assert.Equal("b", graph.SelectedNodes[0].Id);
    }
}
