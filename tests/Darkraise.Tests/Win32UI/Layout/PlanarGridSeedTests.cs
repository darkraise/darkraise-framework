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
    public void PathCycleK4ArticulationAndFourByFourGridHaveUniqueCrossingFreePoints(
        int nodeCount,
        object edgeData)
    {
        var edges = (PlanarEdge[])edgeData;
        var embedding = PlanarEmbedding.Compute(nodeCount, edges);

        var seed = PlanarGridSeed.Place(
            nodeCount,
            embedding.AcceptedEdges,
            embedding.Rotation,
            Enumerable.Range(0, nodeCount).ToArray());

        Assert.Equal(nodeCount, seed.Positions.Count);
        Assert.Equal(nodeCount, seed.Positions.Values.Distinct().Count());
        Assert.Empty(ProperCrossings(seed.Positions, edges));
    }

    [Fact]
    public void PlacementAndProtectedFacesDoNotDependOnInputOrderOrEndpointDirection()
    {
        var edges = Edges(
            (0, 1), (1, 2), (2, 3), (3, 0), (0, 2),
            (2, 4), (4, 5), (5, 2));
        int[] rank = [3, 0, 5, 1, 4, 2];
        var embedding = PlanarEmbedding.Compute(6, edges);
        var reordered = embedding.AcceptedEdges
            .Reverse()
            .Select(edge => edge with { A = edge.B, B = edge.A })
            .ToArray();

        var first = PlanarGridSeed.Place(6, embedding.AcceptedEdges, embedding.Rotation, rank);
        var second = PlanarGridSeed.Place(6, reordered, embedding.Rotation, rank);

        Assert.Equal(first, second);
        Assert.NotEmpty(first.ProtectedFaces);
        Assert.All(first.ProtectedFaces, face => AssertRealPositiveCycle(face, first.Positions, edges));
    }

    [Fact]
    public void DisconnectedVerticesBridgesAndBlocksArePlacedWithoutCoincidentPoints()
    {
        var edges = Edges(
            (0, 1), (1, 2),
            (3, 4), (4, 5), (5, 3),
            (5, 6),
            (6, 7), (7, 8), (8, 6));
        var embedding = PlanarEmbedding.Compute(11, edges);

        var seed = PlanarGridSeed.Place(
            11,
            embedding.AcceptedEdges,
            embedding.Rotation,
            Enumerable.Range(0, 11).Reverse().ToArray());

        Assert.Equal(11, seed.Positions.Values.Distinct().Count());
        Assert.Empty(ProperCrossings(seed.Positions, edges));
        Assert.Equal(2, seed.ProtectedFaces.Count);
        Assert.All(seed.ProtectedFaces, face => AssertRealPositiveCycle(face, seed.Positions, edges));
    }

    [Fact]
    public void MalformedRankEdgesAndRotationAreRejected()
    {
        var edges = Edges((0, 1), (1, 2), (2, 0));
        var embedding = PlanarEmbedding.Compute(3, edges);

        Assert.Throws<ArgumentException>(() =>
            PlanarGridSeed.Place(3, edges, embedding.Rotation, [0, 1]));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PlanarGridSeed.Place(3, [new PlanarEdge(9, 0, 3)], embedding.Rotation, [0, 1, 2]));

        var missingIncidentEdge = embedding.Rotation.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<int>)(pair.Key == 0 ? [pair.Value[0]] : pair.Value));
        Assert.Throws<ArgumentException>(() =>
            PlanarGridSeed.Place(3, edges, missingIncidentEdge, [0, 1, 2]));
    }

    private static IReadOnlyList<(int First, int Second)> ProperCrossings(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges)
    {
        var crossings = new List<(int First, int Second)>();
        for (int first = 0; first < edges.Count; first++)
        {
            for (int second = first + 1; second < edges.Count; second++)
            {
                var a = edges[first];
                var b = edges[second];
                if (a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B)
                    continue;
                if (GraphGeometry.IntersectSegments(
                        positions[a.A], positions[a.B], positions[b.A], positions[b.B])
                    == SegmentIntersectionKind.Proper)
                    crossings.Add((a.Id, b.Id));
            }
        }
        return crossings;
    }

    private static void AssertRealPositiveCycle(
        IReadOnlyList<int> face,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<PlanarEdge> edges)
    {
        Assert.True(face.Count >= 3);
        Assert.Equal(face.Count, face.Distinct().Count());
        for (int index = 0; index < face.Count; index++)
        {
            int a = face[index];
            int b = face[(index + 1) % face.Count];
            Assert.Contains(edges, edge =>
                (edge.A == a && edge.B == b) || (edge.A == b && edge.B == a));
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

    private static PlanarEdge[] Edges(params (int A, int B)[] pairs) => pairs
        .Select((pair, id) => new PlanarEdge(id, pair.A, pair.B))
        .ToArray();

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
}
