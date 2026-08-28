namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Controls;

public class PhysicalEmbeddingSeedBuilderTests
{
    [Fact]
    public void MinimizedStandardFixtureReturnsAnExactValidClusteredSeedNoWorseThanWitness()
    {
        Fixture fixture = StandardFixture(reverse: false);
        AssertWitnessIsExactValid(fixture);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(fixture.Input);

        Assert.Same(fixture.Embedding, result.Embedding);
        Assert.Equal(15, result.Embedding.AcceptedEdges.Count);
        Assert.Equal(4, result.Embedding.ResidualEdges.Count);
        Assert.Equal([3, 4, 5, 6, 7, 8], result.FrozenBodies.Single(body => body.BodyId == 3).NodeIndices);
        Assert.Equal([3, 4, 5, 6, 7, 8],
            result.FrozenBodies.Single(body => body.BodyId == 3).NodeIndices
                .OrderBy(node => result.NodePositions[node].Y)
                .ThenBy(node => result.NodePositions[node].X)
                .ThenBy(node => node));
        AssertExactValid(fixture.Input, result.NodePositions);
        Assert.True(CompareObjective(fixture, result.NodePositions, fixture.Witness) <= 0,
            $"candidate {Objective(fixture, result.NodePositions)} is worse than witness {Objective(fixture, fixture.Witness)}");
        Assert.True(result.Counters.EventConstraints > 0);
        Assert.True(result.Counters.RegularizedContacts > 0);
        Assert.True(result.Counters.ScaleProbes > 0);
        Assert.InRange(result.Counters.MaximumScaleExponent, 0, 149);
    }

    [Fact]
    public void ReversingAllCollectionHistoryProducesIdenticalCertifiedOutputAndCounters()
    {
        Fixture forward = StandardFixture(reverse: false);
        Fixture reverse = StandardFixture(reverse: true);

        var first = PhysicalEmbeddingSeedBuilder.Build(forward.Input);
        var second = PhysicalEmbeddingSeedBuilder.Build(reverse.Input);

        Assert.Equal(first.NodePositions, second.NodePositions);
        Assert.Equal(first.BodyTranslations, second.BodyTranslations);
        Assert.Equal(first.FrozenBodies, second.FrozenBodies);
        Assert.Equal(first.Embedding.AcceptedEdges, second.Embedding.AcceptedEdges);
        Assert.Equal(first.Embedding.ResidualEdges, second.Embedding.ResidualEdges);
        Assert.Equal(first.Counters, second.Counters);
    }

