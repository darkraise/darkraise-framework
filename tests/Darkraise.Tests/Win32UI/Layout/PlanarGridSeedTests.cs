namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class PlanarGridSeedTests
{
    public static IEnumerable<object[]> PlanarExamples =>
        [
            [4, Edges((0, 1), (1, 2), (2, 3))],
            [6, Edges((0, 1), (1, 2), (2, 3), (3, 4), (4, 5), (5, 0))],
            [4, CompleteGraph(4)],
            [5, Edges((0, 1), (1, 2), (2, 0), (0, 3), (3, 4), (4, 0))],
            [16, FourByFourGrid()],
        ];

    [Theory]
    [MemberData(nameof(PlanarExamples))]
    public void PathCycleK4ArticulationAndFourByFourGridHaveUniqueCrossingFreePoints(int nodeCount, object edgeData)
    {
        var edges = (PlanarEdge[])edgeData;
        var embedding = PlanarEmbedding.Compute(nodeCount, edges);

        var seed = PlanarGridSeed.Place(
            nodeCount,
            embedding.AcceptedEdges,
            embedding.Rotation,
            Enumerable.Range(0, nodeCount).ToArray()
        );

        Assert.Equal(nodeCount, seed.Positions.Count);
        Assert.Equal(nodeCount, seed.Positions.Values.Distinct().Count());
        Assert.Empty(InvalidIntersections(seed.Positions, edges));
    }

    [Fact]
    public void PlacementAndProtectedFacesDoNotDependOnInputOrderOrEndpointDirection()
    {
        var edges = Edges((0, 1), (1, 2), (2, 3), (3, 0), (0, 2), (2, 4), (4, 5), (5, 2));
        int[] rank = [3, 0, 5, 1, 4, 2];
        var embedding = PlanarEmbedding.Compute(6, edges);
        var reordered = embedding.AcceptedEdges.Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray();

        var first = PlanarGridSeed.Place(6, embedding.AcceptedEdges, embedding.Rotation, rank);
        var second = PlanarGridSeed.Place(6, reordered, embedding.Rotation, rank);

        Assert.Equal(first, second);
        Assert.NotEmpty(first.ProtectedFaces);
        Assert.All(first.ProtectedFaces, face => AssertRealPositiveCycle(face, first.Positions, edges));
    }

    [Fact]
    public void DisconnectedVerticesBridgesAndBlocksArePlacedWithoutCoincidentPoints()
    {
        var edges = Edges((0, 1), (1, 2), (3, 4), (4, 5), (5, 3), (5, 6), (6, 7), (7, 8), (8, 6));
        var embedding = PlanarEmbedding.Compute(11, edges);

        var seed = PlanarGridSeed.Place(
            11,
            embedding.AcceptedEdges,
            embedding.Rotation,
            Enumerable.Range(0, 11).Reverse().ToArray()
        );

        Assert.Equal(11, seed.Positions.Values.Distinct().Count());
        Assert.Empty(InvalidIntersections(seed.Positions, edges));
        Assert.Equal(2, seed.ProtectedFaces.Count);
        Assert.All(seed.ProtectedFaces, face => AssertRealPositiveCycle(face, seed.Positions, edges));
    }

    [Fact]
    public void MalformedRankEdgesAndRotationAreRejected()
    {
        var edges = Edges((0, 1), (1, 2), (2, 0));
        var embedding = PlanarEmbedding.Compute(3, edges);

        Assert.Throws<ArgumentException>(() => PlanarGridSeed.Place(3, edges, embedding.Rotation, [0, 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PlanarGridSeed.Place(3, [new PlanarEdge(9, 0, 3)], embedding.Rotation, [0, 1, 2])
        );

        var missingIncidentEdge = embedding.Rotation.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<int>)(pair.Key == 0 ? [pair.Value[0]] : pair.Value)
        );
        Assert.Throws<ArgumentException>(() => PlanarGridSeed.Place(3, edges, missingIncidentEdge, [0, 1, 2]));
    }

    [Theory]
    [InlineData(12)]
    [InlineData(1_242)]
    public void LongPathsAreTotalUniqueAndExactlyIntersectionFree(int nodeCount)
    {
        var edges = Edges(Enumerable.Range(0, nodeCount - 1).Select(node => (node, node + 1)).ToArray());

        AssertValidDeterministicSeed(nodeCount, edges);
    }

    [Fact]
    public void TwoMaximalOuterplanarBlocksShareAnArticulationWithoutFailure()
    {
        var edges = Edges((0, 1), (1, 2), (2, 3), (3, 0), (0, 2), (2, 4), (4, 5), (5, 6), (6, 2), (2, 5));

        AssertValidDeterministicSeed(7, edges);
    }

    [Fact]
    public void SixteenVertexOuterplanarFanHasAnExactGridSeed()
    {
        var pairs = new List<(int A, int B)>();
        for (int vertex = 1; vertex < 16; vertex++)
            pairs.Add((0, vertex));
        for (int vertex = 1; vertex + 1 < 16; vertex++)
            pairs.Add((vertex, vertex + 1));

        AssertValidDeterministicSeed(16, Edges(pairs.ToArray()));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(32)]
    public void NestedMaximalPlanarFaceInsertionsHaveAnExactGridSeed(int nodeCount) =>
        AssertValidDeterministicSeed(nodeCount, NestedFaceInsertions(nodeCount));

    [Fact]
    public void ExactIntersectionCheckRejectsTJunctionsAndCollinearOverlap()
    {
        var disjointEdges = Edges((0, 1), (2, 3));
        var tJunction = new Dictionary<int, GraphPoint>
        {
            [0] = new(0, 0),
            [1] = new(4, 0),
            [2] = new(2, 0),
            [3] = new(2, 3),
        };
        var overlap = new Dictionary<int, GraphPoint>
        {
            [0] = new(0, 0),
            [1] = new(4, 0),
            [2] = new(2, 0),
            [3] = new(6, 0),
        };

        Assert.Equal(
            SegmentIntersectionKind.EndpointOnInterior,
            Assert.Single(InvalidIntersections(tJunction, disjointEdges)).Kind
        );
        Assert.Equal(SegmentIntersectionKind.CollinearOverlap, Assert.Single(InvalidIntersections(overlap, disjointEdges)).Kind);

        var adjacentEdges = Edges((0, 1), (0, 2));
        var adjacentOverlap = new Dictionary<int, GraphPoint>
        {
            [0] = new(0, 0),
            [1] = new(4, 0),
            [2] = new(2, 0),
        };

        Assert.Equal(
            SegmentIntersectionKind.CollinearOverlap,
            Assert.Single(InvalidIntersections(adjacentOverlap, adjacentEdges)).Kind
        );
    }

    private static void AssertValidDeterministicSeed(int nodeCount, PlanarEdge[] edges)
    {
        var embedding = PlanarEmbedding.Compute(nodeCount, edges);
        Assert.True(embedding.InputIsPlanar);
        int[] rank = Enumerable.Range(0, nodeCount).Select(node => (node * 17) % nodeCount).ToArray();

        var first = PlanarGridSeed.Place(nodeCount, embedding.AcceptedEdges, embedding.Rotation, rank);
        var second = PlanarGridSeed.Place(
            nodeCount,
            embedding.AcceptedEdges.Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray(),
            embedding.Rotation,
            rank
        );

        Assert.Equal(first, second);
        Assert.Equal(nodeCount, first.Positions.Count);
        Assert.Equal(nodeCount, first.Positions.Values.Distinct().Count());
        Assert.All(
            first.Positions.Values,
            point =>
            {
                Assert.Equal(MathF.Round(point.X), point.X);
                Assert.Equal(MathF.Round(point.Y), point.Y);
            }
        );
        Assert.Empty(InvalidIntersections(first.Positions, edges));
        Assert.All(first.ProtectedFaces, face => AssertRealPositiveCycle(face, first.Positions, edges));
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
                bool sharesGraphEndpoint = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
                var kind = GraphGeometry.IntersectSegments(positions[a.A], positions[a.B], positions[b.A], positions[b.B]);
                if (
                    (!sharesGraphEndpoint && kind != SegmentIntersectionKind.None)
                    || (sharesGraphEndpoint && kind != SegmentIntersectionKind.SharedEndpoint)
                )
                    invalid.Add((a.Id, b.Id, kind));
            }
        }
        return invalid;
    }

    private static void AssertRealPositiveCycle(
        IReadOnlyList<int> face,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges
    )
    {
        Assert.True(face.Count >= 3);
        Assert.Equal(face.Count, face.Distinct().Count());
        for (int index = 0; index < face.Count; index++)
        {
            int a = face[index];
            int b = face[(index + 1) % face.Count];
            Assert.Contains(edges, edge => (edge.A == a && edge.B == b) || (edge.A == b && edge.B == a));
        }

        double twiceArea = 0;
        for (int index = 0; index < face.Count; index++)
        {
            var a = positions[face[index]];
            var b = positions[face[(index + 1) % face.Count]];
            twiceArea += ((double)a.X * b.Y) - ((double)a.Y * b.X);
        }
        Assert.True(twiceArea > 0, $"Protected face has non-positive orientation: {twiceArea}.");
    }

    private static PlanarEdge[] Edges(params (int A, int B)[] pairs) =>
        pairs.Select((pair, id) => new PlanarEdge(id, pair.A, pair.B)).ToArray();

    private static PlanarEdge[] CompleteGraph(int count)
    {
        var edges = new List<PlanarEdge>();
        for (int a = 0; a < count; a++)
        for (int b = a + 1; b < count; b++)
            edges.Add(new PlanarEdge(edges.Count, a, b));
        return edges.ToArray();
    }

    private static PlanarEdge[] FourByFourGrid()
    {
        var pairs = new List<(int A, int B)>();
        for (int row = 0; row < 4; row++)
        {
            for (int column = 0; column < 4; column++)
            {
                int node = (row * 4) + column;
                if (column + 1 < 4)
                    pairs.Add((node, node + 1));
                if (row + 1 < 4)
                    pairs.Add((node, node + 4));
            }
        }
        return Edges(pairs.ToArray());
    }

    private static PlanarEdge[] NestedFaceInsertions(int nodeCount)
    {
        var pairs = new List<(int A, int B)> { (0, 1), (1, 2), (2, 0) };
        int tip = 2;
        for (int vertex = 3; vertex < nodeCount; vertex++)
        {
            pairs.Add((0, vertex));
            pairs.Add((1, vertex));
            pairs.Add((tip, vertex));
            tip = vertex;
        }
        return Edges(pairs.ToArray());
    }
}
