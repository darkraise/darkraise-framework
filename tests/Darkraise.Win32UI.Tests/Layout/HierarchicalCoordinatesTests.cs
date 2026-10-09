namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class HierarchicalCoordinatesTests
{
    private static readonly HierarchicalLayoutOptions Options = new();

    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static LayeredGraph Build(LayoutNode[] nodes, LayoutEdge[] edges, params LayoutOrderConstraint[] constraints) =>
        LayeredGraph.Build(new LayoutGraph(nodes, edges, constraints), 2f, swapAxes: false);

    private static void Order(LayeredGraph g, int layer, params int[] members)
    {
        g.Layers[layer].Clear();
        g.Layers[layer].AddRange(members);
        for (int i = 0; i < members.Length; i++)
            g.Position[members[i]] = i;
    }

    [Fact]
    public void ColumnsAreSpacedByWidthAndLayerSpacing()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var (x, y) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        Assert.Equal([0f, 80f, 160f], x);
        Assert.Equal([0f, 0f, 0f], y);
    }

    [Fact]
    public void NodesInAColumnStackWithNodeSpacing()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(0f, y[1]);
        Assert.Equal(36f, y[2]);
    }

    [Fact]
    public void GapWidensForArrivingEdgesWhenEdgeSpacingIsOn()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f"), Node("t")];
        var edges = nodes.Take(6).Select(n => new LayoutEdge(n.Id, "t")).ToArray();
        var g = Build(nodes, edges);
        var (x, _) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        // Six edges arrive at column 1: (6 + 1) × 8 = 56 beats the 40 layer spacing.
        Assert.Equal(96f, x[6]);
        var (plain, _) = HierarchicalCoordinates.Assign(g, Options with { EdgeSpacing = 0f })!.Value;
        Assert.Equal(80f, plain[6]);
    }

    [Fact]
    public void DummyChainSitsOnItsSourcesCentreLine()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        Order(g, 1, 1, 3);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(0f, y[1]);
        Assert.Equal(27f, y[0]);
        Assert.Equal(36f, y[3]);
        Assert.Equal(0f, y[2]);
    }

    [Fact]
    public void ConstraintAcrossColumnsHoldsAsAnInequality()
    {
        // w (layer 0) must sort before v (layer 1): Y(v) ≥ Y(w). Without the constraint v would sit at 0.
        var g = Build([Node("u"), Node("w"), Node("v")], [new("u", "v"), new("w", "v")], new LayoutOrderConstraint("w", "v"));
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(36f, y[1]);
        Assert.True(y[2] >= y[1]);
    }

    [Fact]
    public void StrictConstraintAgainstTheFlowSeparatesRows()
    {
        // v (layer 1) must sort before u (layer 0): Y(u) > Y(v), by at least the node spacing.
        var g = Build([Node("u"), Node("v")], [new("u", "v")], new LayoutOrderConstraint("v", "u"));
        var (_, y) = HierarchicalCoordinates.Assign(g, Options with { Compact = false })!.Value;
        Assert.Equal(0f, y[1]);
        Assert.Equal(16f, y[0]);
    }

    [Fact]
    public void CycleBetweenAlignmentAndConstraintDropsTheAlignment()
    {
        // Layer 1 is ordered [w, dummy-of-u] by hand; the constraint u before w wants Y(w) ≥ Y(u),
        // the column order wants u's dummy — and so u — below w. Dropping the alignment resolves it.
        // u→w keeps u in layer 0 (its nearest successor is w), so u→v spans two layers and gets a dummy.
        var g = Build(
            [Node("u"), Node("x"), Node("w"), Node("v")],
            [new("u", "v"), new("u", "w"), new("x", "w"), new("w", "v")],
            new LayoutOrderConstraint("u", "w")
        );
        Order(g, 1, 2, 4);
        var result = HierarchicalCoordinates.Assign(g, Options with { Compact = false });
        Assert.NotNull(result);
        var (_, y) = result.Value;
        Assert.Equal(0f, y[0]);
        Assert.Equal(0f, y[2]);
        Assert.Equal(36f, y[4]);
    }

    [Fact]
    public void BalanceMovesASourceDownToTheMedianOfItsTargets()
    {
        var g = Build([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        Assert.Equal(18f, y[0]);
        Assert.Equal(0f, y[1]);
        Assert.Equal(36f, y[2]);
    }

    [Fact]
    public void BalanceNeverIncreasesHeightOrBreaksSpacing()
    {
        var g = Build([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("a", "c"), new("b", "d"), new("c", "d")]);
        var (_, y) = HierarchicalCoordinates.Assign(g, Options)!.Value;
        float bottom = Enumerable.Range(0, g.RealCount).Max(i => y[i] + 20f);
        Assert.Equal(20f + 16f + 20f, bottom);
        Assert.True(y[2] >= y[1] + 36f);
        Assert.Equal(18f, y[0]);
        Assert.Equal(18f, y[3]);
    }

    [Fact]
    public void ACycleDetachesOnlyItsOwnBlocks()
    {
        // Two weak components. Left: a→b, b→c, a→c — the a→c dummy (index 6) aligns into a's
        // block; ordering b above that dummy plus the a-before-b constraint closes a block cycle
        // {a, b}. Right: p→m, m→q, p→q — the p→q dummy (index 7) aligns into p's block and is
        // residual under Kahn (downstream of the cycle) but on no cycle. Only the left dummy may
        // be detached: the right one must stay on p's centre line, nine units below its anchor.
        var g = Build(
            [Node("a"), Node("b"), Node("c"), Node("p"), Node("m"), Node("q")],
            [new("a", "b"), new("b", "c"), new("a", "c"), new("p", "m"), new("m", "q"), new("p", "q")],
            new LayoutOrderConstraint("a", "b")
        );
        Order(g, 1, 1, 6, 4, 7);
        var assigned = HierarchicalCoordinates.Assign(g, Options with { Compact = false });
        Assert.NotNull(assigned);
        var (_, y) = assigned!.Value;
        Assert.Equal(9f, y[7] - y[3]);
    }
}
