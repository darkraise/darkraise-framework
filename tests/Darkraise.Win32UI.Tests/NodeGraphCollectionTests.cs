namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphCollectionTests
{
    public NodeGraphCollectionTests() => ThemeManager.Initialize();

    private static NodeGraph TwoNodesOneEdge()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });
        graph.Nodes.Add(new GraphNode { Id = "b" });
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

    [Fact]
    public void Nodes_RejectDuplicateIds()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a" });

        Assert.Throws<ArgumentException>(() => graph.Nodes.Add(new GraphNode { Id = "a" }));
    }

    [Fact]
    public void Edges_RejectDuplicateIds()
    {
        var graph = TwoNodesOneEdge();

        Assert.Throws<ArgumentException>(() =>
            graph.Edges.Add(
                new GraphEdge
                {
                    Id = "e",
                    SourceId = "b",
                    TargetId = "a",
                }
            )
        );
    }

    [Fact]
    public void Nodes_AreLookupableById()
    {
        var graph = TwoNodesOneEdge();

        Assert.Equal("a", graph.Nodes["a"]!.Id);
        Assert.Null(graph.Nodes["missing"]);
        Assert.True(graph.Nodes.TryGet("b", out var b));
        Assert.Equal("b", b.Id);
    }

    [Fact]
    public void AddingANode_SetsItsOwner()
    {
        var graph = new NodeGraph();
        var node = new GraphNode { Id = "a" };
        graph.Nodes.Add(node);

        Assert.Same(graph, node.Owner);
    }

    [Fact]
    public void RemovingANode_RemovesItsIncidentEdges()
    {
        var graph = TwoNodesOneEdge();

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Single(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void RemovingANode_LeavesUnrelatedEdgesAlone()
    {
        var graph = TwoNodesOneEdge();
        graph.Nodes.Add(new GraphNode { Id = "c" });
        graph.Nodes.Add(new GraphNode { Id = "d" });
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e2",
                SourceId = "c",
                TargetId = "d",
            }
        );

        graph.Nodes.Remove(graph.Nodes["a"]!);

        Assert.Single(graph.Edges);
        Assert.Equal("e2", graph.Edges[0].Id);
    }

    [Fact]
    public void ClearingNodes_ClearsEdgesToo()
    {
        var graph = TwoNodesOneEdge();

        graph.Nodes.Clear();

        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.Edges);
    }

    [Fact]
    public void RemovingANode_ClearsItsOwner()
    {
        var graph = TwoNodesOneEdge();
        var a = graph.Nodes["a"]!;

        graph.Nodes.Remove(a);

        Assert.Null(a.Owner);
    }

    [Fact]
    public void SameIdReplace_PreservesIncidentEdges()
    {
        var graph = TwoNodesOneEdge();
        var oldA = graph.Nodes["a"]!;
        var newA = new GraphNode { Id = "a" };

        graph.Nodes[graph.Nodes.IndexOf(oldA)] = newA;

        Assert.Single(graph.Edges);
        Assert.Null(oldA.Owner);
        Assert.Same(graph, newA.Owner);
    }

    [Fact]
    public void DifferentIdReplace_CascadesTheOldNodesEdges()
    {
        var graph = TwoNodesOneEdge();
        var oldA = graph.Nodes["a"]!;

        graph.Nodes[graph.Nodes.IndexOf(oldA)] = new GraphNode { Id = "z" };

        Assert.Empty(graph.Edges);
        Assert.Equal(2, graph.Nodes.Count);
    }

    [Fact]
    public void ReplaceWithAForeignDuplicateId_Throws()
    {
        var graph = TwoNodesOneEdge();

        Assert.Throws<ArgumentException>(() => graph.Nodes[0] = new GraphNode { Id = "b" });
    }
}
