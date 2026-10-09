namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class ComponentLayoutTests
{
    private static LayoutNode Node(string id, string? parent = null, float ox = 0f) =>
        new(id, new GraphSize(40f, 20f), parent, new GraphPoint(ox, 0f));

    private static ComponentLayout Packer() => new() { Inner = new HierarchicalLayout() };

    private sealed class Refusing : IGraphLayout
    {
        public LayoutResult Compute(LayoutGraph graph) => LayoutResult.Refused("nope");
    }

    [Fact]
    public void TwoChainsGoOntoShelves()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var result = Packer().Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        // Shelf width from area: sqrt(2 × 152 × 52 × 1.6) ≈ 159, so the second band wraps to a new shelf.
        Assert.Equal(new GraphPoint(0f, 52f), result.Positions["c"]);
        Assert.Equal(new GraphPoint(80f, 52f), result.Positions["d"]);
    }

    [Fact]
    public void WideShelfKeepsBandsSideBySide()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 400f },
        }.Compute(graph);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["c"]);
    }

    [Fact]
    public void IsolatedNodesFlowFirstAndBandsShiftDown()
    {
        var graph = new LayoutGraph([Node("p"), Node("q"), Node("a"), Node("b")], [new("a", "b")]);
        var result = Packer().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["p"]);
        Assert.Equal(new GraphPoint(56f, 0f), result.Positions["q"]);
        Assert.Equal(new GraphPoint(0f, 52f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 52f), result.Positions["b"]);
    }

    [Fact]
    public void ARowBandAlignsAnchorsOnOneY()
    {
        // b's presentation clearance extends above its anchor — a label over the card — so its
        // footprint top differs from a's. Their anchors must still share one Y, or the (Y, X)
        // order comparator stops falling through to X and the row is no longer order-safe.
        var graph = new LayoutGraph(
            [Node("a"), new LayoutNode("b", new GraphSize(40f, 20f), null, default, new GraphRect(0f, -30f, 40f, 50f))],
            [],
            [new LayoutOrderConstraint("a", "b")]
        );
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 400f },
        }.Compute(graph);
        Assert.True(result.Applied, result.Refusal ?? "");
        Assert.Equal(result.Positions["a"].Y, result.Positions["b"].Y);
        Assert.True(result.Positions["a"].X < result.Positions["b"].X);
    }

    [Fact]
    public void SeparateKeepsIsolatedNodesAsBands()
    {
        var graph = new LayoutGraph([Node("p"), Node("a"), Node("b")], [new("a", "b")]);
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { IsolatedNodes = IsolatedNodePlacement.Separate, ShelfWidth = 400f },
        }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["p"]);
    }

    [Fact]
    public void ComponentsWithOverlappingCrossConstrainedRanksMergeIntoOneBand()
    {
        // Ranks: a 0, c 1, d 2, b 3. Constraints a→d and b→c each cross the two chains, so the
        // chains' cross-constrained ranges [0, 3] and [1, 2] overlap: one band, laid out together.
        var graph = new LayoutGraph(
            [Node("a"), Node("c"), Node("d"), Node("b")],
            [new("a", "b"), new("c", "d")],
            [new("a", "d"), new("b", "c")]
        );
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 400f },
        }.Compute(graph);
        Assert.Equal(0f, result.Positions["a"].X);
        Assert.Equal(0f, result.Positions["c"].X);
        Assert.Equal(36f, result.Positions["c"].Y);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
    }

    [Fact]
    public void ComponentsWithOnlyInternalConstraintsStaySeparate()
    {
        // The same ranks, but every constraint stays inside its own chain: the bands have nothing
        // to say to each other and sit side by side on the shelf.
        var graph = new LayoutGraph(
            [Node("a"), Node("c"), Node("d"), Node("b")],
            [new("a", "b"), new("c", "d")],
            [new("a", "b"), new("c", "d")]
        );
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 400f },
        }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["c"]);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void AFreeBandIsNeverDroppedUnderAConstrainedOne()
    {
        // r and s are lone code roots, r before s; the chain c→d ranks between them but is
        // constrained only inside itself, so it is a free band: first on the shelf, top row.
        var graph = new LayoutGraph(
            [Node("r"), Node("c"), Node("d"), Node("s")],
            [new("c", "d")],
            [new("r", "s"), new("c", "d")]
        );
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 600f },
        }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["c"]);
        Assert.Equal(0f, result.Positions["r"].Y);
        Assert.True(result.Positions["r"].X > result.Positions["d"].X);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void TheLargestIslandComesFirst()
    {
        // a→b is listed first but x→y→z is the bigger island, so it leads the shelf.
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("x"), Node("y"), Node("z")],
            [new("a", "b"), new("x", "y"), new("y", "z")]
        );
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 600f },
        }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["x"]);
        Assert.Equal(new GraphPoint(232f, 0f), result.Positions["a"]);
    }

    [Fact]
    public void MergeBandsPutsUnconstrainedComponentsFirst()
    {
        var bands = ComponentLayout.MergeBands(
            [
                [0, 5],
                [1, 2],
                [3, 4],
            ],
            [0, 5, 1, 2]
        );
        Assert.Equal(
            [
                [3, 4],
                [0, 5, 1, 2],
            ],
            bands
        );
    }

    [Fact]
    public void CrossBandConstraintHoldsWithoutRepair()
    {
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("a", "b"), new("c", "d")],
            [new("b", "c")]
        );
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 400f },
        }.Compute(graph);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["c"]);
    }

    [Fact]
    public void LoneConstrainedNodesShareARow()
    {
        // Four isolated nodes chained by constraints: one row band, flowed with the flow gap.
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [],
            [new("a", "b"), new("b", "c"), new("c", "d")]
        );
        var result = new ComponentLayout { Inner = new HierarchicalLayout() }.Compute(graph);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.All(new[] { "a", "b", "c", "d" }, id => Assert.Equal(0f, result.Positions[id].Y));
        Assert.Equal([0f, 56f, 112f, 168f], new[] { "a", "b", "c", "d" }.Select(id => result.Positions[id].X));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void SingletonRunsBreakAtAWiderBand()
    {
        // a and d are lone constrained nodes; b→c is a band between them. Three bands, one shelf.
        var graph = new LayoutGraph(
            [Node("a"), Node("b"), Node("c"), Node("d")],
            [new("b", "c")],
            [new("a", "b"), new("c", "d")]
        );
        var result = new ComponentLayout
        {
            Inner = new HierarchicalLayout(),
            Options = new() { ShelfWidth = 600f },
        }.Compute(graph);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(72f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(152f, 0f), result.Positions["c"]);
        Assert.Equal(new GraphPoint(224f, 0f), result.Positions["d"]);
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void AttachedNodesTravelWithTheirBand()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", parent: "a", ox: 48f), Node("b")], [new("a", "b")]);
        var result = Packer().Compute(graph);
        Assert.Equal(new GraphPoint(128f, 0f), result.Positions["b"]);
        Assert.False(result.Positions.ContainsKey("x"));
    }

    [Fact]
    public void InnerRefusalPropagates()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("a", "b")]);
        var result = new ComponentLayout { Inner = new Refusing() }.Compute(graph);
        Assert.False(result.Applied);
        Assert.Equal("nope", result.Refusal);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f"), Node("g")];
        LayoutEdge[] edges = [new("a", "b"), new("c", "d"), new("d", "e"), new("c", "e")];
        var first = Packer().Compute(new LayoutGraph(nodes, edges));
        var second = Packer().Compute(new LayoutGraph(nodes, edges));
        Assert.Equal(first.Positions.OrderBy(p => p.Key), second.Positions.OrderBy(p => p.Key));
    }
}
