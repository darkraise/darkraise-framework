namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphEdgeTagTests
{
    public NodeGraphEdgeTagTests() => ThemeManager.Initialize();

    private static NodeGraph TwoConnectedNodes(out GraphEdge edge)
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
                Width = 80f,
                Height = 40f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 200f,
                Y = 0f,
                Width = 80f,
                Height = 40f,
            }
        );
        edge = new GraphEdge
        {
            Id = "e",
            SourceId = "a",
            TargetId = "b",
        };
        graph.Edges.Add(edge);
        return graph;
    }

    [Fact]
    public void TagSurvivesARoutingChangeToTheEdge()
    {
        var graph = TwoConnectedNodes(out var edge);
        var payload = new object();

        edge.Tag = payload;
        edge.TargetHandleId = "in";

        Assert.Same(payload, edge.Tag);
        Assert.Same(payload, graph.Edges["e"]!.Tag);
    }

    /// <summary>
    /// A live object has no textual form, so it must not travel in the document — the same rule
    /// GraphNode.Tag already follows. A serializer that wrote it would either throw on a consumer
    /// type or silently write an empty object.
    /// </summary>
    [Fact]
    public void TagIsNotSerialized()
    {
        var graph = TwoConnectedNodes(out var edge);
        edge.Tag = "payload-marker";

        Assert.DoesNotContain("payload-marker", graph.ToJson(), StringComparison.Ordinal);
    }
}
