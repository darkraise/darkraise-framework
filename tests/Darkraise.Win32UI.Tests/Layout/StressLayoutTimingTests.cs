namespace Darkraise.Win32UI.Tests;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Xunit.Abstractions;

[Collection("LayoutTiming")]
public class StressLayoutTimingTests(ITestOutputHelper output)
{
    private static long BestOfThree(Func<LayoutResult> run)
    {
        long best = long.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            var clock = Stopwatch.StartNew();
            var result = run();
            clock.Stop();
            Assert.True(result.Applied, result.Refusal);
            best = Math.Min(best, clock.ElapsedMilliseconds);
        }
        return best;
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void CorpusSizedComponentLaysOutWithinBudget()
    {
        var graph = LayoutTestGraphs.Clustered(7, 1, 1250, 1500, 300);
        new StressLayout().Compute(graph); // warm-up: JIT
        long best = BestOfThree(() => new StressLayout().Compute(graph));
        output.WriteLine($"1,250 nodes / 1,500 edges / 300 constraints: best of 3 = {best} ms");

        // The design budgets 150 ms in Release; Debug is gated at the same multiple Hierarchical uses.
        Assert.True(best < 1000, $"stress layout took {best} ms");
    }

    [Fact]
    public void DensityIsNoWorseThanOrganicWhereOrganicApplies()
    {
        static float Spread(LayoutGraph graph, IReadOnlyDictionary<string, GraphPoint> positions)
        {
            var lengths = graph
                .Edges.Select(e => (A: positions[graph.AnchorOf(e.SourceId)], B: positions[graph.AnchorOf(e.TargetId)]))
                .Select(p => MathF.Sqrt(((p.A.X - p.B.X) * (p.A.X - p.B.X)) + ((p.A.Y - p.B.Y) * (p.A.Y - p.B.Y))))
                .Where(l => l > 0f)
                .OrderBy(l => l)
                .ToArray();
            return lengths.Length == 0 ? 0f : lengths[^1] / lengths[lengths.Length / 2];
        }

        foreach (int seed in new[] { 1, 2, 3, 4, 5, 6, 7, 8, 11, 13, 21 })
        {
            var graph = LayoutTestGraphs.Clustered(seed, 1, 21, 25, 3);
            var organic = new OrganicLayout().Compute(graph);
            var stress = new StressLayout().Compute(graph);
            Assert.True(stress.Applied, stress.Refusal);
            float stressSpread = Spread(graph, stress.Positions);
            output.WriteLine(
                $"seed {seed}: stress spread {stressSpread:0.00}"
                    + (organic.Applied ? $", organic {Spread(graph, organic.Positions):0.00}" : ", organic refused")
            );
            if (organic.Applied)
                Assert.True(
                    stressSpread <= Spread(graph, organic.Positions) + 1e-3f,
                    $"seed {seed}: stress is sparser than organic"
                );
        }
    }
}
