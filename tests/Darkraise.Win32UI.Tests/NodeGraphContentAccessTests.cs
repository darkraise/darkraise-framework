namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Custom node content is built once per node and never re-templated (NodeGraph.MaterialiseContent).
/// A host whose card reads a PAINT-time preference therefore has only two ways to follow a change
/// to it: rebuild the whole projection, or reach the live instance and tell it. Nothing exposed the
/// instance, so every such preference cost a reprojection.
/// </summary>
[Collection("ThemeManager")]
public class NodeGraphContentAccessTests
{
    public NodeGraphContentAccessTests() => ThemeManager.Initialize();

    private sealed class Card : Panel { }

    private static NodeGraph Canvas()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        return graph;
    }

    [Fact]
    public void ContentFor_ReturnsTheMaterialisedCustomContent()
    {
        var graph = Canvas();
        graph.RegisterNodeType("card", _ => new Card());
        var node = new GraphNode
        {
            Id = "1",
            Type = "card",
            Width = 60f,
            Height = 40f,
        };
        graph.Nodes.Add(node);

        Assert.IsType<Card>(graph.ContentFor(node));

        // Paired positive: a node whose type has no registration falls back to the built-in
        // "default" template (`fw:NodeGraph.cs:200` — MaterialiseContent's second TryGet — over
        // the registration RegisterBuiltInNodeTypes makes at `:65-68`), so it hosts the built-in
        // Label card rather than nothing. Asserting a DIFFERENT content type here is what proves
        // the assertion above is a real per-node lookup and not "the first child of anything".
        var bare = new GraphNode
        {
            Id = "2",
            Type = "unregistered",
            Width = 60f,
            Height = 40f,
        };
        graph.Nodes.Add(bare);
        var fallback = graph.ContentFor(bare);
        Assert.NotNull(fallback);
        Assert.IsNotType<Card>(fallback);
    }

    [Fact]
    public void ContentFor_IsNullForANodeThisGraphDoesNotHost()
    {
        var graph = Canvas();
        graph.RegisterNodeType("card", _ => new Card());
        var orphan = new GraphNode
        {
            Id = "9",
            Type = "card",
            Width = 60f,
            Height = 40f,
        };

        Assert.Null(graph.ContentFor(orphan));
    }

    [Fact]
    public void RemeasureNode_GrowsAnAutoSizedNodeToContentThatGrewInPlace()
    {
        var graph = Canvas();
        var label = new Label { Text = "a" };
        graph.RegisterNodeType("card", _ => label);
        var node = new GraphNode { Id = "1", Type = "card" };
        graph.Nodes.Add(node);
        var before = node.MeasuredWidth;

        label.Text = "a much longer text than the first";
        Assert.Equal(before, node.MeasuredWidth);

        graph.RemeasureNode(node);
        Assert.True(node.MeasuredWidth > before, $"{node.MeasuredWidth} after, {before} before");
    }
}
