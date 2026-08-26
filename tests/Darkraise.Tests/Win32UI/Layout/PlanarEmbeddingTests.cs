namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;

public class PlanarEmbeddingTests
{
    public static IEnumerable<object[]> NonPlanarGraphs =>
    [
        [5, CompleteGraph(5)],
        [6, CompleteBipartiteGraph(3, 3)],
    ];

    [Fact]
    public void TreesCyclesGridsAndK4ArePlanar()
    {
        Assert.True(PlanarEmbedding.Compute(4, Edges((0, 1), (1, 2), (2, 3))).InputIsPlanar);
        Assert.True(PlanarEmbedding.Compute(4, Edges((0, 1), (1, 2), (2, 3), (3, 0))).InputIsPlanar);
        Assert.True(PlanarEmbedding.Compute(9, ThreeByThreeGrid()).InputIsPlanar);
        Assert.True(PlanarEmbedding.Compute(4, CompleteGraph(4)).InputIsPlanar);
    }

    [Theory]
    [MemberData(nameof(NonPlanarGraphs))]
    public void K5AndK33AreNonPlanar(int count, object edgeData) =>
        Assert.False(PlanarEmbedding.Compute(count, (PlanarEdge[])edgeData).InputIsPlanar);

    [Fact]
    public void RotationIsDeterministicCellularAndContainsEveryIncidentEdgeOnce()
    {
        var edges = ThreeByThreeGrid();
        var a = PlanarEmbedding.Compute(10, edges);
        var b = PlanarEmbedding.Compute(10, edges.Reverse().ToArray());

        Assert.Equal(a.Rotation, b.Rotation);
        AssertRotationContainsEveryIncidentEdgeOnce(10, a.AcceptedEdges, a.Rotation);
        AssertCellularEmbedding(10, a.AcceptedEdges, a.Rotation);
        Assert.Empty(a.Rotation[9]);
    }

    [Fact]
    public void ArticulationBlocksAndDisconnectedComponentsHaveOnePlanarRotation()
    {
        var edges = Edges(
            (0, 1), (1, 2), (2, 0),
            (2, 3), (3, 4), (4, 2),
            (6, 7), (6, 8), (6, 9), (7, 8), (7, 9), (8, 9));

        var result = PlanarEmbedding.Compute(11, edges);

        Assert.True(result.InputIsPlanar);
        AssertRotationContainsEveryIncidentEdgeOnce(11, result.AcceptedEdges, result.Rotation);
        AssertCellularEmbedding(11, result.AcceptedEdges, result.Rotation);
        Assert.Empty(result.Rotation[5]);
        Assert.Empty(result.Rotation[10]);
    }

    [Fact]
    public void NonPlanarInputKeepsThePriorityOrderedMaximalPlanarPrefix()
    {
        var edges = CompleteGraph(5)
            .Select((edge, index) => edge with
            {
                Id = 100 - index,
                ReferencePriority = index % 3,
                FlowRank = index % 2,
            })
            .ToArray();
        var priorityOrder = edges
            .OrderBy(edge => edge.ReferencePriority)
            .ThenBy(edge => edge.FlowRank)
            .ThenBy(edge => edge.Id)
            .ToArray();

        var result = PlanarEmbedding.Compute(5, edges.Reverse().ToArray());

        Assert.False(result.InputIsPlanar);
        Assert.Equal(priorityOrder.Take(9).Select(edge => edge.Id), result.AcceptedEdges.Select(edge => edge.Id));
        Assert.Equal(priorityOrder[9].Id, Assert.Single(result.ResidualEdges).Id);
        Assert.True(PlanarEmbedding.Compute(5, result.AcceptedEdges).InputIsPlanar);
        AssertRotationContainsEveryIncidentEdgeOnce(5, result.AcceptedEdges, result.Rotation);
        AssertCellularEmbedding(5, result.AcceptedEdges, result.Rotation);
    }

    [Fact]
    public void SelfLoopsAndParallelEdgesPreserveEveryOriginalIdOutsideTheSimpleTopology()
    {
        PlanarEdge[] edges =
        [
            new(12, 0, 0),
            new(7, 1, 0, 0, 9),
            new(3, 0, 1, 2, 4),
            new(5, 1, 0, 1, 7),
            new(11, 2, 2),
            new(8, 1, 2),
        ];

        var result = PlanarEmbedding.Compute(4, edges);

        Assert.True(result.InputIsPlanar);
        Assert.Equal(new[] { 3, 8 }, result.AcceptedEdges.Select(edge => edge.Id));
        Assert.Equal((0, 1, 2, 4),
            (result.AcceptedEdges[0].A, result.AcceptedEdges[0].B,
             result.AcceptedEdges[0].ReferencePriority, result.AcceptedEdges[0].FlowRank));
        var parallel = Assert.Single(result.ParallelEdgeIds);
        Assert.Equal(3, parallel.Key);
        Assert.Equal(new[] { 3, 5, 7 }, parallel.Value);
        Assert.Equal(new[] { 11, 12 }, result.SelfLoopEdgeIds);
        AssertRotationContainsEveryIncidentEdgeOnce(4, result.AcceptedEdges, result.Rotation);
        Assert.Empty(result.Rotation[3]);
    }

