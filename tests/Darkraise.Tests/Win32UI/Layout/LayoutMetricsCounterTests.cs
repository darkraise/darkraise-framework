namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class LayoutMetricsCounterTests
{
    private static LayoutNode Node(string id, string? parent = null, float ox = 0f, float oy = 0f) =>
        new(id, new GraphSize(40f, 20f), parent, new GraphPoint(ox, oy));

    private static Dictionary<string, GraphPoint> At(params (string Id, float X, float Y)[] nodes) =>
        nodes.ToDictionary(n => n.Id, n => new GraphPoint(n.X, n.Y));

    [Fact]
    public void StraightChainHasNoCrossingsAndReportsExtentAndLength()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("b", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f)), 0);
        Assert.Equal(0, metrics.Crossings);
        Assert.Equal(0, metrics.StraightCrossings);
        Assert.Equal(0, metrics.Occlusions);
        Assert.Equal(200f, metrics.Width);
        Assert.Equal(20f, metrics.Height);
        Assert.Equal(80f, metrics.EdgeLength);
        Assert.Equal(0, metrics.Repaired);
    }

    [Fact]
    public void CountsAnOcclusionWhenTheStepPathRunsUnderACard()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 80f, 0f), ("c", 160f, 0f)), 0);
        Assert.Equal(1, metrics.Occlusions);
    }

    [Fact]
    public void CountsCrossingsOnStepAndStraightPaths()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 4f), ("b", 160f, 60f), ("c", 0f, 60f), ("d", 80f, 0f)), 0);
        Assert.Equal(1, metrics.Crossings);
        Assert.Equal(1, metrics.StraightCrossings);
    }

    [Fact]
    public void EdgesSharingANodeNeverCross()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "b"), new("a", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 20f), ("b", 80f, 0f), ("c", 80f, 40f)), 0);
        Assert.Equal(0, metrics.Crossings);
        Assert.Equal(0, metrics.StraightCrossings);
    }

    [Fact]
    public void BackLinkIsAStraightSegment()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("b", "a")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 80f, 0f)), 0);
        Assert.Equal(80f, metrics.EdgeLength);
        Assert.Equal(0, metrics.Occlusions);
    }

    [Fact]
    public void AttachedEndpointsUseTheirOwnBoxAndExtendTheExtent()
    {
        var graph = new LayoutGraph([Node("a"), Node("x", parent: "a", ox: 48f), Node("b")], [new("x", "b")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 200f, 0f)), 0);
        Assert.Equal(240f, metrics.Width);
        Assert.Equal(112f, metrics.EdgeLength);
        Assert.Equal(0, metrics.Occlusions);
    }

    [Fact]
    public void TopToBottomStepsOutOfTheBottomSide()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f), ("b", 0f, 40f), ("c", 0f, 80f)), 0, leftToRight: false);
        Assert.Equal(1, metrics.Occlusions);
        Assert.Equal(60f, metrics.EdgeLength);
    }

    [Fact]
    public void UnplacedAnchorsAreSkipped()
    {
        var graph = new LayoutGraph([Node("a"), Node("b")], [new("a", "b")]);
        var metrics = LayoutMetricsCounter.Count(graph, At(("a", 0f, 0f)), 3);
        Assert.Equal(0f, metrics.EdgeLength);
        Assert.Equal(40f, metrics.Width);
        Assert.Equal(3, metrics.Repaired);
    }

    [Fact]
    public void SegmentHelpers()
    {
        Assert.True(LayoutMetricsCounter.SegmentsCross(new(0f, 0f), new(10f, 10f), new(0f, 10f), new(10f, 0f)));
        Assert.False(LayoutMetricsCounter.SegmentsCross(new(0f, 0f), new(10f, 0f), new(5f, 0f), new(5f, 10f)));
        Assert.True(LayoutMetricsCounter.SegmentHitsRect(new(0f, 5f), new(20f, 5f), new GraphRect(5f, 0f, 10f, 10f)));
        Assert.False(LayoutMetricsCounter.SegmentHitsRect(new(0f, 15f), new(20f, 15f), new GraphRect(5f, 0f, 10f, 10f)));
    }
}
