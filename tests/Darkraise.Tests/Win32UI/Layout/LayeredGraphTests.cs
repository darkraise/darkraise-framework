namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayeredGraphTests
{
    private static LayoutNode Node(
        string id,
        float w = 40f,
        float h = 20f,
        string? parent = null,
        float ox = 0f,
        float oy = 0f
    ) => new(id, new GraphSize(w, h), parent, new GraphPoint(ox, oy));

    private static LayeredGraph Build(LayoutNode[] nodes, params LayoutEdge[] edges) =>
        LayeredGraph.Build(new LayoutGraph(nodes, edges), 2f, swapAxes: false);

    [Fact]
    public void ChainGetsOneLayerPerNode()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], new("a", "b"), new("b", "c"));
        Assert.Equal(3, g.RealCount);
        Assert.Equal([0, 1, 2], g.Layer);
        Assert.Equal(3, g.Layers.Count);
        Assert.Equal([1], g.Out[0]);
        Assert.Equal([1], g.In[2]);
    }

    [Fact]
    public void SourceIsPulledNextToItsNearestSuccessor()
    {
        var g = Build([Node("a"), Node("b"), Node("c"), Node("d")], new("a", "b"), new("b", "c"), new("d", "c"));
        Assert.Equal(1, g.Layer[3]);
    }

    [Fact]
    public void BackEdgeIsReversedForLayering()
    {
        var g = Build([Node("a"), Node("b")], new("a", "b"), new("b", "a"));
        Assert.Equal(0, g.Layer[0]);
        Assert.Equal(1, g.Layer[1]);
        Assert.Equal([1], g.Out[0]);
        Assert.Empty(g.Out[1]);
    }

    [Fact]
    public void RemoveCyclesReversesOnlyBackEdges()
    {
        var dag = LayeredGraph.RemoveCycles(3, [(0, 1), (1, 2), (2, 0)]);
        Assert.Equal([(0, 1), (1, 2), (0, 2)], dag);
    }

    [Fact]
    public void LongEdgeGetsADummyInEveryCrossedLayer()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], new("a", "b"), new("b", "c"), new("a", "c"));
        Assert.Equal(4, g.Count);
        int dummy = 3;
        Assert.Equal(1, g.Layer[dummy]);
        Assert.Equal(0, g.DummySource[dummy]);
        Assert.Equal(0f, g.Width[dummy]);
        Assert.Equal(2f, g.Height[dummy]);
        Assert.Equal([1, dummy], g.Out[0]);
        Assert.Equal([2], g.Out[dummy]);
        Assert.Equal([1, dummy], g.In[2]);
        Assert.Equal([1, dummy], g.Layers[1]);
        Assert.Equal(1, g.Position[dummy]);
    }

    [Fact]
    public void LongEdgesFromOneSourceShareTheirDummies()
    {
        var g = Build(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            new("a", "b"),
            new("b", "c"),
            new("c", "d"),
            new("a", "c"),
            new("a", "d")
        );
        // a→c crosses layer 1; a→d crosses layers 1 and 2: one dummy per (source, layer) → 2 dummies.
        Assert.Equal(6, g.Count);
        int d1 = 4,
            d2 = 5;
        Assert.Equal(1, g.Layer[d1]);
        Assert.Equal(2, g.Layer[d2]);
        Assert.Equal([2, d2], g.Out[d1]);
        Assert.Equal([3], g.Out[d2]);
    }

    [Fact]
    public void EdgesCollapseOntoAnchorsAndSelfLinksDrop()
    {
        var g = Build(
            [Node("a"), Node("x", parent: "a", ox: 48f), Node("b"), Node("y", parent: "b")],
            new("x", "b"),
            new("a", "y"),
            new("x", "y"),
            new("a", "x")
        );
        Assert.Equal(2, g.RealCount);
        Assert.Equal([1], g.Out[0]);
        Assert.Equal(88f, g.Width[0]);
        Assert.Equal(20f, g.Height[0]);
    }

    [Fact]
    public void SwapAxesExchangesWidthAndHeightAndFootprintOffsets()
    {
        var graph = new LayoutGraph([Node("a", 40f, 20f), Node("x", 10f, 10f, parent: "a", ox: -30f, oy: -5f)], []);
        var g = LayeredGraph.Build(graph, 2f, swapAxes: true);
        Assert.Equal(25f, g.Width[0]);
        Assert.Equal(70f, g.Height[0]);
        Assert.Equal(-5f, g.BoxX[0]);
        Assert.Equal(-30f, g.BoxY[0]);
    }

    [Fact]
    public void ConstraintsMapToAnchorIndices()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [], [new("b", "a")]);
        var g = LayeredGraph.Build(graph, 2f, swapAxes: false);
        Assert.Equal([(1, 0)], g.Constraints);
    }
}