    [Fact]
    public void NormalizationAndResultsDoNotDependOnInputOrderOrEndpointDirection()
    {
        PlanarEdge[] first =
        [
            new(40, 2, 0), new(10, 1, 0), new(30, 2, 1), new(20, 3, 2), new(50, 0, 3),
        ];
        PlanarEdge[] second = first
            .Reverse()
            .Select(edge => edge with { A = edge.B, B = edge.A })
            .ToArray();

        var a = PlanarEmbedding.Compute(4, first);
        var b = PlanarEmbedding.Compute(4, second);

        Assert.Equal(a, b);
        Assert.All(a.AcceptedEdges, edge => Assert.True(edge.A < edge.B));
    }

    [Fact]
    public void InvalidNodeCountsEndpointsAndDuplicateIdsAreRejectedDeterministically()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanarEmbedding.Compute(-1, []));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanarEmbedding.Compute(2, [new(1, -1, 0)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanarEmbedding.Compute(2, [new(1, 0, 2)]));

        var first = Assert.Throws<ArgumentException>(() => PlanarEmbedding.Compute(3,
            [new(9, 0, 1), new(9, 1, 2)]));
        var second = Assert.Throws<ArgumentException>(() => PlanarEmbedding.Compute(3,
            [new(9, 1, 2), new(9, 0, 1)]));
        Assert.Equal(first.Message, second.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(23)]
    [InlineData(91)]
    public void GeneratedFaceInsertionsAndSubdivisionsRemainPlanar(int seed)
    {
        var (nodeCount, edges) = GeneratedPlanarGraph(seed, 36);

        var result = PlanarEmbedding.Compute(nodeCount, edges.Reverse().ToArray());

        Assert.True(result.InputIsPlanar);
        Assert.Empty(result.ResidualEdges);
        AssertRotationContainsEveryIncidentEdgeOnce(nodeCount, result.AcceptedEdges, result.Rotation);
        AssertCellularEmbedding(nodeCount, result.AcceptedEdges, result.Rotation);
        Assert.Equal(result, PlanarEmbedding.Compute(nodeCount, edges));
    }

    [Theory]
    [MemberData(nameof(NonPlanarGraphs))]
    public void KuratowskiGraphsLeaveAPlanarRecomputableAcceptedSet(int count, object edgeData)
    {
        var result = PlanarEmbedding.Compute(count, (PlanarEdge[])edgeData);

        Assert.NotEmpty(result.ResidualEdges);
        var recomputed = PlanarEmbedding.Compute(count, result.AcceptedEdges);
        Assert.True(recomputed.InputIsPlanar);
        Assert.Empty(recomputed.ResidualEdges);
        AssertRotationContainsEveryIncidentEdgeOnce(count, result.AcceptedEdges, result.Rotation);
        AssertCellularEmbedding(count, result.AcceptedEdges, result.Rotation);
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

    private static PlanarEdge[] CompleteBipartiteGraph(int leftCount, int rightCount)
    {
        var edges = new List<PlanarEdge>();
        for (int left = 0; left < leftCount; left++)
            for (int right = 0; right < rightCount; right++)
                edges.Add(new PlanarEdge(edges.Count, left, leftCount + right));
        return edges.ToArray();
    }

    private static PlanarEdge[] ThreeByThreeGrid() => Edges(
        (0, 1), (1, 2), (3, 4), (4, 5), (6, 7), (7, 8),
        (0, 3), (3, 6), (1, 4), (4, 7), (2, 5), (5, 8));

    private static (int NodeCount, PlanarEdge[] Edges) GeneratedPlanarGraph(int seed, int operations)
    {
        uint randomState = unchecked((uint)seed);
        var edgePairs = new HashSet<(int A, int B)> { (0, 1), (1, 2), (0, 2) };
        var faces = new List<(int A, int B, int C)> { (0, 1, 2) };
        int nodeCount = 3;

        for (int operation = 0; operation < operations; operation++)
        {
            int inserted = nodeCount++;
            if ((operation & 1) == 0)
            {
                int faceIndex = Next(faces.Count);
                var face = faces[faceIndex];
                faces.RemoveAt(faceIndex);
                AddEdge(face.A, inserted);
                AddEdge(face.B, inserted);
                AddEdge(face.C, inserted);
                faces.Add((face.A, face.B, inserted));
                faces.Add((face.B, face.C, inserted));
                faces.Add((face.C, face.A, inserted));
            }
            else
            {
                var subdivided = edgePairs.OrderBy(pair => pair.A).ThenBy(pair => pair.B)
                    .ElementAt(Next(edgePairs.Count));
                edgePairs.Remove(subdivided);
                AddEdge(subdivided.A, inserted);
                AddEdge(subdivided.B, inserted);

                var incidentFaces = faces
                    .Where(face => Contains(face, subdivided.A) && Contains(face, subdivided.B))
                    .ToArray();
                foreach (var face in incidentFaces)
                {
                    faces.Remove(face);
                    int third = face.A != subdivided.A && face.A != subdivided.B ? face.A
                        : face.B != subdivided.A && face.B != subdivided.B ? face.B
                        : face.C;
                    faces.Add((subdivided.A, inserted, third));
                    faces.Add((inserted, subdivided.B, third));
                }
            }
        }

        var edges = edgePairs
            .OrderBy(pair => pair.A)
            .ThenBy(pair => pair.B)
            .Select((pair, id) => new PlanarEdge(id, pair.A, pair.B))
            .ToArray();
        return (nodeCount, edges);

        void AddEdge(int a, int b) => edgePairs.Add((Math.Min(a, b), Math.Max(a, b)));
        int Next(int exclusiveMaximum)
        {
            randomState = unchecked((randomState * 1_664_525u) + 1_013_904_223u);
            return (int)(randomState % (uint)exclusiveMaximum);
        }
        static bool Contains((int A, int B, int C) face, int node) =>
            face.A == node || face.B == node || face.C == node;
    }

    private static void AssertRotationContainsEveryIncidentEdgeOnce(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation)
    {
        Assert.Equal(Enumerable.Range(0, nodeCount), rotation.Keys);
        for (int node = 0; node < nodeCount; node++)
        {
            var expected = edges
                .Where(edge => edge.A == node || edge.B == node)
                .Select(edge => edge.Id)
                .OrderBy(id => id);
            Assert.Equal(expected, rotation[node].OrderBy(id => id));
            Assert.Equal(rotation[node].Count, rotation[node].Distinct().Count());
        }
    }

    private static void AssertCellularEmbedding(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges,
        IReadOnlyDictionary<int, IReadOnlyList<int>> rotation)
    {
        var byId = edges.ToDictionary(edge => edge.Id);
        var visited = new HashSet<(int Node, int Edge)>();
        int faceCount = 0;

        foreach (var edge in edges)
        {
            VisitFace(edge.A, edge.Id);
            VisitFace(edge.B, edge.Id);
        }

        var (componentCount, isolatedCount) = ConnectedComponentCounts(nodeCount, edges);
        Assert.Equal((2 * componentCount) - isolatedCount, nodeCount - edges.Count + faceCount);

        void VisitFace(int startNode, int startEdge)
        {
            if (!visited.Add((startNode, startEdge)))
                return;

            faceCount++;
            int node = startNode;
            int edgeId = startEdge;
            while (true)
            {
                var edge = byId[edgeId];
                int nextNode = edge.A == node ? edge.B : edge.A;
                var aroundNext = rotation[nextNode];
                int incomingIndex = IndexOf(aroundNext, edgeId);
                int nextEdge = aroundNext[(incomingIndex + 1) % aroundNext.Count];
                node = nextNode;
                edgeId = nextEdge;
                if (node == startNode && edgeId == startEdge)
                    break;
                Assert.True(visited.Add((node, edgeId)), "Rotation closed a face walk at the wrong directed edge.");
            }
        }
    }

    private static (int Components, int Isolated) ConnectedComponentCounts(
        int nodeCount,
        IReadOnlyList<PlanarEdge> edges)
    {
        var adjacency = Enumerable.Range(0, nodeCount).Select(_ => new List<int>()).ToArray();
        foreach (var edge in edges)
        {
            adjacency[edge.A].Add(edge.B);
            adjacency[edge.B].Add(edge.A);
        }

        int count = 0;
        int isolated = 0;
        var seen = new bool[nodeCount];
        for (int root = 0; root < nodeCount; root++)
        {
            if (seen[root])
                continue;
            count++;
            if (adjacency[root].Count == 0)
                isolated++;
            var stack = new Stack<int>();
            stack.Push(root);
            seen[root] = true;
            while (stack.Count > 0)
                foreach (int next in adjacency[stack.Pop()])
                    if (!seen[next])
                    {
                        seen[next] = true;
                        stack.Push(next);
                    }
        }
        return (count, isolated);
    }

    private static int IndexOf(IReadOnlyList<int> values, int value)
    {
        for (int index = 0; index < values.Count; index++)
            if (values[index] == value)
                return index;
        return -1;
    }
}
