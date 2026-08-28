namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicPhysicalEmbeddingTests
{
    [Fact]
    public void K36SubdivisionPublishesImmutableDeterministicPhysicalIdentities()
    {
        var edges = SubdividedK36();
        int[] rank = [7, 1, 9, 3, 5, 0, 8, 2, 6, 4];
        var bodyOfNode = Enumerable.Range(0, 10).ToDictionary(node => node, node => node);

        var result = OrganicPhysicalEmbedding.Build(10, edges, rank, bodyOfNode);
        var reversed = OrganicPhysicalEmbedding.Build(
            10,
            edges.Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray(),
            rank,
            bodyOfNode.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value)
        );

        Assert.Equal(15, result.AcceptedEdges.Count);
        Assert.Equal(4, result.ResidualEdges.Count);
        Assert.Equal(
            edges.Select(edge => edge.Id).Order(),
            result.AcceptedEdges.Concat(result.ResidualEdges).Select(edge => edge.Id).Order()
        );
        Assert.Empty(result.AcceptedEdges.Select(edge => edge.Id).Intersect(result.ResidualEdges.Select(edge => edge.Id)));
        Assert.Equal(result.AcceptedEdges.Select(edge => edge.Id).Order(), result.AcceptedEdges.Select(edge => edge.Id));
        Assert.All(
            result.AcceptedEdges,
            edge => Assert.Contains(edge.Id, result.Rotation[edge.A].Concat(result.Rotation[edge.B]))
        );
        Assert.NotEmpty(result.ProtectedFaces);
        AssertCanonicalCompleteRotation(10, result.AcceptedEdges, result.Rotation);

        Assert.Equal(result.AcceptedEdges.Select(edge => edge.Id), reversed.AcceptedEdges.Select(edge => edge.Id));
        Assert.Equal(result.ResidualEdges.Select(edge => edge.Id), reversed.ResidualEdges.Select(edge => edge.Id));
        Assert.Equal(result.Rotation, reversed.Rotation);
        Assert.Equal(result.ProtectedFaces, reversed.ProtectedFaces);
        Assert.Equal(result.SeedPositions, reversed.SeedPositions);
        Assert.Equal(result.BodyOfNode, reversed.BodyOfNode);
        Assert.Equal(result.Counters, reversed.Counters);
        Assert.Equal(result.RejectionCertificates, reversed.RejectionCertificates);

        edges[0] = new PlanarEdge(999, 0, 1);
        bodyOfNode[0] = 999;
        Assert.DoesNotContain(result.AcceptedEdges, edge => edge.Id == 999);
        Assert.Equal(0, result.BodyOfNode[0]);
    }

    [Fact]
    public void ParallelSelfLoopAndInternalMetadataSurviveSimpleClassification()
    {
        PlanarEdge[] edges = [new(8, 0, 0), new(3, 0, 1), new(4, 1, 0), new(5, 1, 2), new(6, 2, 3)];
        var bodies = new Dictionary<int, int>
        {
            [0] = 10,
            [1] = 10,
            [2] = 20,
            [3] = 30,
        };

        var result = OrganicPhysicalEmbedding.Build(4, edges, [3, 2, 1, 0], bodies);

        Assert.Equal([3, 5, 6], result.AcceptedEdges.Select(edge => edge.Id));
        Assert.Empty(result.ResidualEdges);
        Assert.Equal([3, 4], result.ParallelEdgeIds[3]);
        Assert.Equal([8], result.SelfLoopEdgeIds);
        Assert.Equal([3], result.InternalAcceptedEdgeIds);
        Assert.Empty(result.InternalResidualEdgeIds);
        Assert.DoesNotContain(result.Rotation.SelectMany(pair => pair.Value), id => id is 4 or 8);
        Assert.Equal(new OrganicPhysicalEmbeddingCounters(1, 4, 3, 4, 3), result.Counters);
        Assert.Empty(result.RejectionCertificates);
    }

    [Theory]
    [InlineData(18)]
    [InlineData(32)]
    public void GeneratedTriangulatedAndSeriesParallelGraphsHaveCrossingFreeSeeds(int nodeCount)
    {
        foreach (var edges in new[] { NestedTriangulation(nodeCount), SeriesParallel(nodeCount) })
        {
            var result = OrganicPhysicalEmbedding.Build(
                nodeCount,
                edges.Reverse().ToArray(),
                Enumerable.Range(0, nodeCount).Select(node => (node * 17) % nodeCount).ToArray(),
                Enumerable.Range(0, nodeCount).ToDictionary(node => node, node => node / 3)
            );

            Assert.Equal(edges.Select(edge => edge.Id).Order(), result.AcceptedEdges.Select(edge => edge.Id).Order());
            Assert.Empty(result.ResidualEdges);
            Assert.Empty(InvalidIntersections(result.SeedPositions, result.AcceptedEdges));
            AssertCanonicalCompleteRotation(nodeCount, result.AcceptedEdges, result.Rotation);
            Assert.Equal(
                new OrganicPhysicalEmbeddingCounters(1, nodeCount, edges.Length, nodeCount, edges.Length),
                result.Counters
            );
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(9)]
    public void NonPlanarFamiliesPublishExactPrefixReplayCertificatesAndHonestCounters(int rightCount)
    {
        int nodeCount = rightCount + 3;
        var edges = CompleteBipartite(3, rightCount)
            .Select(edge => edge with { ReferencePriority = edge.Id % 3, FlowRank = (edge.Id * 7) % 5 })
            .ToArray();
        var rank = Enumerable.Range(0, nodeCount).Reverse().ToArray();
        var bodies = Enumerable.Range(0, nodeCount).ToDictionary(node => node, _ => 42);

        var result = OrganicPhysicalEmbedding.Build(nodeCount, edges, rank, bodies);
        var reversed = OrganicPhysicalEmbedding.Build(
            nodeCount,
            edges.Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray(),
            rank,
            bodies.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value)
        );

        Assert.NotEmpty(result.ResidualEdges);
        Assert.Equal(result.Counters, reversed.Counters);
        Assert.Equal(result.RejectionCertificates, reversed.RejectionCertificates);
        Assert.Equal(result.AcceptedEdges.Select(edge => edge.Id), reversed.AcceptedEdges.Select(edge => edge.Id));
        Assert.Equal(result.ResidualEdges.Select(edge => edge.Id), reversed.ResidualEdges.Select(edge => edge.Id));
        Assert.Equal(ExpectedCounters(nodeCount, edges, result.AcceptedEdges), result.Counters);
        Assert.Equal(
            result.ResidualEdges.Select(edge => edge.Id),
            result.RejectionCertificates.Select(certificate => certificate.EdgeId)
        );
        Assert.Equal(result.AcceptedEdges.Select(edge => edge.Id), result.InternalAcceptedEdgeIds);
        Assert.Equal(result.ResidualEdges.Select(edge => edge.Id), result.InternalResidualEdgeIds);

        var rejectedById = result.ResidualEdges.ToDictionary(edge => edge.Id);
        foreach (var certificate in result.RejectionCertificates)
        {
            var rejected = rejectedById[certificate.EdgeId];
            var exactPrefix = result.AcceptedEdges.Take(certificate.AcceptedPrefixCount).Append(rejected).ToArray();
            Assert.False(PlanarEmbedding.Compute(nodeCount, exactPrefix).InputIsPlanar);
            Assert.False(PlanarEmbedding.Compute(nodeCount, result.AcceptedEdges.Append(rejected).ToArray()).InputIsPlanar);
        }
    }

    [Fact]
    public void PlacementExceptionPublishesSortedDistinctStructuredOffenders()
    {
        var exception = new OrganicPlacementException(
            OrganicPlacementStage.PhysicalBackbone,
            ["body-z", "body-a", "body-z"],
            ["10", "2", "10"],
            ["8", "1", "8"],
            "invalid physical backbone"
        );

        Assert.Equal(OrganicPlacementStage.PhysicalBackbone, exception.Stage);
        Assert.Equal(["body-a", "body-z"], exception.BodyIds);
        Assert.Equal(["10", "2"], exception.NodeIds);
        Assert.Equal(["1", "8"], exception.EdgeIds);
        Assert.Equal("invalid physical backbone", exception.Message);
    }

    private static OrganicPhysicalEmbeddingCounters ExpectedCounters(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyList<PlanarEdge> accepted
    )
    {
        var ordered = edges
            .OrderBy(edge => edge.ReferencePriority)
            .ThenBy(edge => edge.FlowRank)
            .ThenBy(edge => edge.Id)
            .ThenBy(edge => Math.Min(edge.A, edge.B))
            .ThenBy(edge => Math.Max(edge.A, edge.B))
            .ToArray();
        var acceptedIds = accepted.Select(edge => edge.Id).ToHashSet();
        int prefixCount = 0;
        long trialEdgeInputs = 0;
        foreach (var edge in ordered)
        {
            trialEdgeInputs += prefixCount + 1;
            if (acceptedIds.Contains(edge.Id))
                prefixCount++;
        }

        int calls = ordered.Length + 2;
        long edgeInputs = ordered.Length + trialEdgeInputs + accepted.Count;
        return new(calls, (long)calls * nodeCount, edgeInputs, nodeCount, accepted.Count);
    }

    private static void AssertCanonicalCompleteRotation(
        int nodeCount,
        IReadOnlyList<PlanarEdge> accepted,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation
    )
    {
        Assert.Equal(Enumerable.Range(0, nodeCount), rotation.Keys);
        for (int node = 0; node < nodeCount; node++)
        {
            var expected = accepted.Where(edge => edge.A == node || edge.B == node).Select(edge => edge.Id).Order();
            Assert.Equal(expected, rotation[node].Order());
            Assert.Equal(rotation[node].Count, rotation[node].Distinct().Count());
            if (rotation[node].Count > 0)
                Assert.Equal(rotation[node].Min(), rotation[node][0]);
        }

        Assert.All(
            accepted,
            edge =>
            {
                Assert.Equal(1, rotation[edge.A].Count(id => id == edge.Id));
                Assert.Equal(1, rotation[edge.B].Count(id => id == edge.Id));
            }
        );
    }

    private static IReadOnlyList<(int First, int Second, SegmentIntersectionKind Kind)> InvalidIntersections(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges
    )
    {
        var invalid = new List<(int First, int Second, SegmentIntersectionKind Kind)>();
        for (int first = 0; first < edges.Count; first++)
        {
            for (int second = first + 1; second < edges.Count; second++)
            {
                var a = edges[first];
                var b = edges[second];
                bool sharesEndpoint = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
                var kind = GraphGeometry.IntersectSegments(positions[a.A], positions[a.B], positions[b.A], positions[b.B]);
                if (
                    (!sharesEndpoint && kind != SegmentIntersectionKind.None)
                    || (sharesEndpoint && kind != SegmentIntersectionKind.SharedEndpoint)
                )
                    invalid.Add((a.Id, b.Id, kind));
            }
        }
        return invalid;
    }

    private static PlanarEdge[] SubdividedK36()
    {
        var pairs = new List<(int A, int B)>();
        for (int left = 0; left < 3; left++)
        {
            for (int right = 3; right < 9; right++)
            {
                if (left == 0 && right == 3)
                {
                    pairs.Add((0, 9));
                    pairs.Add((9, 3));
                }
                else
                {
                    pairs.Add((left, right));
                }
            }
        }
        return Edges(pairs);
    }

    private static PlanarEdge[] CompleteBipartite(int leftCount, int rightCount)
    {
        var pairs = new List<(int A, int B)>();
        for (int left = 0; left < leftCount; left++)
        for (int right = 0; right < rightCount; right++)
            pairs.Add((left, leftCount + right));
        return Edges(pairs);
    }

    private static PlanarEdge[] NestedTriangulation(int nodeCount)
    {
        var pairs = new List<(int A, int B)> { (0, 1), (1, 2), (2, 0) };
        int tip = 2;
        for (int node = 3; node < nodeCount; node++)
        {
            pairs.Add((0, node));
            pairs.Add((1, node));
            pairs.Add((tip, node));
            tip = node;
        }
        return Edges(pairs);
    }

    private static PlanarEdge[] SeriesParallel(int nodeCount)
    {
        var pairs = new List<(int A, int B)>();
        for (int node = 2; node < nodeCount; node++)
        {
            pairs.Add((0, node));
            pairs.Add((node, 1));
        }
        return Edges(pairs);
    }

    private static PlanarEdge[] Edges(IEnumerable<(int A, int B)> pairs) =>
        pairs.Select((pair, id) => new PlanarEdge(id, pair.A, pair.B)).ToArray();
}
