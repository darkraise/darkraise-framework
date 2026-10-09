namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class HierarchicalLayoutTests
{
    private static LayoutNode Node(
        string id,
        float w = 40f,
        float h = 20f,
        string? parent = null,
        float ox = 0f,
        float oy = 0f
    ) => new(id, new GraphSize(w, h), parent, new GraphPoint(ox, oy));

    internal static bool Holds(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions)
    {
        foreach (var c in graph.OrderConstraints)
        {
            var u = positions[c.BeforeId];
            var v = positions[c.AfterId];
            if (!(v.Y > u.Y || (v.Y == u.Y && v.X > u.X)))
                return false;
        }

        return true;
    }

    internal static bool NoTies(IReadOnlyDictionary<string, GraphPoint> positions) =>
        positions.Values.Distinct().Count() == positions.Count;

    [Fact]
    public void ChainIsOneStraightRow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(160f, 0f), result.Positions["c"]);
        Assert.Equal(0, result.Metrics.Crossings);
        Assert.Equal(200f, result.Metrics.Width);
    }

    [Fact]
    public void FanCentresTheSourceOnItsTargets()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.Equal(new GraphPoint(0f, 18f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(80f, 0f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(80f, 36f), result.Positions["c"]);
    }

    [Fact]
    public void LongEdgeKeepsTheMiddleColumnClearAtItsSourcesRow()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c"), new("a", "c")]);
        var result = new HierarchicalLayout().Compute(graph);
        var a = result.Positions["a"];
        var b = result.Positions["b"];
        Assert.Equal(new GraphPoint(80f, 0f), b);
        Assert.Equal(27f, a.Y);
        // a's centre line (a.Y + 10) is below b's bottom plus the node spacing, so the edge a→c runs clear of b.
        Assert.True(b.Y + 20f + 16f <= a.Y + 10f - 1f);
        Assert.Equal(0, result.Metrics.Occlusions);
    }

    [Fact]
    public void TopToBottomTransposesTheResult()
    {
        var graph = new LayoutGraph(
            [Node("a", 40f, 20f), Node("b", 40f, 20f), Node("c", 40f, 20f)],
            [new("a", "b"), new("b", "c")]
        );
        var result = new HierarchicalLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom } }.Compute(graph);
        Assert.Equal(new GraphPoint(0f, 0f), result.Positions["a"]);
        Assert.Equal(new GraphPoint(0f, 60f), result.Positions["b"]);
        Assert.Equal(new GraphPoint(0f, 120f), result.Positions["c"]);
    }

    [Fact]
    public void FootprintReservesRoomForAttachedChildren()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", parent: "a", ox: 48f), Node("b")], [new("a", "b")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.Equal(new GraphPoint(128f, 0f), result.Positions["b"]);
        Assert.False(result.Positions.ContainsKey("x"));
    }

    [Fact]
    public void ChildHangingLeftShiftsTheAnchorRight()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", 10f, 10f, parent: "a", ox: -30f), Node("b")], [new("a", "b")]);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.Equal(30f, result.Positions["a"].X);
        Assert.Equal(110f, result.Positions["b"].X);
    }

    [Fact]
    public void ConstraintsHoldAndNothingTies()
    {
        LayoutNode[] nodes = [Node("r"), Node("s"), Node("t"), Node("u"), Node("v"), Node("w")];
        LayoutEdge[] edges =
        [
            new("r", "s"),
            new("r", "t"),
            new("s", "u"),
            new("t", "u"),
            new("u", "v"),
            new("w", "v"),
            new("t", "w"),
        ];
        LayoutOrderConstraint[] constraints = [new("t", "s"), new("w", "u"), new("v", "w")];
        var graph = new LayoutGraph(nodes, edges, constraints);
        var result = new HierarchicalLayout().Compute(graph);
        Assert.True(result.Applied);
        Assert.True(Holds(graph, result.Positions));
        Assert.True(NoTies(result.Positions));
        Assert.Equal(0, result.Metrics.Repaired);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        LayoutNode[] nodes = [Node("a"), Node("b"), Node("c"), Node("d"), Node("e"), Node("f")];
        LayoutEdge[] edges =
        [
            new("a", "e"),
            new("a", "f"),
            new("b", "d"),
            new("b", "f"),
            new("c", "d"),
            new("c", "e"),
            new("f", "a"),
        ];
        var first = new HierarchicalLayout().Compute(new LayoutGraph(nodes, edges));
        var second = new HierarchicalLayout().Compute(new LayoutGraph(nodes, edges));
        Assert.Equal(first.Positions.OrderBy(p => p.Key), second.Positions.OrderBy(p => p.Key));
    }

    [Fact]
    public void EmptyGraphIsEmptyResult()
    {
        var result = new HierarchicalLayout().Compute(new LayoutGraph([], []));
        Assert.True(result.Applied);
        Assert.Empty(result.Positions);
    }

    [Fact]
    public void IsolatedNodesShareColumnZero()
    {
        var result = new HierarchicalLayout().Compute(new LayoutGraph([Node("a"), Node("b")], []));
        Assert.Equal(0f, result.Positions["a"].X);
        Assert.Equal(0f, result.Positions["b"].X);
        Assert.Equal(36f, result.Positions["b"].Y);
    }
}
