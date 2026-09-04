namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class HierarchicalOrderingTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static LayeredGraph Build(LayoutNode[] nodes, LayoutEdge[] edges, params LayoutOrderConstraint[] constraints) =>
        LayeredGraph.Build(new LayoutGraph(nodes, edges, constraints), 2f, swapAxes: false);

    [Fact]
    public void CountsInversionsBetweenAdjacentLayers()
    {
        var g = Build([Node("a1"), Node("a2"), Node("b1"), Node("b2")], [new("a1", "b2"), new("a2", "b1")]);
        Assert.Equal(1, HierarchicalOrdering.CountCrossings(g));
    }

    [Fact]
    public void SweepsRemoveATwist()
    {
        var g = Build([Node("a1"), Node("a2"), Node("b1"), Node("b2")], [new("a1", "b2"), new("a2", "b1")]);
        HierarchicalOrdering.Run(g, 4);
        Assert.Equal(0, HierarchicalOrdering.CountCrossings(g));
        for (int l = 0; l < g.Layers.Count; l++)
        for (int i = 0; i < g.Layers[l].Count; i++)
            Assert.Equal(i, g.Position[g.Layers[l][i]]);
    }

    [Fact]
    public void ConstrainedPairIsNeverInverted()
    {
        // The twist would be undone by swapping b1/b2, but b1 must stay before b2, so the sweep
        // has to swap the sources instead.
        var g = Build(
            [Node("a1"), Node("a2"), Node("b1"), Node("b2")],
            [new("a1", "b2"), new("a2", "b1")],
            new LayoutOrderConstraint("b1", "b2")
        );
        HierarchicalOrdering.Run(g, 4);
        Assert.Equal(0, HierarchicalOrdering.CountCrossings(g));
        Assert.True(g.Position[2] < g.Position[3]);
    }

    [Fact]
    public void PrecedenceIsAppliedEvenWhenNothingCrosses()
    {
        // Rank order puts s above t and nothing crosses, so no sweep would run; t must still end up first.
        var g = Build([Node("r"), Node("s"), Node("t")], [new("r", "s"), new("r", "t")], new LayoutOrderConstraint("t", "s"));
        HierarchicalOrdering.Run(g, 4);
        Assert.True(g.Position[2] < g.Position[1]);
        Assert.Equal([2, 1], g.Layers[1]);

        var single = Build([Node("s"), Node("t")], [], new LayoutOrderConstraint("t", "s"));
        HierarchicalOrdering.Run(single, 4);
        Assert.Equal([1, 0], single.Layers[0]);
    }

    [Fact]
    public void PrecedenceIsTransitiveThroughOtherLayers()
    {
        // b1 before x (layer 0) and x before b2: b1 must precede b2 in layer 1 even though no pair says so directly.
        var g = Build(
            [Node("x"), Node("b1"), Node("b2")],
            [new("x", "b1"), new("x", "b2")],
            new LayoutOrderConstraint("b1", "x"),
            new LayoutOrderConstraint("x", "b2")
        );
        var precedence = HierarchicalOrdering.SameLayerPrecedence(g);
        Assert.Contains((1, 2), precedence.Pairs);
        Assert.Equal([2], precedence.Successors[1]);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f")];
        LayoutEdge[] edges = [new("a", "e"), new("a", "f"), new("b", "d"), new("b", "f"), new("c", "d"), new("c", "e")];
        var first = Build(nodes, edges);
        var second = Build(nodes, edges);
        HierarchicalOrdering.Run(first, 8);
        HierarchicalOrdering.Run(second, 8);
        Assert.Equal(first.Position, second.Position);
    }

    [Fact]
    public void SingleLayerIsANoOp()
    {
        var g = Build([Node("a"), Node("b")], []);
        HierarchicalOrdering.Run(g, 4);
        Assert.Equal([0, 1], g.Layers[0]);
    }
}
