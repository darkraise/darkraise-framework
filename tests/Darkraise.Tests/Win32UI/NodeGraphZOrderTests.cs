namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphZOrderTests
{
    public NodeGraphZOrderTests() => ThemeManager.Initialize();

    /// <summary>Three overlapping nodes at the same spot, added in order a, b, c.</summary>
    internal static NodeGraph Stacked()
    {
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        foreach (string id in new[] { "a", "b", "c" })
            graph.Nodes.Add(new GraphNode { Id = id, X = 100f, Y = 100f, Width = 80f, Height = 40f });
        return graph;
    }

    private static string Order(NodeGraph graph) => string.Concat(graph.PaintOrderForTests.Select(n => n.Id));

    [Fact]
    public void DefaultZIndexIsZeroAndOrderIsListOrder()
    {
        var graph = Stacked();
        Assert.All(graph.Nodes, n => Assert.Equal(0, n.ZIndex));
        Assert.Equal("abc", Order(graph));
        Assert.Equal(0, graph.ResortCountForTests);
    }

    [Fact]
    public void RaisingAZIndexMovesTheHostToTheTop()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        Assert.Equal("bca", Order(graph));
        Assert.Equal(1, graph.ResortCountForTests);
    }

    [Fact]
    public void PaintOrderAndHitOrderAgree()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 5;

        Assert.Same(graph.Nodes["a"], graph.NodeAtForTests(120f, 120f));
        Assert.Equal("bca", Order(graph));
        Assert.Same(graph.Nodes["a"], graph.Children.OfType<GraphNodeHost>().Last().Node);
    }

    [Fact]
    public void EqualZIndexKeepsListOrder()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 2;
        graph.Nodes["b"]!.ZIndex = 2;
        Assert.Equal("cab", Order(graph));
    }

    [Fact]
    public void ANodeAddedLaterSlotsUnderAHigherZIndex()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        graph.Nodes.Add(new GraphNode { Id = "d", X = 100f, Y = 100f, Width = 80f, Height = 40f });
        Assert.Equal("bcda", Order(graph));
    }

    [Fact]
    public void AParentPaintsBeforeItsChildUnderEqualZIndex()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ParentId = "c"; // a is now c's child: c must paint first
        Assert.Equal("bca", Order(graph));
    }

    [Fact]
    public void ZIndexBeatsParentage()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ParentId = "c";
        graph.Nodes["c"]!.ZIndex = 1;
        Assert.Equal("bac", Order(graph)); // c raised above its own child; a (depth 1) still after b (depth 0)
    }

    [Fact]
    public void ReplacingANodeKeepsTheOrder()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        graph.Nodes[1] = new GraphNode { Id = "b", X = 100f, Y = 100f, Width = 80f, Height = 40f, ZIndex = 2 };
        Assert.Equal("cab", Order(graph));
    }

    [Fact]
    public void TheOverlayStaysLast()
    {
        var graph = Stacked();
        graph.Nodes["a"]!.ZIndex = 1;
        Assert.IsType<GraphOverlayLayer>(graph.Children[^1]);
    }

    [Fact]
    public void AGraphWithoutZIndexOrAttachmentNeverResortsOnAdd()
    {
        var graph = Stacked();
        for (int i = 0; i < 50; i++)
            graph.Nodes.Add(new GraphNode { Id = $"n{i}", X = i * 10f, Y = 0f, Width = 10f, Height = 10f });
        Assert.Equal(0, graph.ResortCountForTests);
    }

    [Fact(Skip = "Task 15 adds the JSON key")]
    public void ZIndexRoundTripsThroughJson()
    {
        var graph = Stacked();
        graph.Nodes["b"]!.ZIndex = -3;
        var copy = new NodeGraph();
        copy.LoadJson(graph.ToJson());
        Assert.Equal(-3, copy.Nodes["b"]!.ZIndex);
    }
}
