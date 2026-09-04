namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayoutOrderRepairTests
{
    private static Dictionary<string, (int X, int Y)> At(params (string Id, int X, int Y)[] nodes) =>
        nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));

    [Fact]
    public void SatisfiedPairsAreLeftAlone()
    {
        var positions = At(("a", 0, 0), ("b", 10, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "b")], ["a", "b"]));
        Assert.Equal((0, 0), positions["a"]);
        Assert.Equal((10, 0), positions["b"]);
    }

    [Fact]
    public void ViolatedPairMovesAfterOntoBeforesRow()
    {
        var positions = At(("a", 0, 10), ("b", 0, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "b")], ["a", "b"]));
        Assert.Equal((0, 10), positions["a"]);
        Assert.Equal((1, 10), positions["b"]);
    }

    [Fact]
    public void TieBreaksOnTheLaterRankedKey()
    {
        var positions = At(("a", 5, 5), ("b", 5, 5));
        Assert.True(LayoutOrderRepair.Apply(positions, [], ["a", "b"]));
        Assert.Equal((5, 5), positions["a"]);
        Assert.Equal((6, 5), positions["b"]);
    }

    [Fact]
    public void ChainConvergesInOnePass()
    {
        var positions = At(("a", 0, 2), ("b", 0, 1), ("c", 0, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "b"), ("b", "c")], ["a", "b", "c"]));
        Assert.Equal((1, 2), positions["b"]);
        Assert.Equal((2, 2), positions["c"]);
    }

    [Fact]
    public void CyclicConstraintsDoNotSettle()
    {
        var positions = At(("a", 0, 0), ("b", 0, 0));
        Assert.False(LayoutOrderRepair.Apply(positions, [("a", "b"), ("b", "a")], ["a", "b"]));
    }

    [Fact]
    public void WithARowStepAViolatorGoesBelowNotBeside()
    {
        var positions = new Dictionary<string, GraphPoint> { ["a"] = new(100f, 100f), ["b"] = new(100f, 40f) };
        Assert.True(LayoutOrderRepair.Apply(positions, [new("a", "b")], ["a", "b"], 1f, out int repaired, _ => 36f));
        Assert.Equal(1, repaired);
        Assert.Equal(new GraphPoint(100f, 136f), positions["b"]);
    }

    [Fact]
    public void KeyMissingFromRankThrows()
    {
        var positions = At(("a", 0, 0), ("b", 0, 0));
        Assert.Throws<ArgumentException>(() => LayoutOrderRepair.Apply(positions, [], ["a"]));
    }

    [Fact]
    public void ConstraintsOnUnplacedKeysAreIgnored()
    {
        var positions = At(("a", 0, 0));
        Assert.True(LayoutOrderRepair.Apply(positions, [("a", "zz")], ["a"]));
        Assert.Equal((0, 0), positions["a"]);
    }

    [Fact]
    public void FloatVariantReportsHowManyMoved()
    {
        var positions = new Dictionary<string, GraphPoint>
        {
            ["a"] = new(0f, 10f),
            ["b"] = new(0f, 0f),
            ["c"] = new(0f, 10f),
        };
        bool settled = LayoutOrderRepair.Apply(positions, [new("a", "b")], ["a", "b", "c"], 2f, out int repaired);
        Assert.True(settled);
        Assert.Equal(new GraphPoint(2f, 10f), positions["b"]);
        Assert.Equal(new GraphPoint(4f, 10f), positions["c"]);
        Assert.Equal(2, repaired);
    }

    [Fact]
    public void RefusedResultCarriesNoPositions()
    {
        var result = LayoutResult.Refused("because");
        Assert.False(result.Applied);
        Assert.Equal("because", result.Refusal);
        Assert.Empty(result.Positions);
        Assert.Equal(LayoutMetrics.Empty, result.Metrics);
    }

    [Fact]
    public void SeparateAcrossPushesAStackedViolatorClearOfItsRowWithoutPassingAThird()
    {
        // The repair put b one unit beside a on a's row (both 100 wide), with c further east on
        // the same row: b must clear a, and must not be pushed past c, which it was ordered before.
        var graph = new LayoutGraph(
            [
                new LayoutNode("a", new GraphSize(100f, 20f)),
                new LayoutNode("b", new GraphSize(100f, 20f)),
                new LayoutNode("c", new GraphSize(100f, 20f)),
            ],
            [],
            [new("a", "b"), new("b", "c")]
        );
        var positions = new Dictionary<string, GraphPoint>
        {
            ["a"] = new(0f, 0f),
            ["b"] = new(1f, 0f),
            ["c"] = new(150f, 0f),
        };

        int moved = LayoutOrderRepair.SeparateAcross(graph, positions, 8f);

        Assert.Equal(2, moved);
        Assert.Equal(new GraphPoint(0f, 0f), positions["a"]);
        Assert.Equal(new GraphPoint(108f, 0f), positions["b"]);
        Assert.Equal(new GraphPoint(216f, 0f), positions["c"]);
    }

    [Fact]
    public void SeparateAcrossLeavesRowsStackedAtASmallerGapAlone()
    {
        var graph = new LayoutGraph(
            [new LayoutNode("a", new GraphSize(100f, 20f)), new LayoutNode("b", new GraphSize(100f, 20f))],
            []
        );
        var positions = new Dictionary<string, GraphPoint> { ["a"] = new(0f, 0f), ["b"] = new(0f, 24f) };

        Assert.Equal(0, LayoutOrderRepair.SeparateAcross(graph, positions, 16f));
        Assert.Equal(new GraphPoint(0f, 24f), positions["b"]);
    }

    [Fact]
    public void SeparateAcrossSweepsByAnchorNotByAChildHangingWest()
    {
        // b's child hangs 60 units west of it, so b's footprint starts before a's although b's
        // anchor is east of a's. The sweep must still treat a as the earlier card: b moves, a stays.
        var graph = new LayoutGraph(
            [
                new LayoutNode("a", new GraphSize(40f, 20f)),
                new LayoutNode("b", new GraphSize(40f, 20f)),
                new LayoutNode("c", new GraphSize(40f, 20f), "b", new GraphPoint(-60f, 0f)),
            ],
            [],
            [new("a", "b")]
        );
        var positions = new Dictionary<string, GraphPoint> { ["a"] = new(0f, 0f), ["b"] = new(10f, 0f) };

        Assert.Equal(1, LayoutOrderRepair.SeparateAcross(graph, positions, 4f));
        Assert.Equal(new GraphPoint(0f, 0f), positions["a"]);
        Assert.Equal(new GraphPoint(104f, 0f), positions["b"]);
    }

    [Fact]
    public void SeparateAcrossRoundsAPushedCardUpNeverShort()
    {
        var graph = new LayoutGraph(
            [new LayoutNode("a", new GraphSize(10.5f, 20f)), new LayoutNode("b", new GraphSize(10f, 20f))],
            []
        );
        var positions = new Dictionary<string, GraphPoint> { ["a"] = new(0f, 0f), ["b"] = new(3f, 0f) };

        // The requested zero gap is floored to one unit, so the push lands at 10.5 + 1 rounded up.
        Assert.Equal(1, LayoutOrderRepair.SeparateAcross(graph, positions, 0f));
        Assert.Equal(new GraphPoint(12f, 0f), positions["b"]);
    }

    [Fact]
    public void SeparateAcrossFloorsTheGapAtOneUnit()
    {
        // Zero-spacing options reach the sweep as a zero gap, and a zero gap leaves two boxes
        // flush — an overlap to the geometry gate. The sweep owns the floor so every layout
        // style inherits it.
        var graph = new LayoutGraph(
            [new LayoutNode("a", new GraphSize(40f, 20f)), new LayoutNode("b", new GraphSize(40f, 20f))],
            []
        );
        var positions = new Dictionary<string, GraphPoint> { ["a"] = new(0f, 0f), ["b"] = new(0f, 0f) };
        int moved = LayoutOrderRepair.SeparateAcross(graph, positions, 0f);
        float pushed = positions["b"].X;
        Assert.Equal(1, moved);
        Assert.True(pushed >= 41f, $"b at {pushed} is short of box width plus the floor");
    }
}
