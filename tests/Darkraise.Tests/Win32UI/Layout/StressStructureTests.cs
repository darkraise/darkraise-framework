namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressStructureTests
{
    private static LayoutNode Node(string id, int? rank = null) => new(id, new GraphSize(40f, 20f), PlacementRank: rank);

    [Fact]
    public void ForestFollowsRankAndChildrenAreInRankOrder()
    {
        // r links to b and a; a ranks before b, so a is the first child.
        var graph = new LayoutGraph([Node("r", 0), Node("b", 2), Node("a", 1)], [new("r", "b"), new("r", "a")]);
        var s = StressStructure.Build(graph);

        Assert.Equal(3, s.Count);
        Assert.Equal(new[] { 0 }, s.Roots);
        Assert.Equal(-1, s.Parent[0]);
        Assert.Equal(0, s.Parent[s.Index["a"]]);
        Assert.Equal(new[] { s.Index["a"], s.Index["b"] }, s.Children[0]);
        Assert.Equal(1, s.Depth[s.Index["b"]]);
        Assert.Equal(2, s.Leaves[0]);
        Assert.Equal(1, s.Height[0]);
        Assert.Equal(0, s.Height[s.Index["a"]]);
    }

    [Fact]
    public void EdgesCollapseOntoAnchorsAndDedupe()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), new LayoutNode("c", new GraphSize(10f, 10f), "b", new GraphPoint(50f, 0f))],
            [new("a", "c"), new("a", "b"), new("b", "a"), new("a", "a")]
        );
        var s = StressStructure.Build(graph);

        Assert.Equal(2, s.Count);
        Assert.Equal(new[] { 1 }, s.Adjacent[0]);
        Assert.Equal(new[] { 0 }, s.Adjacent[1]);
        Assert.True(s.AreAdjacent(0, 1));
        Assert.False(s.AreAdjacent(0, 0));
    }

    [Fact]
    public void ACycleClosedByANonTreeEdgeIsARingInCycleOrder()
    {
        // BFS from a reaches b and d as children and c under b; c–d closes the cycle. The ring
        // starts at the lowest common ancestor and walks the cycle, so consecutive members are
        // adjacent and the last closes back to the first.
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("b", "c"), new("c", "d"), new("d", "a")]
        );
        var s = StressStructure.Build(graph);

        var ring = Assert.Single(s.Rings);
        Assert.Equal(4, ring.Length);
        Assert.Equal(0, ring[0]);
        Assert.Equal(new[] { 0, 1, 2, 3 }, ring.OrderBy(i => i).ToArray());
        for (int k = 0; k < ring.Length; k++)
            Assert.True(
                s.AreAdjacent(ring[k], ring[(k + 1) % ring.Length]),
                $"ring members {ring[k]} and {ring[(k + 1) % ring.Length]} are not linked"
            );
    }

    [Fact]
    public void ATwoCycleIsNotARing()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("a", "b"), new("b", "a")]);
        Assert.Empty(StressStructure.Build(graph).Rings);
    }

    [Fact]
    public void DisconnectedAnchorsBecomeTheirOwnRoots()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b")]);
        var s = StressStructure.Build(graph);
        Assert.Equal(new[] { 0, 2 }, s.Roots);
        Assert.Equal(new[] { 0, 1, 2 }, s.BfsOrder);
    }
}
