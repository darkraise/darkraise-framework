namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class StressLayoutTests
{
    private static LayoutNode Node(string id, float w = 40f, float h = 20f) => new(id, new GraphSize(w, h));

    private static bool NoFootprintOverlaps(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions)
    {
        var rects = graph
            .Anchors.Select(a =>
            {
                var f = graph.Footprint(a.Id);
                var p = positions[a.Id];
                return new GraphRect(p.X + f.X, p.Y + f.Y, f.Width, f.Height);
            })
            .ToArray();
        for (int i = 0; i < rects.Length; i++)
        for (int j = i + 1; j < rects.Length; j++)
            if (rects[i].Overlaps(rects[j]))
                return false;
        return true;
    }

    [Fact]
    public void AnEmptyGraphAndASingleAnchorApply()
    {
        Assert.True(new StressLayout().Compute(new LayoutGraph([], [])).Applied);
        var one = new StressLayout().Compute(new LayoutGraph([Node("a")], []));
        Assert.True(one.Applied);
        Assert.Equal(new GraphPoint(0f, 0f), one.Positions["a"]);
    }

    [Fact]
    public void ConstraintsHoldNothingTiesNothingOverlapsAndNothingWasRepaired()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var graph = LayoutTestGraphs.Random(seed, 40, 55, 12, 6);
            var result = new StressLayout().Compute(graph);

            Assert.True(result.Applied, $"seed {seed}: {result.Refusal}");
            Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions), $"seed {seed} broke a constraint");
            Assert.True(HierarchicalLayoutTests.NoTies(result.Positions), $"seed {seed} tied");
            Assert.True(NoFootprintOverlaps(graph, result.Positions), $"seed {seed} overlapped");
            Assert.Equal(0, result.Metrics.Repaired);
            Assert.Equal(graph.Anchors.Count, result.Positions.Count);
            Assert.All(result.Positions.Values, p => Assert.True(p.X == MathF.Round(p.X) && p.Y == MathF.Round(p.Y)));
        }
    }

    [Fact]
    public void ATreeHasNoStraightCrossings()
    {
        var nodes = new List<LayoutNode> { Node("r") };
        var edges = new List<LayoutEdge>();
        for (int i = 0; i < 4; i++)
        {
            nodes.Add(Node($"a{i}"));
            edges.Add(new("r", $"a{i}"));
            for (int j = 0; j < 3; j++)
            {
                nodes.Add(Node($"b{i}_{j}"));
                edges.Add(new($"a{i}", $"b{i}_{j}"));
            }
        }
        var result = new StressLayout { Options = new() { WedgeOf = _ => Wedge.East } }.Compute(new LayoutGraph(nodes, edges));

        Assert.True(result.Applied);
        Assert.Equal(0, result.Metrics.StraightCrossings);
    }

    [Fact]
    public void ARingComesOutConvexInCycleOrder()
    {
        var nodes = Enumerable.Range(0, 6).Select(i => Node($"n{i}")).ToList();
        var edges = Enumerable.Range(0, 6).Select(i => new LayoutEdge($"n{i}", $"n{(i + 1) % 6}")).ToList();
        var result = new StressLayout().Compute(new LayoutGraph(nodes, edges));

        Assert.True(result.Applied);
        var p = Enumerable.Range(0, 6).Select(i => result.Positions[$"n{i}"]).ToArray();
        float sign = 0f;
        for (int i = 0; i < 6; i++)
        {
            var a = p[i];
            var b = p[(i + 1) % 6];
            var c = p[(i + 2) % 6];
            float cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
            if (sign == 0f)
                sign = MathF.Sign(cross);
            Assert.True(cross * sign > 0f, "ring is not convex in cycle order");
        }
    }

    [Fact]
    public void ComponentWrappedStressPreservesEveryInvariant()
    {
        var graph = LayoutTestGraphs.Clustered(4, 4, 12, 14, 3);
        var result = new ComponentLayout { Inner = new StressLayout() }.Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions));
        Assert.True(HierarchicalLayoutTests.NoTies(result.Positions));
        Assert.True(NoFootprintOverlaps(graph, result.Positions));
    }

    [Fact]
    public void AspectFollowsTheOption()
    {
        var graph = LayoutTestGraphs.Random(6, 40, 55, 0, 0);
        var wide = new StressLayout { Options = new() { TargetAspect = 3f } }
            .Compute(graph)
            .Metrics;
        var tall = new StressLayout { Options = new() { TargetAspect = 0.5f } }
            .Compute(graph)
            .Metrics;
        Assert.True(wide.Width / wide.Height > tall.Width / tall.Height);
    }
}
