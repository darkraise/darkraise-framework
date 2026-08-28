namespace Darkraise.Tests.Win32UI;

using System.Reflection;
using System.Numerics;
using Darkraise.Win32UI.Layout.Graph;
using Darkraise.Win32UI.Controls;

public class PhysicalEmbeddingSeedBuilderTests
{
    [Fact]
    public void FailedZeroEventOrientationContributesWorkBeforeLaterOrientationSucceeds()
    {
        var original = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(7, 0, 1)], [0, 1],
            new Dictionary<int, int> { [0] = 10, [1] = 10 });
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(
                new Dictionary<int, GraphPoint> { [0] = default, [1] = new(1f, 0f) }),
        };
        var body = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(1f, 0f) }, 10) with
        {
            AllowedOrientations =
            [
                new OrganicTemplateOrientation(0, false),
                new OrganicTemplateOrientation(1, false),
            ],
        };
        GraphRect[] content = [new(0f, 0f, 0f, 0f), new(-1f, 0f, 0f, 0f)];
        var input = new PhysicalEmbeddingSeedInput(content, content, [body], embedding, [], 0f);

        PhysicalEmbeddingSeedResult forward = PhysicalEmbeddingSeedBuilder.Build(input);
        OrganicPhysicalEmbeddingResult reversedEmbedding = embedding with
        {
            AcceptedEdges = embedding.AcceptedEdges
                .Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray(),
        };
        PhysicalEmbeddingSeedResult reversed = PhysicalEmbeddingSeedBuilder.Build(input with
        {
            Embedding = reversedEmbedding,
        });

        long exactReplayedEventTotal = 2L * embedding.AcceptedEdges.Count;
        Assert.Equal(2, forward.Counters.OrientationCombinations);
        Assert.True(forward.Counters.EventConstraints >= exactReplayedEventTotal);
        Assert.Equal(exactReplayedEventTotal, forward.Counters.EventConstraints);
        Assert.Equal(forward.Counters, reversed.Counters);
        Assert.Equal(forward.NodePositions, reversed.NodePositions);
        Assert.Equal(forward.FrozenBodies, reversed.FrozenBodies);
    }

    [Fact]
    public void ZeroAcceptedEdgeEventReportsOnlyItsActualMultiEdgeCertificate()
    {
        PlanarEdge[] edges = [new(7, 0, 1), new(19, 2, 3)];
        var membership = new Dictionary<int, int> { [0] = 10, [1] = 10, [2] = 20, [3] = 20 };
        var original = OrganicPhysicalEmbedding.Build(4, edges, [0, 1, 2, 3], membership);
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(new Dictionary<int, GraphPoint>
            {
                [0] = default, [1] = new(1f, 0f), [2] = new(0f, 10f), [3] = new(2f, 10f),
            }),
        };
        OrganicBodyTemplate collapsed = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = default }, 10) with
        {
            AllowedOrientations =
            [
                new OrganicTemplateOrientation(0, false),
                new OrganicTemplateOrientation(1, false),
            ],
        };
        OrganicBodyTemplate sound = OrganicBodyTemplateTests.Template(
            [2, 3], new Dictionary<int, GraphPoint> { [2] = default, [3] = new(2f, 0f) }, 20);
        GraphRect[] content =
        [
            new(0f, 0f, 0f, 0f), new(0f, 0f, 0f, 0f),
            new(0f, 0f, 0f, 0f), new(0f, 0f, 0f, 0f),
        ];

        var input = new PhysicalEmbeddingSeedInput(content, content, [collapsed, sound], embedding, [], 0f);
        OrganicPlacementException error = Refusal(
            input,
            "accepted-edge nondegeneracy event is identically zero");
        OrganicPlacementException reversed = Refusal(
            input with
            {
                Bodies = input.Bodies.Reverse().ToArray(),
                Embedding = embedding with
                {
                    AcceptedEdges = embedding.AcceptedEdges.Reverse()
                        .Select(edge => edge with { A = edge.B, B = edge.A }).ToArray(),
                },
            },
            "accepted-edge nondegeneracy event is identically zero");

        Assert.Equal(["10"], error.BodyIds);
        Assert.Equal(["0", "1"], error.NodeIds);
        Assert.Equal(["7"], error.EdgeIds);
        Assert.Equal(error.Message, reversed.Message);
        Assert.Equal(error.BodyIds, reversed.BodyIds);
        Assert.Equal(error.NodeIds, reversed.NodeIds);
        Assert.Equal(error.EdgeIds, reversed.EdgeIds);
    }

    [Fact]
    public void PostScaleAcceptedEdgeCollapseReportsOnlyItsActualMultiEdgeCertificate()
    {
        PlanarEdge[] edges = [new(7, 0, 1), new(19, 2, 3)];
        var membership = new Dictionary<int, int> { [0] = 10, [1] = 10, [2] = 20, [3] = 30 };
        var original = OrganicPhysicalEmbedding.Build(4, edges, [0, 1, 2, 3], membership);
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(new Dictionary<int, GraphPoint>
            {
                [0] = new(16_777_216f, 0f), [1] = new(16_777_218f, 0f),
                [2] = new(16_777_216f, 1f), [3] = new(16_777_220f, 1f),
            }),
        };
        OrganicBodyTemplate fixedBody = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(0.75f, 0f) }, 10);
        OrganicBodyTemplate second = OrganicBodyTemplateTests.Template(
            [2], new Dictionary<int, GraphPoint>(), 20, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        OrganicBodyTemplate third = OrganicBodyTemplateTests.Template(
            [3], new Dictionary<int, GraphPoint>(), 30, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        GraphRect point = new(0f, 0f, 0f, 0f);
        GraphRect[] content = [point, new(-0.75f, 0f, 0f, 0f), point, point];
        GraphRect[] clearance = [point, point, OrganicBodyTemplateTests.Rect(1_000_000f), point];
        var input = new PhysicalEmbeddingSeedInput(
            content, clearance, [fixedBody, second, third], embedding, [], 0f);

        OrganicPlacementException error = Refusal(
            input, "accepted edge collapsed after certified scale probe");
        OrganicPlacementException reversed = Refusal(
            input with
            {
                Bodies = input.Bodies.Reverse().ToArray(),
                Embedding = embedding with
                {
                    AcceptedEdges = embedding.AcceptedEdges.Reverse()
                        .Select(edge => edge with { A = edge.B, B = edge.A }).ToArray(),
                },
            },
            "accepted edge collapsed after certified scale probe");

        Assert.Equal(["10"], error.BodyIds);
        Assert.Equal(["0", "1"], error.NodeIds);
        Assert.Equal(["7"], error.EdgeIds);
        Assert.Equal(error.Message, reversed.Message);
        Assert.Equal(error.BodyIds, reversed.BodyIds);
        Assert.Equal(error.NodeIds, reversed.NodeIds);
        Assert.Equal(error.EdgeIds, reversed.EdgeIds);
    }

    [Fact]
    public void LimitingCellIncludesLargestReciprocalPowerWhoseClosedIntervalIsRootFree()
    {
        int interior = CertifiedPhysicalSeedFamily.FirstRootFreeReciprocalExponent(
            [(-0.3f, 1f, 0f)]);
        int endpoint = CertifiedPhysicalSeedFamily.FirstRootFreeReciprocalExponent(
            [(-0.25f, 1f, 0f)]);

        Assert.Equal(2, interior);
        Assert.Equal(3, endpoint);
        Assert.Equal(0.25f, MathF.ScaleB(1f, -interior));
        Assert.Equal(0.125f, MathF.ScaleB(1f, -endpoint));
    }

    [Fact]
    public void RequiredIdenticallyZeroAcceptedEdgeEventRefusesWithoutPartialResult()
    {
        var original = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(7, 0, 1)], [0, 1],
            new Dictionary<int, int> { [0] = 0, [1] = 0 });
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(
                new Dictionary<int, GraphPoint> { [0] = default, [1] = default }),
        };
        var collapsed = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = default });
        GraphRect point = new(0f, 0f, 0f, 0f);

        OrganicPlacementException error = Refusal(
            OrganicBodyTemplateTests.SeedInput([collapsed], embedding, [point, point], []),
            "accepted-edge nondegeneracy event is identically zero");

        Assert.Equal(OrganicPlacementStage.PhysicalSeed, error.Stage);
        Assert.Equal(["0"], error.BodyIds);
        Assert.Equal(["0", "1"], error.NodeIds);
        Assert.Equal(["7"], error.EdgeIds);
    }

    [Fact]
    public void EventCertificatesCoverAcceptedEdgeNondegeneracyAndEveryForeignAcceptedVertex()
    {
        PlanarEdge[] edges = [new(0, 0, 1), new(1, 1, 2), new(2, 2, 0)];
        var membership = Enumerable.Range(0, 3).ToDictionary(node => node, node => node);
        OrganicPhysicalEmbeddingResult original = OrganicPhysicalEmbedding.Build(3, edges, [0, 1, 2], membership);
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(
                new Dictionary<int, GraphPoint> { [0] = new(0f, 0f), [1] = new(4f, 0f), [2] = new(1f, 3f) }),
        };
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, 3).Select(node => OrganicBodyTemplateTests.Template(
            [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived)).ToArray();
        GraphRect point = new(0f, 0f, 0f, 0f);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(
            OrganicBodyTemplateTests.SeedInput(bodies, embedding, [point, point, point], []));

        int incidentRayPairs = embedding.Rotation.Values.Sum(rotation => rotation.Count * (rotation.Count - 1) / 2);
        int expected = embedding.AcceptedEdges.Count
            + embedding.AcceptedEdges.Sum(edge => embedding.SeedPositions.Keys.Count(node => node != edge.A && node != edge.B))
            + incidentRayPairs
            + embedding.ProtectedFaces.Count;
        Assert.Equal(expected, result.Counters.EventConstraints);
    }

    [Fact]
    public void ForeignAcceptedVertexEventKeepsTheFirstProbeInsideTheTrueLimitingCell()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            3, [new PlanarEdge(0, 0, 1)], [0, 1, 2],
            new Dictionary<int, int> { [0] = 0, [1] = 1, [2] = 2 });
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, 3).Select(node => OrganicBodyTemplateTests.Template(
            [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived)).ToArray();
        GraphRect point = new(0f, 0f, 0f, 0f);
        var input = OrganicBodyTemplateTests.SeedInput(bodies, embedding, [point, point, point], []);
        IReadOnlyDictionary<int, GraphPoint> positions = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f),
            [1] = new(1f, 0f),
            [2] = new(0f, 0.3f),
        };
        IReadOnlyDictionary<int, GraphPoint> directions = new Dictionary<int, GraphPoint>
        {
            [0] = default,
            [1] = default,
            [2] = new(0f, -1f),
        };

        int exponent = CertifiedPhysicalSeedFamily.FirstRootFreeReciprocalExponentForEvents(
            input, positions, directions, bodies);

        Assert.Equal(2, exponent);
        Assert.Equal(0.25f, MathF.ScaleB(1f, -exponent));
    }

    [Fact]
    public void AnyIncidentPreferenceAddsNoConeBoundaryEvents()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(0, 0, 1)], [0, 1],
            new Dictionary<int, int> { [0] = 0, [1] = 1 });
        var first = OrganicBodyTemplateTests.Template(
            [0], new Dictionary<int, GraphPoint>(), 0, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived,
            [new OrganicIncidentPreference(0, 0, [OrganicTemplateSide.Any])]);
        var second = OrganicBodyTemplateTests.Template(
            [1], new Dictionary<int, GraphPoint>(), 1, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        GraphRect point = new(0f, 0f, 0f, 0f);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(
            OrganicBodyTemplateTests.SeedInput([first, second], embedding, [point, point], []));

        int expectedWithoutCone = embedding.AcceptedEdges.Count + embedding.ProtectedFaces.Count;
        Assert.Equal(expectedWithoutCone, result.Counters.EventConstraints);
    }

    [Fact]
    public void IncidentConeMembershipUsesExactBinary32DifferencesAtExtremeCoordinates()
    {
        GraphPoint member = new(-float.MaxValue, -float.MaxValue);
        GraphPoint other = new(float.MaxValue, float.MaxValue / 2f);

        Assert.True(CertifiedPhysicalSeedFamily.IsInCone(
            OrganicTemplateSide.Right, member, other));
        Assert.False(CertifiedPhysicalSeedFamily.IsInCone(
            OrganicTemplateSide.Bottom, member, other));
    }

    [Fact]
    public void ExtremeFinitePlacedRectanglesWithLargeGapAreIndexedAndRejectedExactly()
    {
        var original = OrganicPhysicalEmbedding.Build(
            2, [], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 1 });
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(
                new Dictionary<int, GraphPoint> { [0] = default, [1] = default }),
        };
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, 2).Select(node => OrganicBodyTemplateTests.Template(
            [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived)).ToArray();
        GraphRect[] rectangles =
        [
            new(-float.MaxValue, 0f, 0f, 1f),
            new(-(float.MaxValue * 0.75f), 0f, 0f, 1f),
        ];
        var input = new PhysicalEmbeddingSeedInput(
            rectangles, rectangles, bodies, embedding, [], float.MaxValue);

        OrganicPlacementException forward = Refusal(input, "outside the finite exact line-avoidance event family");
        OrganicPlacementException reverse = Refusal(
            input with { Bodies = bodies.Reverse().ToArray() },
            "outside the finite exact line-avoidance event family");

        Assert.Equal(["0", "1"], forward.NodeIds);
        Assert.Equal(forward.Message, reverse.Message);
        Assert.Equal(forward.BodyIds, reverse.BodyIds);
        Assert.Equal(forward.NodeIds, reverse.NodeIds);
        Assert.Equal(forward.EdgeIds, reverse.EdgeIds);
    }

    [Fact]
    public void LaterValidScaleBeatsTheFirstValidCandidateByObjective()
    {
        var original = OrganicPhysicalEmbedding.Build(
            3, [new PlanarEdge(0, 1, 2)], [0, 1, 2],
            new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 1 });
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(
                new Dictionary<int, GraphPoint>
                {
                    [0] = new(0f, 0f), [1] = new(100f, 0f), [2] = new(20f, 0f),
                }),
        };
        var fixedBody = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(100f, 0f) });
        var lone = OrganicBodyTemplateTests.Template(
            [2], new Dictionary<int, GraphPoint>(), 1, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        GraphRect[] rectangles =
        [
            OrganicBodyTemplateTests.Rect(30f),
            OrganicBodyTemplateTests.Rect(2f),
            OrganicBodyTemplateTests.Rect(12f),
        ];
        var input = OrganicBodyTemplateTests.SeedInput([fixedBody, lone], embedding, rectangles, []);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(input);

        AssertExactValid(input, result.NodePositions);
        Assert.Equal(20f, MathF.Abs(result.NodePositions[1].X - result.NodePositions[2].X));
        Assert.True(result.Counters.ScaleProbes > 2);
    }

    [Fact]
    public void ExponentZeroAcceptsExactFiniteEmbeddingDerivedMapWithoutOverflow()
    {
        var original = OrganicPhysicalEmbedding.Build(
            3, [], [0, 1, 2], new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 0 });
        var expected = new Dictionary<int, GraphPoint>
        {
            [0] = new(-float.MaxValue, -3f),
            [1] = new(-float.MaxValue / 2f, -2f),
            [2] = new(float.MaxValue, -1f),
        };
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(expected),
        };
        var body = OrganicBodyTemplateTests.Template(
            [0, 1, 2], new Dictionary<int, GraphPoint>(), 0, OrganicBodyKind.OrderedShared,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        GraphRect point = new(0f, 0f, 0f, 0f);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(
            OrganicBodyTemplateTests.SeedInput([body], embedding, [point, point, point], []));

        foreach ((int node, GraphPoint pointValue) in expected)
        {
            Assert.Equal(BitConverter.SingleToInt32Bits(pointValue.X),
                BitConverter.SingleToInt32Bits(result.NodePositions[node].X));
            Assert.Equal(BitConverter.SingleToInt32Bits(pointValue.Y),
                BitConverter.SingleToInt32Bits(result.NodePositions[node].Y));
        }
    }

    [Fact]
    public void CandidateMapBitIdentityDistinguishesSignedZeroAndHonorsHashContract()
    {
        float negativeZero = BitConverter.Int32BitsToSingle(int.MinValue);
        IReadOnlyDictionary<int, GraphPoint> positive = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 2f),
            [1] = new(3f, 4f),
        };
        IReadOnlyDictionary<int, GraphPoint> signed = new Dictionary<int, GraphPoint>
        {
            [1] = new(3f, 4f),
            [0] = new(negativeZero, 2f),
        };
        IReadOnlyDictionary<int, GraphPoint> equalBitsReversed = new Dictionary<int, GraphPoint>
        {
            [1] = new(3f, 4f),
            [0] = new(0f, 2f),
        };
        IEqualityComparer<IReadOnlyDictionary<int, GraphPoint>> comparer =
            CertifiedPhysicalSeedFamily.PositionMapBitComparer;

        Assert.False(CertifiedPhysicalSeedFamily.PositionMapsHaveSameBits(positive, signed));
        Assert.False(comparer.Equals(positive, signed));
        Assert.True(CertifiedPhysicalSeedFamily.PositionMapsHaveSameBits(positive, equalBitsReversed));
        Assert.True(comparer.Equals(positive, equalBitsReversed));
        Assert.Equal(comparer.GetHashCode(positive), comparer.GetHashCode(equalBitsReversed));
    }

    [Fact]
    public void MinimizedStandardFixtureReturnsAnExactValidClusteredSeedNoWorseThanWitness()
    {
        Fixture fixture = StandardFixture(reverse: false);
        AssertWitnessIsExactValid(fixture);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(fixture.Input);

        Assert.Same(fixture.Embedding, result.Embedding);
        Assert.Equal(15, result.Embedding.AcceptedEdges.Count);
        Assert.Equal(4, result.Embedding.ResidualEdges.Count);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14],
            result.Embedding.AcceptedEdges.Select(edge => edge.Id).Order());
        Assert.Equal([15, 16, 17, 18], result.Embedding.ResidualEdges.Select(edge => edge.Id).Order());
        Assert.Equal(7, result.Embedding.ProtectedFaces.Count);
        Assert.Equal([3, 4, 5, 6, 7, 8], result.FrozenBodies.Single(body => body.BodyId == 3).NodeIndices);
        Assert.Equal([3, 4, 5, 6, 7, 8],
            result.FrozenBodies.Single(body => body.BodyId == 3).NodeIndices
                .OrderBy(node => result.NodePositions[node].Y)
                .ThenBy(node => result.NodePositions[node].X)
                .ThenBy(node => node));
        AssertExactValid(fixture.Input, result.NodePositions);
        Assert.True(CompareObjective(fixture, result.NodePositions, fixture.Witness) <= 0,
            $"candidate {Objective(fixture, result.NodePositions)} is worse than witness {Objective(fixture, fixture.Witness)}; "
            + string.Join(",", result.NodePositions.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}=({pair.Value.X},{pair.Value.Y})"))
            + "; seed=" + string.Join(",", fixture.Embedding.SeedPositions.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}=({pair.Value.X},{pair.Value.Y})"))
            + $"; counters={result.Counters}");
        Assert.True(result.Counters.EventConstraints > 0);
        Assert.True(result.Counters.RegularizedContacts > 0);
        Assert.Equal(1, result.Counters.OrientationCombinations);
        Assert.True(result.Counters.IndexedCandidates > 0);
        Assert.True(result.Counters.ExactProbes >= result.Counters.IndexedCandidates);
        Assert.True(result.Counters.ScaleProbes > 0);
        Assert.InRange(result.Counters.MaximumScaleExponent, 0, 127);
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
    public void JointFamilyRegularizesTwoIndependentContactsInOneParameter()
    {
        PlanarEdge[] edges = [new(0, 0, 1), new(1, 3, 4)];
        var membership = Enumerable.Range(0, 6).ToDictionary(node => node, node => node);
        var original = OrganicPhysicalEmbedding.Build(6, edges, [0, 1, 2, 3, 4, 5], membership);
        var seed = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f), [1] = new(4f, 0f), [2] = new(2f, 0f),
            [3] = new(0f, 8f), [4] = new(4f, 8f), [5] = new(2f, 8f),
        };
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(seed),
        };
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, 6)
            .Select(node => OrganicBodyTemplateTests.Template(
                [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
                OrganicBodyTemplatePolicy.EmbeddingDerived))
            .ToArray();
        GraphRect[] rects = Enumerable.Repeat(OrganicBodyTemplateTests.Rect(), 6).ToArray();
        var input = OrganicBodyTemplateTests.SeedInput(bodies, embedding, rects, []);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(input);

        AssertExactValid(input, result.NodePositions);
        Assert.True(result.Counters.RegularizedContacts >= 2);
        Assert.True(result.NodePositions.Count(pair => pair.Value != seed[pair.Key]) >= 2);
    }

    [Fact]
    public void LowerErrorInvalidOrientationDoesNotMaskValidOrientation()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(0, 0, 1)], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 0 });
        var body = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(2f, 0f) }) with
        {
            AllowedOrientations =
            [
                new OrganicTemplateOrientation(0, false),
                new OrganicTemplateOrientation(2, false),
            ],
        };
        var input = OrganicBodyTemplateTests.SeedInput(
            [body], embedding, [OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect()],
            [new OrganicPhysicalPrecedence(1, 0)]);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(input);

        Assert.True(result.NodePositions[1].X < result.NodePositions[0].X);
        Assert.Equal(new GraphPoint(-2f, 0f), result.FrozenBodies[0].LocalPositions[1]);
    }

    [Fact]
    public void GeometricObjectiveBeatsLowerTemplateFitError()
    {
        var original = OrganicPhysicalEmbedding.Build(
            2, [], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 0 });
        var embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(
                new Dictionary<int, GraphPoint> { [0] = default, [1] = new(24f, 0f) }),
        };
        var body = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(24f, 0f) }) with
        {
            AllowedOrientations =
            [
                new OrganicTemplateOrientation(0, false),
                new OrganicTemplateOrientation(1, false),
            ],
        };
        GraphRect tall = new(-0.5f, -10f, 1f, 20f);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(
            OrganicBodyTemplateTests.SeedInput([body], embedding, [tall, tall], []));

        Assert.Equal(new GraphPoint(0f, 24f), result.FrozenBodies[0].LocalPositions[1]);
    }

    [Fact]
    public void ExactCyclicOrderSeparatesExtremeRaysWhoseAtan2ValuesCollide()
    {
        GraphPoint centre = new(-float.MaxValue, 0f);
        var rays = new (int EdgeId, GraphPoint Endpoint)[]
        {
            (9, new GraphPoint(float.MaxValue, 2f)),
            (3, new GraphPoint(float.MaxValue, 1f)),
            (7, new GraphPoint(-float.MaxValue, -1f)),
        };
        Assert.Equal(
            Math.Atan2(rays[0].Endpoint.Y - centre.Y, rays[0].Endpoint.X - centre.X),
            Math.Atan2(rays[1].Endpoint.Y - centre.Y, rays[1].Endpoint.X - centre.X));
        Type type = typeof(PhysicalEmbeddingSeedBuilder).Assembly.GetType(
            "Darkraise.Win32UI.Layout.Graph.ExactCyclicRotation")!;
        MethodInfo method = Assert.Single(type.GetMethods(BindingFlags.Static | BindingFlags.NonPublic),
            candidate => candidate.Name == "Order");

        int[] forward = (int[])method.Invoke(null, [centre, rays])!;
        int[] reverse = (int[])method.Invoke(null, [centre, rays.Reverse().ToArray()])!;

        Assert.Equal([7, 3, 9], forward);
        Assert.Equal(forward, reverse);
    }

    [Fact]
    public void ManyOrientationChoicesUseDeterministicVectorWithoutNumericOrdinal()
    {
        const int count = 5;
        var embedding = OrganicPhysicalEmbedding.Build(
            count, [], Enumerable.Range(0, count).ToArray(),
            Enumerable.Range(0, count).ToDictionary(node => node, node => node));
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, count).Select(node =>
            OrganicBodyTemplateTests.Template(
                [node], new Dictionary<int, GraphPoint> { [node] = default }, node) with
            {
                AllowedOrientations =
                [
                    new OrganicTemplateOrientation(0, false),
                    new OrganicTemplateOrientation(1, false),
                    new OrganicTemplateOrientation(2, false),
                ],
            }).ToArray();
        GraphRect[] points = Enumerable.Repeat(new GraphRect(0f, 0f, 0f, 0f), count).ToArray();

        PhysicalEmbeddingSeedResult forward = PhysicalEmbeddingSeedBuilder.Build(
            OrganicBodyTemplateTests.SeedInput(bodies, embedding, points, []));
        PhysicalEmbeddingSeedResult reverse = PhysicalEmbeddingSeedBuilder.Build(
            OrganicBodyTemplateTests.SeedInput(bodies.Reverse().ToArray(), embedding, points, []));

        Assert.Equal(forward.NodePositions, reverse.NodePositions);
        Assert.Equal(243L, Counter(forward, "OrientationCombinations"));
        Assert.Equal(Counter(forward, "OrientationCombinations"), Counter(reverse, "OrientationCombinations"));
        Assert.All(forward.FrozenBodies, body => Assert.Equal(
            new OrganicTemplateOrientation(0, false), Assert.Single(body.AllowedOrientations)));
    }

    [Fact]
    public void LongOrientationChoiceVectorsCompareWithoutNumericEncodingOverflow()
    {
        int[] first = Enumerable.Repeat(int.MaxValue, 256).ToArray();
        int[] second = first.ToArray();
        second[^1]--;

        Assert.True(LexicographicOrientationChoices.Compare(first, second) > 0);
        Assert.True(LexicographicOrientationChoices.Compare(second, first) < 0);
        Assert.Equal(0, LexicographicOrientationChoices.Compare(first, first.ToArray()));
    }

    [Fact]
    public void MovableExternalEndpointCanRepairInitialFixedIncidentCone()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            3, [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2)], [0, 1, 2],
            new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 1 });
        var fixedBody = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(2f, 0f) }, incident:
            [new OrganicIncidentPreference(1, 1, [OrganicTemplateSide.Right])]);
        var outside = OrganicBodyTemplateTests.Template(
            [2], new Dictionary<int, GraphPoint>(), 1, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        var input = OrganicBodyTemplateTests.SeedInput(
            [fixedBody, outside], embedding,
            [OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect()], []);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(input);

        GraphPoint member = Centre(At(input.NodeContent[1], result.NodePositions[1]));
        GraphPoint other = Centre(At(input.NodeContent[2], result.NodePositions[2]));
        Assert.True(other.X - member.X > MathF.Abs(other.Y - member.Y));
    }

    [Fact]
    public void FrozenFixedDeltasSurviveLargeWorldTranslationWithoutSubtraction()
    {
        var original = OrganicPhysicalEmbedding.Build(
            2, [new PlanarEdge(0, 0, 1)], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 0 });
        var embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(
                new Dictionary<int, GraphPoint> { [0] = new(16_777_216f, 16_777_216f), [1] = new(16_777_218f, 16_777_216f) }),
        };
        var body = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(1f, 0f) });
        GraphRect point = new(0f, 0f, 0f, 0f);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(
            OrganicBodyTemplateTests.SeedInput([body], embedding, [point, point], []));

        Assert.Equal(new GraphPoint(1f, 0f), result.FrozenBodies[0].LocalPositions[1]);
        Assert.NotEqual(result.NodePositions[0], result.NodePositions[1]);
    }

    [Fact]
    public void AsymmetricContentCentersDriveAllPhysicalGeometryPredicates()
    {
        PlanarEdge[] edges = [new(0, 0, 1), new(1, 2, 3)];
        var membership = Enumerable.Range(0, 4).ToDictionary(node => node, node => node);
        var original = OrganicPhysicalEmbedding.Build(4, edges, [0, 1, 2, 3], membership);
        var seed = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f), [1] = new(6f, 6f), [2] = new(0f, 6f), [3] = new(6f, 0f),
        };
        var embedding = original with { SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(seed) };
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, 4)
            .Select(node => OrganicBodyTemplateTests.Template(
                [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
                OrganicBodyTemplatePolicy.EmbeddingDerived))
            .ToArray();
        GraphRect[] content =
        [
            new(0f, 0f, 2f, 2f), new(-2f, -2f, 2f, 2f),
            new(10f, -2f, 2f, 2f), new(8f, 0f, 2f, 2f),
        ];
        GraphRect[] clearance = content.Select(rect => new GraphRect(rect.X, rect.Y, 0.5f, 0.5f)).ToArray();
        var input = new PhysicalEmbeddingSeedInput(content, clearance, bodies, embedding, [], 0f);

        PhysicalEmbeddingSeedResult result = PhysicalEmbeddingSeedBuilder.Build(input);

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
            [new OrganicIncidentPreference(1, 1, [OrganicTemplateSide.Top])]);
        var outside = OrganicBodyTemplateTests.Template(
            [2], new Dictionary<int, GraphPoint> { [2] = default }, 1, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);

        OrganicPlacementException error = Refusal(
            OrganicBodyTemplateTests.SeedInput(
                [fixedBody, outside], embedding,
                [OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect()],
                [new OrganicPhysicalPrecedence(1, 2)]),
            "incompatible fixed incident cone");

        Assert.Equal(["0"], error.BodyIds);
        Assert.Equal(["1"], error.NodeIds);
        Assert.Equal(["1"], error.EdgeIds);
    }

    [Fact]
    public void IncidentFailureTrackerUnionsOnlyActualAttemptedCandidateCertificates()
    {
        var tracker = new IncidentFailureTracker();

        tracker.RecordBlockedCandidate([new IncidentConeFailure(7, 3, 11)]);
        tracker.RecordBlockedCandidate([new IncidentConeFailure(7, 3, 11)]);

        IncidentFailureSummary summary = tracker.Summary;
        Assert.Equal(2, tracker.BlockedCandidates);
        Assert.Equal([7], summary.BodyIds);
        Assert.Equal([3], summary.NodeIds);
        Assert.Equal([11], summary.EdgeIds);
    }

    [Fact]
    public void SatisfiedDeclaredIncidentIsAbsentFromActualConeRefusal()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            3, [new PlanarEdge(0, 0, 1), new PlanarEdge(1, 1, 2)], [0, 1, 2],
            new Dictionary<int, int> { [0] = 0, [1] = 0, [2] = 1 });
        var fixedBody = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(2f, 0f) }, incident:
            [
                new OrganicIncidentPreference(0, 0, [OrganicTemplateSide.Right]),
                new OrganicIncidentPreference(1, 1, [OrganicTemplateSide.Top]),
            ]);
        var outside = OrganicBodyTemplateTests.Template(
            [2], new Dictionary<int, GraphPoint> { [2] = default }, 1, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived);
        var input = OrganicBodyTemplateTests.SeedInput(
            [fixedBody, outside], embedding,
            [OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect(), OrganicBodyTemplateTests.Rect()],
            [new OrganicPhysicalPrecedence(1, 2)]);

        OrganicPlacementException forward = Refusal(input, "incompatible fixed incident cone");
        OrganicPlacementException reverse = Refusal(
            input with { Bodies = input.Bodies.Reverse().ToArray() },
            "incompatible fixed incident cone");

        Assert.Equal(["0"], forward.BodyIds);
        Assert.Equal(["1"], forward.NodeIds);
        Assert.Equal(["1"], forward.EdgeIds);
        Assert.Equal(forward.BodyIds, reverse.BodyIds);
        Assert.Equal(forward.NodeIds, reverse.NodeIds);
        Assert.Equal(forward.EdgeIds, reverse.EdgeIds);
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
    public void FiveMaximumSquaresExhaustTheFiniteBinary32PlacementDomain()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            5, [], [0, 1, 2, 3, 4],
            new Dictionary<int, int> { [0] = 0, [1] = 1, [2] = 2, [3] = 3, [4] = 4 });
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, 5).Select(node => OrganicBodyTemplateTests.Template(
            [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived)).ToArray();
        GraphRect huge = new(-float.MaxValue / 2f, -float.MaxValue / 2f, float.MaxValue, float.MaxValue);

        PhysicalEmbeddingSeedInput input = OrganicBodyTemplateTests.SeedInput(
            bodies, embedding, [huge, huge, huge, huge, huge], []);
        OrganicPlacementException error = Refusal(input, "certified-family finite binary32 placement domain exhausted");

        Assert.Equal(["0", "1", "2", "3", "4"], error.BodyIds);
        Assert.Equal(["0", "1", "2", "3", "4"], error.NodeIds);
    }

    [Fact]
    public void AnyIncidentPreferenceDoesNotHideCertifiedFinitePlacementDomainExhaustion()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            5, [new PlanarEdge(17, 0, 1)], [0, 1, 2, 3, 4],
            new Dictionary<int, int> { [0] = 0, [1] = 1, [2] = 2, [3] = 3, [4] = 4 });
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, 5).Select(node => OrganicBodyTemplateTests.Template(
            [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived,
            node == 0 ? [new OrganicIncidentPreference(17, 0, [OrganicTemplateSide.Any])] : [])).ToArray();
        GraphRect huge = new(-float.MaxValue / 2f, -float.MaxValue / 2f, float.MaxValue, float.MaxValue);

        OrganicPlacementException error = Refusal(
            OrganicBodyTemplateTests.SeedInput(bodies, embedding, [huge, huge, huge, huge, huge], []),
            "certified-family finite binary32 placement domain exhausted");

        Assert.Equal(["0", "1", "2", "3", "4"], error.BodyIds);
        Assert.Equal(["0", "1", "2", "3", "4"], error.NodeIds);
    }

    [Fact]
    public void DifferentOrientationFailuresUseGenericOutsideFamilyReason()
    {
        var embedding = OrganicPhysicalEmbedding.Build(
            2, [], [0, 1], new Dictionary<int, int> { [0] = 0, [1] = 0 });
        var body = OrganicBodyTemplateTests.Template(
            [0, 1], new Dictionary<int, GraphPoint> { [0] = default, [1] = new(2f, 0f) }) with
        {
            AllowedOrientations =
            [
                new OrganicTemplateOrientation(0, false),
                new OrganicTemplateOrientation(1, false),
            ],
        };
        GraphRect wide = new(-1.5f, -0.5f, 3f, 1f);
        PhysicalEmbeddingSeedInput input = OrganicBodyTemplateTests.SeedInput(
            [body], embedding, [wide, wide], [new OrganicPhysicalPrecedence(1, 0)]);

        OrganicPlacementException error = Refusal(input, "outside the finite exact line-avoidance event family");
        OrganicPlacementException reversed = Refusal(
            input with { Bodies = input.Bodies.Reverse().ToArray(), Precedence = input.Precedence.Reverse().ToArray() },
            "outside the finite exact line-avoidance event family");

        Assert.Equal(error.BodyIds, reversed.BodyIds);
        Assert.Equal(error.NodeIds, reversed.NodeIds);
        Assert.Equal(error.EdgeIds, reversed.EdgeIds);
    }

    [Fact]
    public void IndexedCandidatesGrowSubquadraticallyOnSparseFixturesAndAreReversalStable()
    {
        PhysicalEmbeddingSeedResult small = BuildSparseFixture(24, reverse: false);
        PhysicalEmbeddingSeedResult large = BuildSparseFixture(48, reverse: false);
        PhysicalEmbeddingSeedResult reversed = BuildSparseFixture(48, reverse: true);
        long smallCandidates = Counter(small, "IndexedCandidates");
        long largeCandidates = Counter(large, "IndexedCandidates");

        Assert.True(largeCandidates <= (3 * Math.Max(1, smallCandidates)) + 48,
            $"indexed candidates grew from {smallCandidates} to {largeCandidates}");
        Assert.True(largeCandidates < 48L * 48L / 4L);
        Assert.Equal(large.NodePositions, reversed.NodePositions);
        Assert.Equal(large.Counters, reversed.Counters);
        Assert.True(Counter(large, "ExactProbes") >= largeCandidates);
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

    private static PhysicalEmbeddingSeedResult BuildSparseFixture(int count, bool reverse)
    {
        PlanarEdge[] edges = Enumerable.Range(0, count / 2)
            .Select(index => new PlanarEdge(index, 2 * index, (2 * index) + 1)).ToArray();
        var membership = Enumerable.Range(0, count).ToDictionary(node => node, node => node);
        var original = OrganicPhysicalEmbedding.Build(
            count,
            reverse ? edges.Reverse().Select(edge => edge with { A = edge.B, B = edge.A }).ToArray() : edges,
            Enumerable.Range(0, count).ToArray(),
            reverse ? membership.Reverse().ToDictionary() : membership);
        var seed = Enumerable.Range(0, count).ToDictionary(
            node => node, node => new GraphPoint((node / 2) * 32f, (node % 2) * 4f));
        OrganicPhysicalEmbeddingResult embedding = original with
        {
            SeedPositions = OrganicBodyTemplateFactory.FreezeDictionary(seed),
        };
        OrganicBodyTemplate[] bodies = Enumerable.Range(0, count).Select(node => OrganicBodyTemplateTests.Template(
            [node], new Dictionary<int, GraphPoint>(), node, OrganicBodyKind.Lone,
            OrganicBodyTemplatePolicy.EmbeddingDerived)).ToArray();
        if (reverse)
            bodies = bodies.Reverse().ToArray();
        GraphRect[] rects = Enumerable.Repeat(OrganicBodyTemplateTests.Rect(), count).ToArray();
        return PhysicalEmbeddingSeedBuilder.Build(OrganicBodyTemplateTests.SeedInput(bodies, embedding, rects, []));
    }

    private static long Counter(PhysicalEmbeddingSeedResult result, string property)
    {
        PropertyInfo? member = result.Counters.GetType().GetProperty(property);
        Assert.NotNull(member);
        return Convert.ToInt64(member.GetValue(result.Counters), System.Globalization.CultureInfo.InvariantCulture);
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
        {
            Assert.False(Overlap(At(input.NodeClearance[first], positions[first]), At(input.NodeClearance[second], positions[second])));
            Assert.False(Overlap(At(input.NodeContent[first], positions[first]), At(input.NodeContent[second], positions[second])));
        }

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

        for (int first = 0; first < input.Embedding.AcceptedEdges.Count; first++)
        for (int second = first + 1; second < input.Embedding.AcceptedEdges.Count; second++)
        {
            PlanarEdge a = input.Embedding.AcceptedEdges[first];
            PlanarEdge b = input.Embedding.AcceptedEdges[second];
            bool shared = a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B;
            SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                Centre(At(input.NodeContent[a.A], positions[a.A])),
                Centre(At(input.NodeContent[a.B], positions[a.B])),
                Centre(At(input.NodeContent[b.A], positions[b.A])),
                Centre(At(input.NodeContent[b.B], positions[b.B])));
            Assert.Equal(shared ? SegmentIntersectionKind.SharedEndpoint : SegmentIntersectionKind.None, kind);
        }

        foreach (var face in input.Embedding.ProtectedFaces)
            Assert.Equal(
                Math.Sign(SignedArea(input, input.Embedding.SeedPositions, face)),
                Math.Sign(SignedArea(input, positions, face)));
        AssertRotation(input, positions);
    }

    private static void AssertRotation(PhysicalEmbeddingSeedInput input, IReadOnlyDictionary<int, GraphPoint> positions)
    {
        OrganicPhysicalEmbeddingResult embedding = input.Embedding;
        var byId = embedding.AcceptedEdges.ToDictionary(edge => edge.Id);
        foreach ((int node, IReadOnlyList<int> expected) in embedding.Rotation)
        {
            GraphPoint centre = Centre(At(input.NodeContent[node], positions[node]));
            int[] actual = expected.OrderBy(edgeId => edgeId, Comparer<int>.Create((first, second) =>
            {
                GraphPoint a = Centre(At(input.NodeContent[Other(byId[first], node)], positions[Other(byId[first], node)]));
                GraphPoint b = Centre(At(input.NodeContent[Other(byId[second], node)], positions[Other(byId[second], node)]));
                TestExactFloat ax = TestExactFloat.FromSingle(a.X) - TestExactFloat.FromSingle(centre.X);
                TestExactFloat ay = TestExactFloat.FromSingle(a.Y) - TestExactFloat.FromSingle(centre.Y);
                TestExactFloat bx = TestExactFloat.FromSingle(b.X) - TestExactFloat.FromSingle(centre.X);
                TestExactFloat by = TestExactFloat.FromSingle(b.Y) - TestExactFloat.FromSingle(centre.Y);
                int halfA = ay.Sign < 0 || (ay.Sign == 0 && ax.Sign >= 0) ? 0 : 1;
                int halfB = by.Sign < 0 || (by.Sign == 0 && bx.Sign >= 0) ? 0 : 1;
                int compare = halfA.CompareTo(halfB);
                if (compare != 0) return compare;
                int cross = ((ax * by) - (ay * bx)).Sign;
                return cross != 0 ? -cross : first.CompareTo(second);
            })).ToArray();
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
        {
            GraphPoint a = Centre(At(fixture.Input.NodeContent[edge.A], positions[edge.A]));
            GraphPoint b = Centre(At(fixture.Input.NodeContent[edge.B], positions[edge.B]));
            return Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        });
        double perturbation = positions.Sum(pair =>
            Math.Pow(pair.Value.X - fixture.Embedding.SeedPositions[pair.Key].X, 2)
            + Math.Pow(pair.Value.Y - fixture.Embedding.SeedPositions[pair.Key].Y, 2));
        return ((maxX - minX) * (maxY - minY), length, perturbation);
    }

    private static double SignedArea(
        PhysicalEmbeddingSeedInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<int> face)
    {
        double twice = 0;
        for (int i = 0; i < face.Count; i++)
        {
            GraphPoint a = Centre(At(input.NodeContent[face[i]], positions[face[i]]));
            GraphPoint b = Centre(At(input.NodeContent[face[(i + 1) % face.Count]], positions[face[(i + 1) % face.Count]]));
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

    private readonly record struct TestExactFloat(BigInteger Mantissa, int Exponent)
    {
        internal int Sign => Mantissa.Sign;

        internal static TestExactFloat FromSingle(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value);
            int sign = (bits & int.MinValue) == 0 ? 1 : -1;
            int encodedExponent = (bits >> 23) & 0xff;
            int fraction = bits & 0x7fffff;
            return encodedExponent == 0
                ? new(sign * new BigInteger(fraction), -149)
                : new(sign * new BigInteger((1 << 23) | fraction), encodedExponent - 150);
        }

        public static TestExactFloat operator -(TestExactFloat left, TestExactFloat right)
        {
            int exponent = Math.Min(left.Exponent, right.Exponent);
            return new(
                (left.Mantissa << (left.Exponent - exponent))
                    - (right.Mantissa << (right.Exponent - exponent)),
                exponent);
        }

        public static TestExactFloat operator *(TestExactFloat left, TestExactFloat right) =>
            new(left.Mantissa * right.Mantissa, left.Exponent + right.Exponent);
    }
}
