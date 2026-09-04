namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class EdgeStyleTests
{
    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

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
    public void OrthogonalTreeWidensTheGapForArrivingEdges()
    {
        // Six children: (6 + 1) × 8 = 56 beats the 40 layer spacing.
        var result = new TreeLayout().Compute(Fan(6));
        Assert.Equal(96f, result.Positions["c0"].X);
        var straight = new TreeLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(Fan(6));
        Assert.Equal(80f, straight.Positions["c0"].X);
        // Three children: 32 does not.
        Assert.Equal(80f, new TreeLayout().Compute(Fan(3)).Positions["c0"].X);
    }

    [Fact]
    public void CompactTreeWidensTheGapToo()
    {
        var wide = new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }.Compute(Fan(6));
        Assert.Equal(96f, wide.Positions["c0"].X);
        var straight = new TreeLayout
        {
            Options = new() { Placer = TreePlacer.Compact, EdgeStyle = LayoutEdgeStyle.Curved },
        }.Compute(Fan(6));
        Assert.Equal(80f, straight.Positions["c0"].X);
    }

    [Fact]
    public void StraightHierarchicalKeepsThePlainLayerSpacing()
    {
        Assert.Equal(96f, new HierarchicalLayout().Compute(Fan(6)).Positions["c0"].X);
        var straight = new HierarchicalLayout { Options = new() { EdgeStyle = LayoutEdgeStyle.Straight } }.Compute(Fan(6));
        Assert.Equal(80f, straight.Positions["c0"].X);
    }

    [Fact]
    public void TheCounterMeasuresStraightSegmentsInStraightMode()
    {
        var graph = new LayoutGraph([Node("a"), Node("b"), Node("c")], [new("a", "c")]);
        var at = new Dictionary<string, GraphPoint>
        {
            ["a"] = new(0f, 0f),
            ["b"] = new(80f, 0f),
            ["c"] = new(160f, 0f),
        };
        var step = LayoutMetricsCounter.Count(graph, at, 0);
        var straight = LayoutMetricsCounter.Count(graph, at, 0, true, LayoutEdgeStyle.Straight);
        Assert.Equal(1, step.Occlusions);
        Assert.Equal(1, straight.Occlusions);
        // Centre to centre, against the step path's edge-to-edge 120.
        Assert.Equal(160f, straight.EdgeLength);
        Assert.Equal(120f, step.EdgeLength);

        // A crossing the step path has that the straight one does not.
        var cross = new LayoutGraph([Node("a"), Node("b"), Node("c"), Node("d")], [new("a", "b"), new("c", "d")]);
        var crossAt = new Dictionary<string, GraphPoint>
        {
            ["a"] = new(0f, 4f),
            ["b"] = new(160f, 60f),
            ["c"] = new(0f, 60f),
            ["d"] = new(80f, 0f),
        };
        var stepCross = LayoutMetricsCounter.Count(cross, crossAt, 0);
        var straightCross = LayoutMetricsCounter.Count(cross, crossAt, 0, true, LayoutEdgeStyle.Straight);
        Assert.Equal(stepCross.StraightCrossings, straightCross.Crossings);
        Assert.Equal(straightCross.StraightCrossings, straightCross.Crossings);
    }
}
