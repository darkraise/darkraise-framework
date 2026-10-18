namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphSelectionBatchTests
{
    public NodeGraphSelectionBatchTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodesOneEdge()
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

    private static void SelectAllThree(NodeGraph graph)
    {
        graph.ClearSelection();
        graph.SelectNode(graph.Nodes["a"]!);
        graph.SelectNode(graph.Nodes["b"]!, additive: true);
        graph.SelectEdge(graph.Edges["e"]!, additive: true);
    }

    [Fact]
    public void WithoutABatch_EachSelectionCallRaisesSelectionChanged()
    {
        var graph = TwoNodesOneEdge();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        SelectAllThree(graph);

        Assert.True(fired >= 3);
    }

    [Fact]
    public void ABatch_RaisesSelectionChangedOnceAtTheEnd()
    {
        var graph = TwoNodesOneEdge();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.BeginSelectionBatch();
        SelectAllThree(graph);
        Assert.Equal(0, fired);
        graph.EndSelectionBatch();

        Assert.Equal(1, fired);
        Assert.Equal(2, graph.SelectedNodes.Count);
        Assert.Single(graph.SelectedEdges);
    }

    [Fact]
    public void NestedBatches_RaiseOnlyWhenTheOutermostEnds()
    {
        var graph = TwoNodesOneEdge();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.BeginSelectionBatch();
        graph.BeginSelectionBatch();
        SelectAllThree(graph);
        graph.EndSelectionBatch();
        Assert.Equal(0, fired);
        graph.EndSelectionBatch();

        Assert.Equal(1, fired);
    }

    [Fact]
    public void AnUnbalancedEnd_DoesNotBreakTheNextBatch()
    {
        var graph = TwoNodesOneEdge();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.EndSelectionBatch();
        graph.BeginSelectionBatch();
        SelectAllThree(graph);
        Assert.Equal(0, fired);
        graph.EndSelectionBatch();

        Assert.Equal(1, fired);
    }

    [Fact]
    public void ABatchWithNoSelectionChange_RaisesNothing()
    {
        var graph = TwoNodesOneEdge();
        int fired = 0;
        graph.SelectionChanged += (_, _) => fired++;

        graph.BeginSelectionBatch();
        graph.EndSelectionBatch();

        Assert.Equal(0, fired);
    }
}
