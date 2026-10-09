namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StraightOcclusionPassTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static Dictionary<string, GraphPoint> At(params (string Id, float X, float Y)[] nodes) =>
        nodes.ToDictionary(n => n.Id, n => new GraphPoint(n.X, n.Y));

    [Fact]
    public void MovesTheCardOffTheLineByTheLeastAmount()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f));
        int moved = StraightOcclusionPass.Run(graph, at, true, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(1, moved);
        Assert.Equal(0, LayoutMetricsCounter.Count(graph, at, 0, true, LayoutEdgeStyle.Straight).Occlusions);
        // The line is at y = 10; the card's top now clears it by a unit, going up because up and
        // down are equal and up comes first.
        Assert.Equal(new GraphPoint(80f, -11f), at["b"]);
        Assert.Equal(new GraphPoint(0f, 0f), at["a"]);
    }

    [Fact]
    public void NeverInvertsAnOrderConstraint()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")], [new LayoutOrderConstraint("a", "b")]);
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f));
        StraightOcclusionPass.Run(graph, at, true, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        // Up would put b above a, so it goes down instead.
        Assert.Equal(new GraphPoint(80f, 11f), at["b"]);
    }

    [Fact]
    public void StaysPutWithoutSlack()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("u"), Node("d")], [new("a", "c")]);
        // u and d sit exactly a spacing above and below b in its column.
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f), ("u", 80f, -36f), ("d", 80f, 36f));
        int moved = StraightOcclusionPass.Run(graph, at, true, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(0, moved);
        Assert.Equal(new GraphPoint(80f, 0f), at["b"]);
    }

    [Fact]
    public void ClearanceKeepsACurveOffTheCard()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f));
        StraightOcclusionPass.Run(graph, at, true, 16f, 16f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(new GraphPoint(80f, -27f), at["b"]);
    }

    [Fact]
    public void TopToBottomMovesAlongX()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = At(("a", 0f, 0f), ("b", 0f, 60f), ("c", 0f, 120f));
        StraightOcclusionPass.Run(graph, at, false, 16f, 0f, StraightOcclusionPass.DefaultPasses);
        Assert.Equal(new GraphPoint(-21f, 60f), at["b"]);
    }

    [Fact]
    public void HierarchicalStraightLeavesNoCardOnALine()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new HierarchicalLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(0, result.Metrics.Occlusions);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void TreeStraightLeavesNoCardOnALine()
    {
        var graph = new LayoutGraph([Node("r"), Node("m"), Node("l")], [new("r", "m"), new("m", "l"), new("r", "l")]);
        var result = new TreeLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(graph);
        Assert.Equal(0, result.Metrics.Occlusions);
    }
}
