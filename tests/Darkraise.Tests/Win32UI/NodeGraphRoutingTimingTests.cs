namespace Darkraise.Tests.Win32UI;

using System.Diagnostics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Layout.Graph;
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
            Options = { Edges = { RouteAroundObstacles = true } },
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        int n = Columns * Rows;
        for (int i = 0; i < n; i++)
        {
            float dx = jitter == 0f ? 0f : (((i * 7) % 7) - 3f) * (jitter / 3f);
            float dy = jitter == 0f ? 0f : (((i * 11) % 7) - 3f) * (jitter / 3f);
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"n{i}",
                    X = ((i % Columns) * 150f) + dx,
                    Y = ((i / Columns) * 80f) + dy,
                    Width = 100f,
                    Height = 40f,
                }
            );
        }

        for (int i = 0; i < EdgeCount; i++)
        {
            int source = (i * 7919) % n;
            int target = Math.Min(n - 1, source + 1 + ((i * 31) % 12));
            if (target == source)
                target = (source + 1) % n;
            graph.Edges.Add(
                new GraphEdge
                {
                    Id = $"e{i}",
                    SourceId = $"n{source}",
                    TargetId = $"n{target}",
                    Routing = GraphEdgeRouting.SmoothStep,
                }
            );
        }

        return graph;
    }

    private static NodeGraph BuildMetadataGrid()
    {
        ThemeManager.Initialize();
        var graph = new NodeGraph
        {
            Width = 800,
            Height = 600,
            IsVisualNode = true,
            Options = { Edges = { RouteAroundObstacles = true } },
        };
        graph.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        for (int edge = 0; edge < EdgeCount; edge++)
        {
            int column = edge % Columns;
            int row = edge / Columns;
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"m{edge}a",
                    X = column * 300f,
                    Y = row * 80f,
                    Width = 100f,
                    Height = 40f,
                }
            );
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"m{edge}b",
                    X = (column * 300f) + 150f,
                    Y = row * 80f,
                    Width = 100f,
                    Height = 40f,
                }
            );
            graph.Edges.Add(
                new GraphEdge
                {
                    Id = $"e{edge}",
                    SourceId = $"m{edge}a",
                    TargetId = $"m{edge}b",
                    Routing = GraphEdgeRouting.SmoothStep,
                }
            );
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

        output.WriteLine(
            $"{label}: best of 3 = {best} ms (routing {metrics.ElapsedMs} ms), routed={metrics.Routed} searched={metrics.Searched} occluded={metrics.Occluded} crossings={metrics.Crossings} bends={metrics.Bends}"
        );
        Assert.Equal(EdgeCount, metrics.Routed);
        Assert.Equal(0, metrics.Occluded);
        return best;
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void LargeGraphRoutesWithinBudget()
    {
        var grid = Build(0f);
        grid.EnsureEdgesRouted(); // warm-up: JIT
        long onGrid = BestOfThree(grid, "1,250 cards / 1,200 edges, aligned");
        var jittered = Build(3f);
        long onJitter = BestOfThree(jittered, "1,250 cards / 1,200 edges, jittered ±3");

        Assert.True(onGrid < RoutingGateMs, $"aligned took {onGrid} ms");
        Assert.True(onJitter < RoutingGateMs, $"jittered took {onJitter} ms");
    }

    /// <summary>
    /// The ceiling every routing gate in this file trips at, in milliseconds.
    /// <para>
    /// Spec §4.4 budgets 100 ms in Debug including geometry. The gate stood at three times that and
    /// was reliably red on a loaded machine: measured 222-238 ms aligned and 248-320 ms jittered,
    /// best-of-three over five runs, so it passed alone and failed inside a full sweep. Raised to
    /// 450 ms on the owner's decision (2026-09-09) rather than left flaky — a gate that fails for
    /// reasons the code did not cause teaches everyone to ignore it. This is a REGRESSION guard, not
    /// the performance target; §4.4's 100 ms is still the aim.
    /// </para>
    /// <para>
    /// One constant, because these gates time the same routing pass over fixtures of the same size
    /// on the same machine. Raising one and leaving its sibling behind only moves which of them goes
    /// red first under load.
    /// </para>
    /// </summary>
    private const int RoutingGateMs = 450;

    // Production mutation caught: replacing the segment spatial indexes with route-pair all-pairs
    // scans makes metadata-enabled accepted-conflict and residual-bridge work quadratic.
    [Fact]
    public void LargeGraphWithAppliedRoutingMetadataUsesOutputSensitiveIntersectionCandidates()
    {
        var graph = BuildMetadataGrid();
        LayoutResult applied = graph.ApplyLayout(new MetadataLayout());
        Assert.True(applied.Applied);
        graph.EnsureEdgesRouted();
        EdgeRoutingMetrics metrics = graph.LastRoutingMetrics!;

        output.WriteLine($"conflict candidates={metrics.ConflictCandidates}, bridge candidates={metrics.BridgeCandidates}");
        Assert.Equal(EdgeCount, metrics.Routed);
        Assert.Equal(0, metrics.ConflictCandidates);
        Assert.Equal(0, metrics.BridgeCandidates);
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void LargeGraphWithAppliedRoutingMetadataRoutesWithinBudget()
    {
        var graph = BuildMetadataGrid();
        Assert.True(graph.ApplyLayout(new MetadataLayout()).Applied);
        graph.EnsureEdgesRouted(); // warm-up: JIT

        long elapsed = BestOfThree(graph, "1,200 metadata-classified edges");
        Assert.True(elapsed < RoutingGateMs, $"metadata-enabled routing took {elapsed} ms");
    }

    private sealed class MetadataLayout : IGraphLayout
    {
        public LayoutResult Compute(LayoutGraph graph)
        {
            var positions = graph.Nodes.ToDictionary(
                node => node.Id,
                node =>
                {
                    int index = int.Parse(
                        node.Id.AsSpan(1, node.Id.Length - 2),
                        System.Globalization.CultureInfo.InvariantCulture
                    );
                    float x = ((index % Columns) * 300f) + (node.Id[^1] == 'b' ? 150f : 0f);
                    return new GraphPoint(x, (index / Columns) * 80f);
                },
                StringComparer.Ordinal
            );
            var metadata = graph
                .Edges.Select(
                    (edge, index) =>
                        new LayoutEdgeRoutingMetadata(
                            edge.Id!,
                            IsPlanarAccepted: index % 10 != 0,
                            IsResidual: index % 10 == 0,
                            ParallelEdgeIds: [],
                            IsSelfLoop: false,
                            SemanticPriority: EdgeCount - index
                        )
                )
                .ToDictionary(item => item.EdgeId, StringComparer.Ordinal);
            return new LayoutResult(positions, LayoutMetrics.Empty) { EdgeRouting = metadata };
        }
    }
}
