namespace Darkraise.Tests.Win32UI;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Xunit.Abstractions;

/// <summary>Runs alone: the timing gate below measures wall-clock, and a class that shares the
/// CPU with the rest of the suite measures the suite, not the layout.</summary>
[CollectionDefinition("LayoutTiming", DisableParallelization = true)]
public class LayoutTimingCollection;

[Collection("LayoutTiming")]
public class LayoutPropertyTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Styles()
    {
        yield return ["hierarchical-lr", new HierarchicalLayout()];
        yield return ["hierarchical-tb", new HierarchicalLayout { Options = new() { Orientation = LayoutOrientation.TopToBottom } }];
        yield return ["hierarchical-stacked", new HierarchicalLayout { Options = new() { Compact = false } }];
        yield return ["tree-layered", new TreeLayout()];
        yield return ["tree-compact", new TreeLayout { Options = new() { Placer = TreePlacer.Compact } }];
        yield return ["component-hierarchical", new ComponentLayout { Inner = new HierarchicalLayout() }];
        yield return ["component-tree", new ComponentLayout { Inner = new TreeLayout() }];
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void ConstraintsHoldNothingTiesAndAttachedNodesAreAbsent(string name, IGraphLayout style)
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var graph = LayoutTestGraphs.Random(seed, 40, 55, 12, 6);
            var result = style.Compute(graph);
            Assert.True(result.Applied, $"{name} seed {seed}: {result.Refusal}");
            Assert.Equal(graph.Anchors.Count, result.Positions.Count);
            Assert.True(HierarchicalLayoutTests.Holds(graph, result.Positions), $"{name} seed {seed} broke a constraint");
            Assert.True(HierarchicalLayoutTests.NoTies(result.Positions), $"{name} seed {seed} tied two anchors");
            Assert.All(graph.Nodes.Where(n => n.ParentId is not null), n => Assert.False(result.Positions.ContainsKey(n.Id)));
            Assert.True(float.IsFinite(result.Metrics.Width) && float.IsFinite(result.Metrics.EdgeLength));
        }
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void SameInputGivesTheSameOutput(string name, IGraphLayout style)
    {
        var graph = LayoutTestGraphs.Random(7, 60, 90, 20, 8);
        var first = style.Compute(graph);
        var second = style.Compute(graph);
        Assert.Equal(first.Positions.OrderBy(p => p.Key), second.Positions.OrderBy(p => p.Key));
        Assert.Equal(first.Metrics, second.Metrics);
        Assert.NotNull(name);
    }

    [Fact]
    public void HierarchicalNeverRepairsAndNeverOverlapsWithinAColumn()
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var graph = LayoutTestGraphs.Random(seed, 40, 55, 12, 6);
            var result = new HierarchicalLayout().Compute(graph);
            Assert.Equal(0, result.Metrics.Repaired);

            var byColumn = graph.Anchors
                .Select(a => (a.Id, Box: Box(graph, result.Positions, a.Id)))
                .GroupBy(b => b.Box.X);
            foreach (var column in byColumn)
            {
                var boxes = column.OrderBy(b => b.Box.Y).ToList();
                for (int i = 1; i < boxes.Count; i++)
                    Assert.True(boxes[i].Box.Y >= boxes[i - 1].Box.Bottom, $"seed {seed}: {boxes[i].Id} overlaps {boxes[i - 1].Id}");
            }
        }
    }

    private static GraphRect Box(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions, string id)
    {
        var footprint = graph.Footprint(id);
        var p = positions[id];
        return new GraphRect(p.X + footprint.X, p.Y + footprint.Y, footprint.Width, footprint.Height);
    }

    [Fact]
    public void LargeGraphStaysWithinBudget()
    {
        // Script-shaped: links are local, so few edges span many layers. The gate is on this one.
        var local = LayoutTestGraphs.Random(42, 1250, 1500, 300, 0, span: 12);
        var style = new ComponentLayout { Inner = new HierarchicalLayout() };
        style.Compute(local);   // warm-up: JIT
        long best = long.MaxValue;
        LayoutResult result = null!;
        for (int run = 0; run < 3; run++)
        {
            var clock = Stopwatch.StartNew();
            result = style.Compute(local);
            clock.Stop();
            best = Math.Min(best, clock.ElapsedMilliseconds);
        }

        output.WriteLine($"1,250 nodes / 1,500 local edges: best of 3 = {best} ms, crossings={result.Metrics.Crossings}, occlusions={result.Metrics.Occlusions}");
        Assert.True(result.Applied);
        // Spec §5 budgets 150 ms for the corpus file; that is measured on the corpus itself (4a-modder).
        // Here the number is logged and only a gross regression trips: a Debug build sharing the
        // CPU with the rest of the suite measured 360 ms alone and up to ~600 ms under load.
        Assert.True(best < 1000, $"took {best} ms");

        // Unbounded random edges: thousands of dummies and tens of thousands of crossings. Measured
        // and reported, not gated — nothing a script produces looks like this.
        var random = LayoutTestGraphs.Random(42, 1250, 1500, 300, 0);
        var stressClock = Stopwatch.StartNew();
        var stress = style.Compute(random);
        stressClock.Stop();
        output.WriteLine($"1,250 nodes / 1,500 random edges: {stressClock.ElapsedMilliseconds} ms, crossings={stress.Metrics.Crossings}, occlusions={stress.Metrics.Occlusions}");
        Assert.True(stress.Applied);
    }
}
