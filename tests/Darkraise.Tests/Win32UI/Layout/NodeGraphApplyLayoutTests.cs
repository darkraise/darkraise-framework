namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class NodeGraphApplyLayoutTests
{
    public NodeGraphApplyLayoutTests() => ThemeManager.Initialize();

    private sealed class Refusing : IGraphLayout
    {
        public LayoutResult Compute(LayoutGraph graph) => LayoutResult.Refused("nope");
    }

    private sealed class Capturing : IGraphLayout
    {
        public LayoutGraph? Seen { get; private set; }

        public LayoutResult Compute(LayoutGraph graph)
        {
            Seen = graph;
            return new LayoutResult(new Dictionary<string, GraphPoint>(), LayoutMetrics.Empty);
        }
    }

    private sealed class RoutingThenEmpty : IGraphLayout
    {
        private int _calls;

        public LayoutResult Compute(LayoutGraph graph)
        {
            _calls++;
            return new LayoutResult(new Dictionary<string, GraphPoint>(), LayoutMetrics.Empty)
            {
                EdgeRouting =
                    _calls == 1
                        ? new Dictionary<string, LayoutEdgeRoutingMetadata>(StringComparer.Ordinal)
                        {
                            ["e"] = new("e", true, true, ["e", "peer"], true, 17)
                            {
                                SourceRotationIndex = 2,
                                SourceRotationCount = 5,
                                TargetRotationIndex = 3,
                                TargetRotationCount = 5,
                            },
                        }
                        : new Dictionary<string, LayoutEdgeRoutingMetadata>(StringComparer.Ordinal),
            };
        }
    }

    private static NodeGraph Graph()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                X = 300f,
                Y = 300f,
                Width = 40f,
                Height = 20f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "b",
                X = 10f,
                Y = 10f,
                Width = 40f,
                Height = 20f,
            }
        );
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "x",
                X = 348f,
                Y = 300f,
                Width = 40f,
                Height = 20f,
                ParentId = "a",
            }
        );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "e",
                SourceId = "a",
                TargetId = "b",
            }
        );
        return graph;
    }

    [Fact]
    public void MovesAnchorsAndChildrenRideAlong()
    {
        var graph = Graph();
        var result = graph.ApplyLayout(new HierarchicalLayout());
        Assert.True(result.Applied);
        var a = graph.Nodes["a"]!;
        var b = graph.Nodes["b"]!;
        var x = graph.Nodes["x"]!;
        Assert.Equal(new GraphPoint(0f, 0f), new GraphPoint(a.X, a.Y));
        Assert.Equal(new GraphPoint(128f, 0f), new GraphPoint(b.X, b.Y));
        Assert.Equal(48f, x.LocalX);
        Assert.Equal(0f, x.LocalY);
        Assert.Equal(48f, x.X);
    }

    [Fact]
    public void BuildsTheModelFromSizesHandlesAndAttachment()
    {
        var graph = Graph();
        var capturing = new Capturing();
        graph.ApplyLayout(capturing);
        var model = capturing.Seen!;
        Assert.Equal(["a", "b", "x"], model.Nodes.Select(n => n.Id));
        Assert.Equal(new GraphSize(40f, 20f), model["a"].Size);
        Assert.Equal("a", model["x"].ParentId);
        Assert.Equal(new GraphPoint(48f, 0f), model["x"].Offset);
        var edge = Assert.Single(model.Edges);
        Assert.Equal("e", edge.Id);
        Assert.Equal(HandleSide.Right, edge.SourceSide);
        Assert.Equal(HandleSide.Left, edge.TargetSide);
    }

    [Fact]
    public void DanglingParentIdIsAnAnchor()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(
            new GraphNode
            {
                Id = "a",
                Width = 40f,
                Height = 20f,
                ParentId = "gone",
            }
        );
        var capturing = new Capturing();
        graph.ApplyLayout(capturing);
        Assert.Null(capturing.Seen!["a"].ParentId);
    }

    [Fact]
    public void RefusalLeavesPositionsUntouched()
    {
        var graph = Graph();
        var result = graph.ApplyLayout(new Refusing());
        Assert.False(result.Applied);
        Assert.Equal(300f, graph.Nodes["a"]!.X);
        Assert.Equal(10f, graph.Nodes["b"]!.X);
    }

    [Fact]
    public void MeasuredSizeIsUsedWhenNoExplicitSizeIsSet()
    {
        var graph = new NodeGraph();
        graph.Nodes.Add(new GraphNode { Id = "a", Label = "Measured" });
        var capturing = new Capturing();
        graph.ApplyLayout(capturing);
        Assert.True(capturing.Seen!["a"].Size.Width > 0f);
    }

    // Production mutation caught: dropping stable layout-edge ids or the OrganicLayout-to-GraphEdge
    // metadata projection leaves accepted/residual/parallel/self-loop routing branches unreachable.
    [Fact]
    public void OrganicApplyPublishesAndActivatesPlanarRoutingMetadataByStableEdgeId()
    {
        var graph = new NodeGraph { Options = { Edges = { RouteAroundObstacles = true } } };
        for (int node = 0; node < 5; node++)
        {
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"h{node}",
                    Width = 40f,
                    Height = 24f,
                    EdgeAttachment = EdgeAttachment.Perimeter,
                }
            );
            graph.Nodes.Add(
                new GraphNode
                {
                    Id = $"l{node}",
                    Width = 24f,
                    Height = 16f,
                    EdgeAttachment = EdgeAttachment.Perimeter,
                }
            );
            graph.Edges.Add(
                new GraphEdge
                {
                    Id = $"s{node}",
                    SourceId = $"h{node}",
                    TargetId = $"l{node}",
                    Routing = GraphEdgeRouting.Step,
                }
            );
        }
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "p01",
                SourceId = "h0",
                TargetId = "h1",
                Routing = GraphEdgeRouting.Step,
            }
        );
        for (int source = 0; source < 5; source++)
        for (int target = source + 1; target < 5; target++)
            graph.Edges.Add(
                new GraphEdge
                {
                    Id = $"e{source}{target}",
                    SourceId = $"h{source}",
                    TargetId = $"h{target}",
                    Routing = GraphEdgeRouting.Step,
                }
            );
        graph.Edges.Add(
            new GraphEdge
            {
                Id = "loop0",
                SourceId = "h0",
                TargetId = "h0",
                Routing = GraphEdgeRouting.Step,
            }
        );

        var result = graph.ApplyLayout(
            new OrganicLayout
            {
                Options = new OrganicLayoutOptions
                {
                    LayerSpacing = 160f,
                    NodeSpacing = 80f,
                    MinimumGap = 96f,
                    HintOf = id =>
                        id.StartsWith("h", StringComparison.Ordinal) ? OrganicLayoutHint.FanFull : OrganicLayoutHint.Residual,
                },
            }
        );

        Assert.True(result.Applied, result.Refusal);
        Assert.Equal(5, result.RigidGroups.Count);
        Assert.Equal(17, result.EdgeRouting.Count);
        Assert.Equal(
            ["e34"],
            result.EdgeRouting.Values.Where(metadata => metadata.IsResidual).Select(metadata => metadata.EdgeId)
        );
        Assert.Equal(15, result.EdgeRouting.Values.Count(metadata => metadata.IsPlanarAccepted));
        Assert.Equal(["e01", "p01"], result.EdgeRouting["e01"].ParallelEdgeIds);
        Assert.Equal(["e01", "p01"], result.EdgeRouting["p01"].ParallelEdgeIds);
        Assert.True(result.EdgeRouting["loop0"].IsSelfLoop);
        Assert.True(graph.Edges["e01"]!.IsPlanarAcceptedRoute);
        Assert.True(graph.Edges["e34"]!.IsResidualRoute);
        Assert.Equal(["e01", "p01"], graph.Edges["p01"]!.ParallelRouteIds);
        Assert.True(graph.Edges["loop0"]!.IsSelfLoopRoute);
        Assert.True(graph.Edges["e01"]!.SourceRotationCount > 0);
        Assert.Equal(graph.Edges["e01"]!.SourceRotationIndex + 1, graph.Edges["p01"]!.SourceRotationIndex);
        Assert.Equal(graph.Edges["e01"]!.SourceRotationCount, graph.Edges["p01"]!.SourceRotationCount);
        Assert.Equal(graph.Edges["e01"]!.TargetRotationIndex, graph.Edges["p01"]!.TargetRotationIndex + 1);
        Assert.Equal(graph.Edges["e01"]!.TargetRotationCount, graph.Edges["p01"]!.TargetRotationCount);
        Assert.Equal(-1, graph.Edges["e34"]!.SourceRotationIndex);
        Assert.Equal(0, graph.Edges["e34"]!.SourceRotationCount);
        Assert.Equal(-1, graph.Edges["loop0"]!.SourceRotationIndex);
        Assert.Equal(0, graph.Edges["loop0"]!.SourceRotationCount);

        graph.EnsureEdgesRouted();
        Assert.NotNull(graph.LastRoutingMetrics);
        Assert.True(
            !graph.LastRoutingMetrics.OccludedEdges.Contains("e01", StringComparer.Ordinal),
            $"occluded={string.Join(',', graph.LastRoutingMetrics.OccludedEdges)}; walled={string.Join(',', graph.LastRoutingMetrics.WalledIn)}"
        );
        Assert.DoesNotContain("p01", graph.LastRoutingMetrics.OccludedEdges);
        Assert.DoesNotContain("loop0", graph.LastRoutingMetrics.OccludedEdges);
        Assert.DoesNotContain(
            GraphGeometry.PolylineIntersections(graph.PolylineFor(graph.Edges["e01"]!), graph.PolylineFor(graph.Edges["p01"]!)),
            intersection => intersection.Kind == SegmentIntersectionKind.CollinearOverlap
        );
        Assert.True(
            graph.PolylineFor(graph.Edges["loop0"]!).Count >= 5,
            $"loop points: {string.Join(", ", graph.PolylineFor(graph.Edges["loop0"]!))}"
        );
    }

    [Fact]
    public void RepeatedApplyClearsRoutingMetadataMissingFromLatestResult()
    {
        // Production mutation caught: overlaying the latest metadata without clearing first leaves
        // stale accepted/residual/parallel/self-loop state active after a later layout omits it.
        var graph = Graph();
        var layout = new RoutingThenEmpty();

        graph.ApplyLayout(layout);
        Assert.True(graph.Edges["e"]!.IsPlanarAcceptedRoute);
        Assert.True(graph.Edges["e"]!.IsResidualRoute);
        Assert.True(graph.Edges["e"]!.IsSelfLoopRoute);
        Assert.Equal(["e", "peer"], graph.Edges["e"]!.ParallelRouteIds);
        Assert.Equal(2, graph.Edges["e"]!.SourceRotationIndex);
        Assert.Equal(5, graph.Edges["e"]!.SourceRotationCount);
        Assert.Equal(3, graph.Edges["e"]!.TargetRotationIndex);
        Assert.Equal(5, graph.Edges["e"]!.TargetRotationCount);

        graph.ApplyLayout(layout);

        Assert.False(graph.Edges["e"]!.IsPlanarAcceptedRoute);
        Assert.False(graph.Edges["e"]!.IsResidualRoute);
        Assert.False(graph.Edges["e"]!.IsSelfLoopRoute);
        Assert.Empty(graph.Edges["e"]!.ParallelRouteIds);
        Assert.Equal(-1, graph.Edges["e"]!.SourceRotationIndex);
        Assert.Equal(0, graph.Edges["e"]!.SourceRotationCount);
        Assert.Equal(-1, graph.Edges["e"]!.TargetRotationIndex);
        Assert.Equal(0, graph.Edges["e"]!.TargetRotationCount);
    }
}
