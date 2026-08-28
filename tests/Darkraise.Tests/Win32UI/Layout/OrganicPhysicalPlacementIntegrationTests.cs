namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicPhysicalPlacementIntegrationTests
{
    [Fact]
    public void PhysicalFirstPlanarFixturePublishesAnExactImmutableBackbone()
    {
        LayoutGraph graph = PlanarFixture();

        LayoutResult result = new OrganicLayout().Compute(graph);

        Assert.True(result.Applied, result.Refusal);
        Assert.Equal(4, result.EdgeRouting.Values.Count(metadata => metadata.IsPlanarAccepted));
        Assert.Empty(result.EdgeRouting.Where(pair => pair.Value.IsResidual));
        OrganicPlacementDiagnostics diagnostics = Assert.IsType<OrganicPlacementDiagnostics>(
            result.PhysicalPlacementDiagnostics);
        Assert.True(diagnostics.Validation.IsValid, diagnostics.Validation.Failure);
        Assert.Empty(diagnostics.Validation.ContentNodePairs);
        Assert.Empty(diagnostics.Validation.FootprintPairs);
        Assert.Empty(diagnostics.Validation.EdgeNodePairs);
        Assert.Empty(diagnostics.Validation.EdgePairs);
        Assert.True(diagnostics.Embedding.PlanarityCalls > 0);
        Assert.True(diagnostics.Seed.ExactProbes > 0);
    }

    [Fact]
    public void PhysicalFirstDirectSegmentsClearForeignFootprintsAndIgnoreEnumerationHistory()
    {
        LayoutGraph forwardGraph = PlanarFixture();
        LayoutGraph reversedGraph = PlanarFixture(reverse: true);

        LayoutResult forward = new OrganicLayout().Compute(forwardGraph);
        LayoutResult reversed = new OrganicLayout().Compute(reversedGraph);

        Assert.True(forward.Applied, forward.Refusal);
        Assert.True(reversed.Applied, reversed.Refusal);
        Assert.Equal(forward.Positions.OrderBy(pair => pair.Key), reversed.Positions.OrderBy(pair => pair.Key));
        Assert.Equal(forward.EdgeRouting, reversed.EdgeRouting);
        AssertDirectClearance(forwardGraph, forward);
        AssertDirectClearance(reversedGraph, reversed);
    }

    private static LayoutGraph PlanarFixture(bool reverse = false)
    {
        LayoutNode[] nodes = [Node("p"), Node("q"), Node("a"), Node("b")];
        LayoutEdge[] edges =
        [
            new LayoutEdge("p", "a") { Id = "p-a" },
            new LayoutEdge("p", "b") { Id = "p-b" },
            new LayoutEdge("q", "a") { Id = "q-a" },
            new LayoutEdge("q", "b") { Id = "q-b" },
        ];
        return new LayoutGraph(
            reverse ? nodes.Reverse().ToArray() : nodes,
            reverse ? edges.Reverse().ToArray() : edges);
    }

    /// <summary>A renderer spaces a fan as index/count, so an index may never reach its own count.
    /// The physical rotation walk numbers every parallel copy but counted only representatives.</summary>
    [Fact]
    public void PhysicalRotationIndicesStayInsideTheirOwnCount()
    {
        LayoutNode[] nodes = [Node("p"), Node("q"), Node("a"), Node("b")];
        LayoutEdge[] edges =
        [
            new LayoutEdge("p", "a") { Id = "p-a" },
            new LayoutEdge("p", "a") { Id = "p-a-parallel" },
            new LayoutEdge("p", "b") { Id = "p-b" },
            new LayoutEdge("q", "a") { Id = "q-a" },
            new LayoutEdge("q", "b") { Id = "q-b" },
        ];

        LayoutResult result = new OrganicLayout().Compute(new LayoutGraph(nodes, edges));

        Assert.True(result.Applied, result.Refusal);
        Assert.Contains(result.EdgeRouting.Values, metadata => metadata.ParallelEdgeIds.Count > 1);
        foreach ((string id, LayoutEdgeRoutingMetadata metadata) in result.EdgeRouting)
        {
            if (metadata.SourceRotationCount > 0)
                Assert.InRange(metadata.SourceRotationIndex, 0, metadata.SourceRotationCount - 1);
            if (metadata.TargetRotationCount > 0)
                Assert.InRange(metadata.TargetRotationIndex, 0, metadata.TargetRotationCount - 1);
            Assert.True(
                metadata.SourceRotationCount >= 0 && metadata.TargetRotationCount >= 0,
                $"{id} reported a negative rotation count");
        }
    }

    private static LayoutNode Node(string id) => new(id, new GraphSize(40f, 20f));

    private static void AssertDirectClearance(LayoutGraph graph, LayoutResult result)
    {
        foreach (LayoutEdge edge in graph.Edges)
        {
            LayoutEdgeRoutingMetadata routing = result.EdgeRouting[edge.Id!];
            if (!routing.IsPlanarAccepted && !routing.IsResidual)
                continue;
            GraphPoint a = Centre(result, edge.SourceId);
            GraphPoint b = Centre(result, edge.TargetId);
            foreach (LayoutNode node in graph.Anchors)
            {
                if (node.Id == edge.SourceId || node.Id == edge.TargetId)
                    continue;
                GraphPoint at = result.Positions[node.Id];
                GraphRect footprint = graph.Footprint(node.Id);
                Assert.False(GraphGeometry.SegmentIntersectsRect(a, b, new GraphRect(
                    at.X + footprint.X, at.Y + footprint.Y, footprint.Width, footprint.Height)),
                    $"{edge.Id} intersects foreign footprint {node.Id}");
            }
        }
    }

    private static GraphPoint Centre(LayoutResult result, string id) => new(
        result.Positions[id].X + 20f, result.Positions[id].Y + 10f);
}
