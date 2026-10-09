namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class TreeLayoutTests
{
    private static LayoutNode Node(string id, float w = 40f, float h = 20f) => new(id, new GraphSize(w, h));

    private static LayoutGraph Fan(int children)
    {
        var nodes = new List<LayoutNode> { Node("r") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < children; i++)
        {
            nodes.Add(Node($"c{i}"));
            edges.Add(new("r", $"c{i}"));
        }

        return new LayoutGraph(nodes, edges);
    }

    [Fact]
    public void ChainIsARow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(160f, 0f), result.Positions["c"]);
    }

    [Fact]
    public void ParentIsCentredOnItsChildren()
    {
        var result = new TreeLayout().Compute(Fan(2));
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["r"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["c0"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["c1"]);
    }

    [Fact]
    public void LeadingAlignsTheParentWithItsFirstChild()
    {
        var result = new TreeLayout { Options = new() { ParentAlignment = ParentAlignment.Leading } }.Compute(Fan(2));
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["r"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["c0"]);
    }

    [Fact]
    public void ContoursLetSiblingSubtreesNest()
    {
        // r → a (leaf), r → b → {b1, b2}. b's subtree is two rows tall at depth 2, one at depth 1.
        var graph = new LayoutGraph(
            [Node("r"), Node("a"), Node("b"), Node("b1"), Node("b2")],
            [new("r", "a"), new("r", "b"), new("b", "b1"), new("b", "b2")]
        );
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(160f, 18f), result.Positions["b1"]);
        Assert.Equal(new GraphPoint(160f, 54f), result.Positions["b2"]);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["r"]);
    }

    [Fact]
    public void CompactPlacerPutsAWideFanInAGrid()
    {
        // Six orthogonal edges into the grid: the gap before it is (6 + 1) × 8 = 56, not 40.
        var result = new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }.Compute(Fan(6));
        Assert.Equal(new GraphPoint(96f, 0f), result.Positions["c0"]);
        Assert.Equal(new GraphPoint(176f, 0f), result.Positions["c1"]);
        Assert.Equal(new GraphPoint(256f, 0f), result.Positions["c2"]);
        Assert.Equal(new GraphPoint(96f, 36f), result.Positions["c3"]);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["r"]);
    }

    [Fact]
    public void CompactPlacerKeepsSmallFansInOneColumn()
    {
        var result = new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }.Compute(Fan(3));
        Assert.Equal(80f, result.Positions["c2"].X);
        Assert.Equal(72f, result.Positions["c2"].Y);
    }

    [Fact]
    public void NonTreeEdgesAreIgnoredForPlacement()
    {
        // Breadth-first from a reaches c through a→c first, so b→c is the non-tree edge and c is a's second child.
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["c"]);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["a"]);
    }

    [Fact]
    public void CycleOnlyComponentStartsAtItsLowestRank()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("b", "a"), new("a", "b")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(0f, result.Positions["a"].X);
        Assert.Equal(80f, result.Positions["b"].X);
    }

    [Fact]
    public void ForestStacksTreesInRootOrder()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var result = new TreeLayout().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(0f, 52f), result.Positions["c"]);
    }

    [Fact]
    public void TopToBottomTransposes()
    {
        var result = new TreeLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom } }.Compute(Fan(2));
        Assert.Equal(new GraphPoint(0f, 60f), result.Positions["c0"]);
        Assert.Equal(new GraphPoint(56f, 60f), result.Positions["c1"]);
        Assert.Equal(new GraphPoint(28f, 0f), result.Positions["r"]);
    }

    [Fact]
    public void ConstraintsAreRepairedAndCounted()
    {
        var graph = new LayoutGraph([Node("r"), Node("a"), Node("b")], [new("r", "a"), new("r", "b")], [new("b", "a")]);
        var result = new TreeLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.True(HierarchicalLayoutTests.NoTies(result.Positions));
        // The repair moved one card beside its predecessor; separating the two counts the second.
        Assert.Equal(2, result.Metrics.Repaired);
    }
}
