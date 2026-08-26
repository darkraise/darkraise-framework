namespace Darkraise.Tests.Win32UI;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit.Abstractions;

/// <summary>Shares the non-parallel timing collection with the layout gate: wall-clock is the
/// assertion, and a class sharing the CPU with the suite measures the suite.</summary>
[Collection("LayoutTiming")]
public class NodeGraphRoutingTimingTests(ITestOutputHelper output)
{
    private const int Columns = 25;

    private const int Rows = 50;

    private const int EdgeCount = 1200;

    /// <summary>A 25 × 50 grid of cards, 150 × 80 apart, with local step edges — a script's links
    /// rarely span more than a dozen ranks. <paramref name="jitter"/> shifts every card by up to
    /// that many units so the corridor merge has to work for its cells.</summary>
    private static NodeGraph Build(float jitter)
    {
        ThemeManager.Initialize();
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
            RouteAroundObstacles = true,
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        int n = Columns * Rows;
        for (int i = 0; i < n; i++)
        {
            float dx = jitter == 0f ? 0f : (((i * 7) % 7) - 3f) * (jitter / 3f);
            float dy = jitter == 0f ? 0f : (((i * 11) % 7) - 3f) * (jitter / 3f);
            graph.Nodes.Add(new GraphNode
            {
                Id = $"n{i}",
                X = ((i % Columns) * 150f) + dx,
                Y = ((i / Columns) * 80f) + dy,
                Width = 100f,
                Height = 40f,
            });
        }

        for (int i = 0; i < EdgeCount; i++)
        {
            int source = (i * 7919) % n;
            int target = Math.Min(n - 1, source + 1 + ((i * 31) % 12));
            if (target == source)
                target = (source + 1) % n;
            graph.Edges.Add(new GraphEdge { Id = $"e{i}", SourceId = $"n{source}", TargetId = $"n{target}", Routing = GraphEdgeRouting.SmoothStep });
        }

        return graph;
    }

    private long BestOfThree(NodeGraph graph, string label)
    {
        long best = long.MaxValue;
        EdgeRoutingMetrics metrics = null!;
        for (int run = 0; run < 3; run++)
        {
            graph.InvalidateEdgeGeometryForTests();
            var clock = Stopwatch.StartNew();
            graph.EnsureEdgesRouted();
            foreach (var edge in graph.Edges)
                graph.PolylineFor(edge);
            clock.Stop();
            best = Math.Min(best, clock.ElapsedMilliseconds);
            metrics = graph.LastRoutingMetrics!;
        }

        output.WriteLine($"{label}: best of 3 = {best} ms (routing {metrics.ElapsedMs} ms), routed={metrics.Routed} searched={metrics.Searched} occluded={metrics.Occluded} crossings={metrics.Crossings} bends={metrics.Bends}");
        Assert.Equal(EdgeCount, metrics.Routed);
        Assert.Equal(0, metrics.Occluded);
        return best;
    }

    [Fact]
    public void LargeGraphRoutesWithinBudget()
    {
        var grid = Build(0f);
        grid.EnsureEdgesRouted();   // warm-up: JIT
        long onGrid = BestOfThree(grid, "1,250 cards / 1,200 edges, aligned");
        var jittered = Build(3f);
        long onJitter = BestOfThree(jittered, "1,250 cards / 1,200 edges, jittered ±3");

        // Spec §4.4 budgets 100 ms in Debug including geometry; the gate trips at three times that.
        Assert.True(onGrid < 300, $"aligned took {onGrid} ms");
        Assert.True(onJitter < 300, $"jittered took {onJitter} ms");
    }
}