    [Theory]
    [InlineData(OrganicBodyKind.Declaration)]
    [InlineData(OrganicBodyKind.Ring)]
    [InlineData(OrganicBodyKind.FanEast)]
    [InlineData(OrganicBodyKind.FanFull)]
    [InlineData(OrganicBodyKind.Cascade)]
    internal void FixedBodiesAdjacentToExternalIncidencesKeepByteExactMemberDeltas(OrganicBodyKind kind)
    {
        PlanarEdge[] edges = [new(0, 0, 1), new(1, 1, 2)];
        var membership = new Dictionary<int, int> { [0] = 7, [1] = 7, [2] = 9 };
        var embedding = OrganicPhysicalEmbedding.Build(3, edges, [0, 1, 2], membership);
        var fixedBody = new OrganicBodyTemplate(
            7, kind, OrganicBodyTemplatePolicy.FixedReference, [0, 1],
            new Dictionary<int, GraphPoint> { [0] = default, [1] = new(2f, 1f) },
            [new OrganicTemplateOrientation(0, false)],
            [new OrganicIncidentPreference(1, 1, [OrganicTemplateSide.Left])],
            [0], [], [new OrganicPhysicalPrecedence(0, 1)]);
        var outside = OrganicBodyTemplateTests.Template(
            [2], new Dictionary<int, GraphPoint> { [2] = default }, 9, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        GraphRect[] rects = [OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect()];
        var input = OrganicBodyTemplateTests.SeedInput([fixedBody, outside], embedding, rects, []);

        var result = PhysicalEmbeddingSeedBuilder.Build(input);

        GraphPoint delta = new(
            result.NodePositions[1].X - result.NodePositions[0].X,
            result.NodePositions[1].Y - result.NodePositions[0].Y);
        Assert.Equal(new GraphPoint(2f, 1f), delta);
        AssertExactValid(input, result.NodePositions);
    }

    [Fact]
    public void InvariantFixedTemplateContactHasStructuredCertifiedFamilyRefusal()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(4, 0, 1)], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 0 });
        var body = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = default });

        OrganicPlacementException error = Refusal(
            OrganicBodyTemplateTests.SeedInput([body], embedding, [OrganicBodyTemplateTests.Rect(2f), OrganicBodyTemplateTests.Rect(2f)], []),
            "invariant fixed-template contact");

        Assert.Equal(["0"], error.BodyIds);
        Assert.Equal(["0", "1"], error.NodeIds);
        Assert.Equal(["4"], error.EdgeIds);
    }

    [Fact]
    public void IncompatibleFixedIncidentConeHasStructuredCertifiedFamilyRefusal()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            3, [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2)], [0, 1, 2],
            new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 1 });
        var fixedBody = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(2f, 0f) }, incident:
            [new OrganicIncidentPreference(1, 1, [OrganicTemplateSide.Right])]);
        var outside = OrganicBodyTemplateTests.Template(
            [2], new Dictionary<int, GraphPoint> { [2] = default }, 1, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);

        OrganicPlacementException error = Refusal(
            OrganicBodyTemplateTests.SeedInput(
                [fixedBody, outside], embedding,
                [OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect()], []),
            "incompatible fixed incident cone");

        Assert.Equal(["0"], error.BodyIds);
        Assert.Equal(["1"], error.NodeIds);
        Assert.Equal(["1"], error.EdgeIds);
    }

    [Fact]
    public void IncompatibleFixedPrecedenceDirectionHasStructuredCertifiedFamilyRefusal()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(0, 0, 1)], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 0 });
        var body = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = new(0f, 1f), [1] = default });

        OrganicPlacementException error = Refusal(
            OrganicBodyTemplateTests.SeedInput(
                [body], embedding, [OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect()],
                [new OrganicPhysicalPrecedence(0, 1)]),
            "incompatible precedence direction");

        Assert.Equal(["0"], error.BodyIds);
        Assert.Equal(["0", "1"], error.NodeIds);
    }

    [Fact]
    public void FiniteBinary32ScaleExhaustionHasStructuredCertifiedFamilyRefusal()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 1 });
        var first = OrganicBodyTemplateTests.Template(
            [0], new Dictionary<int, GraphPoint> { [0] = default }, 0, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        var second = OrganicBodyTemplateTests.Template(
            [1], new Dictionary<int, GraphPoint> { [1] = default }, 1, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        GraphRect huge = new(-float.MaxValue / 2f, -1f, float.MaxValue, 2f);

        OrganicPlacementException error = Refusal(
            OrganicBodyTemplateTests.SeedInput([first, second], embedding, [huge, huge], []),
            "exhausted finite binary32 scale");

        Assert.Equal(["0", "1"], error.BodyIds);
        Assert.Equal(["0", "1"], error.NodeIds);
    }

    [Fact]
    public void RefusalReasonsAndSortedOffendersAreStableUnderReversal()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(8, 0, 1)], [0, 1], new Dictionary<int, int> { [0] = 7, [1] = 7 });
        var body = OrganicBodyTemplateTests.Template(
            [1, 0], new Dictionary<int, GraphPoint> { [1] = default, [0] = default }, 7);
        var input = OrganicBodyTemplateTests.SeedInput(
            [body], embedding, [OrganicBodyTemplateTests.Rect(2f), OrganicBodyTemplateTests.Rect(2f)], []);
        var reversedEmbedding = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(8, 1, 0)], [0, 1], new Dictionary<int, int> { [1] = 7, [0] = 7 });

        OrganicPlacementException first = Assert.Throws<OrganicPlacementException>(() => PhysicalEmbeddingSeedBuilder.Build(input));
        OrganicPlacementException second = Assert.Throws<OrganicPlacementException>(() => PhysicalEmbeddingSeedBuilder.Build(
            input with { Embedding = reversedEmbedding, Bodies = input.Bodies.Reverse().ToArray() }));

        Assert.Equal(first.Message, second.Message);
        Assert.Equal(first.BodyIds, second.BodyIds);
        Assert.Equal(first.NodeIds, second.NodeIds);
        Assert.Equal(first.EdgeIds, second.EdgeIds);
    }

    private static OrganicPlacementException Refusal(PhysicalEmbeddingSeedInput input, string reason)
    {
        var error = Assert.Throws<OrganicPlacementException>(() => PhysicalEmbeddingSeedBuilder.Build(input));
        Assert.Equal(OrganicPlacementStage.PhysicalSeed, error.Stage);
        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
        Assert.Contains("certified", error.Message, StringComparison.OrdinalIgnoreCase);
        return error;
    }

    private static Fixture StandardFixture(bool reverse)
    {
        PlanarEdge[] edges = SubdividedK36();
        int[] rank = [7, 1, 9, 3, 5, 0, 8, 2, 6, 4];
        var membership = new Dictionary<int, int>
        {
            [0] = 0, [1] = 1, [2] = 2,
            [3] = 3, [4] = 3, [5] = 3, [6] = 3, [7] = 3, [8] = 3,
            [9] = 4,
        };
        var embedding = OrganicPhysicalEmbedding.Build(
            10,
            reverse ? edges.Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray() : edges,
            rank,
            reverse ? membership.Reverse().ToDictionary(pair => pair.Key, pair => pair.Value) : membership);
        var bodies = membership
            .GroupBy(pair => pair.Value)
            .OrderBy(group => group.Key)
            .Select(group => OrganicBodyTemplateTests.Template(
                group.Select(pair => pair.Key).Order().ToArray(),
                new Dictionary<int, GraphPoint>(), group.Key,
                group.Key == 3 ? OrganicBodyKind.OrderedShared : OrganicBodyKind.Lone,
                OrganicBodyTemplatePolicy.EmbeddingDerived))
            .ToArray();
        if (reverse)
            bodies = bodies.Reverse().Select(body => body with { NodeIndices = body.NodeIndices.Reverse().ToArray() }).ToArray();
        GraphRect[] rects = Enumerable.Repeat(OrganicBodyTemplateTests.Rect(), 10).ToArray();
        OrganicPhysicalPrecedence[] precedence =
        [
            new(1, 2), new(2, 0),
            new(3, 4), new(4, 5), new(5, 6), new(6, 7), new(7, 8),
        ];
        if (reverse)
            precedence = precedence.Reverse().ToArray();
        var input = OrganicBodyTemplateTests.SeedInput(bodies, embedding, rects, precedence);
        var witness = embedding.SeedPositions.ToDictionary(pair => pair.Key, pair => pair.Value);
        witness[6] = new GraphPoint(witness[6].X - (5f / 16f), witness[6].Y - (4f / 16f));
        return new(input, embedding, witness);
    }

    private static void AssertWitnessIsExactValid(Fixture fixture)
    {
        Assert.Equal(15, fixture.Embedding.AcceptedEdges.Count);
        Assert.Equal(4, fixture.Embedding.ResidualEdges.Count);
        AssertExactValid(fixture.Input, fixture.Witness);
        Assert.Equal([3, 4, 5, 6, 7, 8], Enumerable.Range(3, 6)
            .OrderBy(node => fixture.Witness[node].Y)
            .ThenBy(node => fixture.Witness[node].X)
            .ThenBy(node => node));
    }

    private static void AssertExactValid(PhysicalEmbeddingSeedInput input, IReadOnlyDictionary<int, GraphPoint> positions)
    {
        Assert.All(input.Precedence, item => Assert.True(positions[item.BeforeNode].Y < positions[item.AfterNode].Y));
        for (int first = 0; first < input.NodeClearance.Count; first++)
        for (int second = first + 1; second < input.NodeClearance.Count; second++)
            Assert.False(Overlap(At(input.NodeClearance[first], positions[first]), At(input.NodeClearance[second], positions[second])));

        PlanarEdge[] physical = input.Embedding.AcceptedEdges.Concat(input.Embedding.ResidualEdges).ToArray();
        foreach (PlanarEdge edge in physical)
        {
            GraphPoint a = Centre(At(input.NodeContent[edge.A], positions[edge.A]));
            GraphPoint b = Centre(At(input.NodeContent[edge.B], positions[edge.B]));
            for (int node = 0; node < input.NodeClearance.Count; node++)
            {
                if (node == edge.A || node == edge.B)
                    continue;
                Assert.False(GraphGeometry.SegmentIntersectsRect(a, b, At(input.NodeClearance[node], positions[node])),
                    $"edge {edge.Id} hits node {node}");
            }
        }

        foreach (var face in input.Embedding.ProtectedFaces)
            Assert.Equal(Math.Sign(SignedArea(input.Embedding.SeedPositions, face)), Math.Sign(SignedArea(positions, face)));
        AssertRotation(input.Embedding, positions);
    }

    private static void AssertRotation(OrganicPhysicalEmbeddingResult embedding, IReadOnlyDictionary<int, GraphPoint> positions)
    {
        var byId = embedding.AcceptedEdges.ToDictionary(edge => edge.Id);
        foreach ((int node, IReadOnlyList<int> expected) in embedding.Rotation)
        {
            int[] actual = expected
                .OrderBy(edgeId => Math.Atan2(
                    positions[Other(byId[edgeId], node)].Y - positions[node].Y,
                    positions[Other(byId[edgeId], node)].X - positions[node].X))
                .ToArray();
            if (actual.Length == 0)
                continue;
            int start = Array.IndexOf(actual, expected[0]);
            int[] rotated = Enumerable.Range(0, actual.Length).Select(offset => actual[(start + offset) % actual.Length]).ToArray();
            Assert.Equal(expected, rotated);
        }
    }

    private static int Other(PlanarEdge edge, int node) => edge.A == node ? edge.B : edge.A;

    private static int CompareObjective(Fixture fixture, IReadOnlyDictionary<int, GraphPoint> first, IReadOnlyDictionary<int, GraphPoint> second)
    {
        (double Area, double Length, double Perturbation) a = Objective(fixture, first);
        (double Area, double Length, double Perturbation) b = Objective(fixture, second);
        int compare = a.Area.CompareTo(b.Area);
        if (compare != 0) return compare;
        compare = a.Length.CompareTo(b.Length);
        return compare != 0 ? compare : a.Perturbation.CompareTo(b.Perturbation);
    }

    private static (double Area, double Length, double Perturbation) Objective(
        Fixture fixture, IReadOnlyDictionary<int, GraphPoint> positions)
    {
        float minX = positions.Values.Min(point => point.X);
        float minY = positions.Values.Min(point => point.Y);
        float maxX = positions.Values.Max(point => point.X);
        float maxY = positions.Values.Max(point => point.Y);
        double length = fixture.Embedding.AcceptedEdges.Concat(fixture.Embedding.ResidualEdges).Sum(edge =>
            Math.Sqrt(
                Math.Pow(positions[edge.A].X - positions[edge.B].X, 2)
                + Math.Pow(positions[edge.A].Y - positions[edge.B].Y, 2)));
        double perturbation = positions.Sum(pair =>
            Math.Pow(pair.Value.X - fixture.Embedding.SeedPositions[pair.Key].X, 2)
            + Math.Pow(pair.Value.Y - fixture.Embedding.SeedPositions[pair.Key].Y, 2));
        return ((maxX - minX) * (maxY - minY), length, perturbation);
    }

    private static double SignedArea(IReadOnlyDictionary<int, GraphPoint> positions, IReadOnlyList<int> face)
    {
        double twice = 0;
        for (int i = 0; i < face.Count; i++)
        {
            GraphPoint a = positions[face[i]];
            GraphPoint b = positions[face[(i + 1) % face.Count]];
            twice += ((double)a.X * b.Y) - ((double)a.Y * b.X);
        }
        return twice / 2d;
    }

    private static GraphRect At(GraphRect rect, GraphPoint point) =>
        new(rect.X + point.X, rect.Y + point.Y, rect.Width, rect.Height);
    private static GraphPoint Centre(GraphRect rect) => new(rect.X + rect.Width / 2f, rect.Y + rect.Height / 2f);
    private static bool Overlap(GraphRect a, GraphRect b) =>
        a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private static PlanarEdge[] SubdividedK36()
    {
        var pairs = new List<(int A, int B)>();
        for (int left = 0; left < 3; left++)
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
        return pairs.Select((pair, id) => new PlanarEdge(id, pair.A, pair.B)).ToArray();
    }

    private sealed record Fixture(
        PhysicalEmbeddingSeedInput Input,
        OrganicPhysicalEmbeddingResult Embedding,
        IReadOnlyDictionary<int, GraphPoint> Witness);
}
