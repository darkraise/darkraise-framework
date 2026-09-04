namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

public class OrganicBodyCompactorTests
{
    private const float Gap = 16f;

    private static readonly IReadOnlyList<OrganicBodyEdge> K4Edges =
    [
        new(0, 0, 1, [0], true),
        new(1, 1, 2, [1], false),
        new(2, 2, 0, [2], false),
        new(3, 0, 3, [3], false),
        new(4, 1, 3, [4], false),
        new(5, 2, 3, [5], false),
    ];

    private static readonly IReadOnlyDictionary<int, GraphPoint> K4Seed = new Dictionary<int, GraphPoint>
    {
        [0] = new(0f, 0f),
        [1] = new(640f, 0f),
        [2] = new(320f, 640f),
        [3] = new(320f, 192f),
    };

    private static readonly IReadOnlyList<IReadOnlyList<int>> K4Faces =
    [
        new[] { 0, 1, 3 },
        new[] { 1, 2, 3 },
        new[] { 2, 0, 3 },
        new[] { 0, 2, 1 },
    ];

    private static readonly IReadOnlyDictionary<int, IReadOnlyList<int>> K4Rotation = new Dictionary<int, IReadOnlyList<int>>
    {
        [0] = new[] { 0, 3, 2 },
        [1] = new[] { 1, 4, 0 },
        [2] = new[] { 2, 5, 1 },
        [3] = new[] { 5, 3, 4 },
    };

    [Fact]
    public void CompactShortensPlanarK4WithoutChangingItsEmbeddingOrClearance()
    {
        var input = Input();
        float before = EdgeLength(input.Seed);

        var result = OrganicBodyCompactor.Compact(input);

        Assert.True(EdgeLength(result) < before, $"edge length did not shrink from {before}");
        AssertBodyGaps(result, input.Bodies, Gap);
        AssertNoBodyEdgeHits(result, input.Bodies, input.Edges, Gap);
        AssertNoEdgeCrossings(result, input.Edges);
        AssertFaceSignsMatch(input.Seed, result, input.ProtectedFaces);
    }

    /// <summary>
    /// The body mix of begin.svr's largest island: two wide cascades, two fans, a big ring and a
    /// crowd of small residual bodies. The unit grid seed must be scaled about a thousandfold
    /// before the widest pair clears, and every small body inherits that spacing; the compactor
    /// has to be able to take the drawing back to the scale of the bodies themselves. Six times
    /// their summed area is generous for a placement of this shape; the doubled seed sits near a
    /// hundred times it.
    /// </summary>
    [Fact]
    public void CompactClosesAMixedSizeIslandToItsBodiesScale()
    {
        (float W, float H)[] sizes =
        [
            (1005f, 108f),
            (1450f, 108f),
            (676f, 251f),
            (188f, 38f),
            (104f, 31f),
            (112f, 33f),
            (104f, 31f),
            (106f, 31f),
            (667f, 549f),
            (153f, 38f),
            (1133f, 1052f),
            (119f, 31f),
        ];
        var bodies = sizes.Select(size => new GraphRect(-size.W / 2f, -size.H / 2f, size.W, size.H)).ToArray();
        (int Source, int Target)[] links =
        [
            (0, 9),
            (0, 10),
            (1, 9),
            (2, 8),
            (3, 2),
            (4, 3),
            (4, 5),
            (6, 3),
            (6, 5),
            (7, 3),
            (7, 5),
            (9, 8),
            (11, 3),
            (11, 5),
        ];
        var planar = links.Select((link, id) => new PlanarEdge(id, link.Source, link.Target, 2, id)).ToArray();
        var embedding = PlanarEmbedding.Compute(bodies.Length, planar);
        Assert.Equal(links.Length, embedding.AcceptedEdges.Count);
        var seed = PlanarGridSeed.Place(
            bodies.Length,
            embedding.AcceptedEdges,
            embedding.Rotation,
            Enumerable.Range(0, bodies.Length).ToArray()
        );
        var edges = links.Select((link, id) => new OrganicBodyEdge(id, link.Source, link.Target, [id], false)).ToArray();
        var input = new OrganicBodyPlacementInput(
            bodies,
            edges,
            seed.Positions,
            seed.ProtectedFaces,
            embedding.Rotation,
            8f,
            Math.Min(160, 24 + (4 * bodies.Length))
        );

        var result = OrganicBodyCompactor.Compact(input);

        AssertBodyGaps(result, bodies, 8f);
        AssertNoBodyEdgeHits(result, bodies, edges, 8f);
        AssertNoEdgeCrossings(result, edges);
        float left = result.Min(pair => pair.Value.X + bodies[pair.Key].X);
        float right = result.Max(pair => pair.Value.X + bodies[pair.Key].Right);
        float top = result.Min(pair => pair.Value.Y + bodies[pair.Key].Y);
        float bottom = result.Max(pair => pair.Value.Y + bodies[pair.Key].Bottom);
        double span = (double)(right - left) * (bottom - top);
        double area = sizes.Sum(size => (double)size.W * size.H);
        Assert.True(span <= 6d * area, $"island spans {right - left:0}x{bottom - top:0} = {span / area:0.0}x its bodies' area");
    }

    [Fact]
    public void CompactIsBitDeterministicAndQuantizesEveryAcceptedPositionToOneSixteenth()
    {
        var input = Input();

        var first = OrganicBodyCompactor.Compact(input);
        var second = OrganicBodyCompactor.Compact(input);

        Assert.Equal(first.OrderBy(pair => pair.Key), second.OrderBy(pair => pair.Key));
        Assert.All(
            first.Values,
            point =>
            {
                Assert.Equal(MathF.Round(point.X * 16f), point.X * 16f);
                Assert.Equal(MathF.Round(point.Y * 16f), point.Y * 16f);
            }
        );
    }

    [Fact]
    public void PreferredFlowMovesTheTargetToTheRightOfItsSource()
    {
        var bodies = new[] { new GraphRect(-20f, -10f, 40f, 20f), new GraphRect(-20f, -10f, 40f, 20f) };
        var seed = new Dictionary<int, GraphPoint> { [0] = new(0f, 0f), [1] = new(0f, 200f) };
        var input = new OrganicBodyPlacementInput(
            bodies,
            [new OrganicBodyEdge(0, 0, 1, [0], true)],
            seed,
            [],
            new Dictionary<int, IReadOnlyList<int>> { [0] = new[] { 0 }, [1] = new[] { 0 } },
            Gap,
            Math.Min(160, 24 + (4 * bodies.Length))
        );

        var result = OrganicBodyCompactor.Compact(input);

        Assert.True(result[1].X > result[0].X, $"preferred target {result[1]} is not right of source {result[0]}");
    }

    [Fact]
    public void LargeValidationUsesOnlyNearLocalExactCandidatesDeterministically()
    {
        const int count = 256;
        var bodies = Enumerable.Repeat(new GraphRect(-4f, -4f, 8f, 8f), count).ToArray();
        var positions = Enumerable.Range(0, count).ToDictionary(body => body, body => new GraphPoint(body * 32f, 0f));
        var edges = Enumerable
            .Range(0, count - 1)
            .Select(edge => new OrganicBodyEdge(edge, edge, edge + 1, [edge], false))
            .ToArray();
        var input = new OrganicBodyPlacementInput(bodies, edges, positions, [], new Dictionary<int, IReadOnlyList<int>>(), 4f, 0);

        var first = OrganicBodyCompactor.ValidateGeometry(input, positions);
        var second = OrganicBodyCompactor.ValidateGeometry(input, positions);

        Assert.True(first.IsValid, first.Failure);
        Assert.Equal(first, second);
        Assert.True(first.BodyPairCandidates < count * 4, $"body pairs: {first.BodyPairCandidates}");
        Assert.True(first.BodyEdgeCandidates < count * 4, $"body/edge pairs: {first.BodyEdgeCandidates}");
        Assert.True(first.EdgePairCandidates < count * 4, $"edge pairs: {first.EdgePairCandidates}");
    }

    [Fact]
    public void LargeValidationFindsEpsilonCloseCollinearEdgePairAcrossCoordinateBoundary()
    {
        const int count = 40;
        var bodies = Enumerable.Repeat(new GraphRect(0f, 0f, 0f, 0f), count).ToArray();
        var positions = Enumerable
            .Range(0, count)
            .ToDictionary(body => body, body => new GraphPoint(body * 20f, 1000f + (body * 20f)));
        positions[0] = new GraphPoint(-10f, 0f);
        positions[1] = new GraphPoint(-0.00005f, 0f);
        positions[2] = new GraphPoint(+0.00005f, 0f);
        positions[3] = new GraphPoint(10f, 0f);
        var edges = new[] { new OrganicBodyEdge(10, 0, 1, [0], false), new OrganicBodyEdge(11, 2, 3, [1], false) };
        var input = new OrganicBodyPlacementInput(bodies, edges, positions, [], new Dictionary<int, IReadOnlyList<int>>(), 0f, 0);

        var result = OrganicBodyCompactor.ValidateGeometry(input, positions);

        Assert.False(result.IsValid);
        Assert.Equal("edge 10 and body 2", result.Failure);
        Assert.True(result.EdgePairCandidates >= 1, "epsilon-close edge pair was not emitted");
    }

    [Fact]
    public void LargeValidationFindsEpsilonCloseBodyEdgeAcrossCoordinateBoundary()
    {
        const int count = 40;
        var bodies = Enumerable.Repeat(new GraphRect(0f, 0f, 0f, 0f), count).ToArray();
        bodies[2] = new GraphRect(-2f, -1f, 1.99995f, 2f);
        var positions = Enumerable
            .Range(0, count)
            .ToDictionary(body => body, body => new GraphPoint(body * 20f, 1000f + (body * 20f)));
        positions[0] = new GraphPoint(+0.00005f, 0f);
        positions[1] = new GraphPoint(10f, 0f);
        positions[2] = new GraphPoint(0f, 0f);
        var edges = new[] { new OrganicBodyEdge(10, 0, 1, [0], false) };
        var input = new OrganicBodyPlacementInput(bodies, edges, positions, [], new Dictionary<int, IReadOnlyList<int>>(), 0f, 0);

        var result = OrganicBodyCompactor.ValidateGeometry(input, positions);

        Assert.False(result.IsValid);
        Assert.Equal("edge 10 and body 2", result.Failure);
        Assert.True(result.BodyEdgeCandidates >= 1, "epsilon-close body/edge pair was not emitted");
    }

    [Fact]
    public void LargeValidationFindsLongSegmentSlabToleranceBodyEdgeCandidate()
    {
        const int count = 40;
        var bodies = Enumerable.Repeat(new GraphRect(0f, 0f, 0f, 0f), count).ToArray();
        bodies[2] = new GraphRect(100001000f, -1f, 10f, 2f);
        var positions = Enumerable
            .Range(0, count)
            .ToDictionary(body => body, body => new GraphPoint(body * 20f, 1000f + (body * 20f)));
        positions[0] = new GraphPoint(0f, 0f);
        positions[1] = new GraphPoint(1e8f, 0f);
        positions[2] = default;
        var edges = new[] { new OrganicBodyEdge(10, 0, 1, [0], false) };
        var input = new OrganicBodyPlacementInput(bodies, edges, positions, [], new Dictionary<int, IReadOnlyList<int>>(), 0f, 0);

        Assert.True(GraphGeometry.SegmentIntersectsRect(positions[0], positions[1], bodies[2]));

        var result = OrganicBodyCompactor.ValidateGeometry(input, positions);

        Assert.False(result.IsValid);
        Assert.Equal("edge 10 and body 2", result.Failure);
        Assert.True(result.BodyEdgeCandidates > 0, "long-segment slab-tolerance pair was not emitted");
    }

    [Fact]
    public void ExhaustiveAndIndexedValidationAllowTinyFarParallelSegments()
    {
        static (OrganicBodyPlacementInput Input, IReadOnlyDictionary<int, GraphPoint> Positions) Fixture(int count)
        {
            var bodies = Enumerable.Repeat(new GraphRect(0f, 0f, 0f, 0f), count).ToArray();
            var positions = Enumerable
                .Range(0, count)
                .ToDictionary(body => body, body => new GraphPoint(1000f + (body * 20f), 1000f + (body * 20f)));
            positions[0] = new GraphPoint(0f, 0f);
            positions[1] = new GraphPoint(0f, 1e-6f);
            positions[2] = new GraphPoint(100f, 0f);
            positions[3] = new GraphPoint(100f, 1e-6f);
            var edges = new[] { new OrganicBodyEdge(10, 0, 1, [0], false), new OrganicBodyEdge(11, 2, 3, [1], false) };
            return (
                new OrganicBodyPlacementInput(bodies, edges, positions, [], new Dictionary<int, IReadOnlyList<int>>(), 0f, 0),
                positions
            );
        }

        var small = Fixture(4);
        var large = Fixture(40);

        var exhaustive = OrganicBodyCompactor.ValidateGeometry(small.Input, small.Positions);
        var indexed = OrganicBodyCompactor.ValidateGeometry(large.Input, large.Positions);

        Assert.True(exhaustive.IsValid, exhaustive.Failure);
        Assert.True(indexed.IsValid, indexed.Failure);
        Assert.Equal(exhaustive.IsValid, indexed.IsValid);
    }

    [Fact]
    public void ValidationIsStableWhenAnEpsilonDegenerateEdgeIsReversed()
    {
        GraphPoint[] points =
        [
            new(86900.3203125f, 341.6966247558594f),
            new(86900.3203125f, 341.6965637207031f),
            new(86900.3203125f, 341.6965026855469f),
            new(86757.1328125f, 294.7254638671875f),
        ];
        var positions = Enumerable.Range(0, points.Length).ToDictionary(index => index, index => points[index]);
        // Keep the synthetic bodies away from their edge endpoints so this fixture isolates the
        // edge/edge classification rather than the independent segment/rectangle predicate.
        var bodies = Enumerable.Repeat(new GraphRect(1000f, 1000f, 0f, 0f), points.Length).ToArray();
        OrganicBodyPlacementInput Input(bool reverse) =>
            new(
                bodies,
                [
                    new OrganicBodyEdge(10, reverse ? 1 : 0, reverse ? 0 : 1, [0], false),
                    new OrganicBodyEdge(11, 2, 3, [1], false),
                ],
                positions,
                [],
                new Dictionary<int, IReadOnlyList<int>>(),
                0f,
                0
            );

        var forward = OrganicBodyCompactor.ValidateGeometry(Input(false), positions);
        var reversed = OrganicBodyCompactor.ValidateGeometry(Input(true), positions);

        Assert.Equal(forward.IsValid, reversed.IsValid);
        Assert.Equal(forward.Failure, reversed.Failure);
    }

    [Fact]
    public void SeededIndexedValidationMatchesExhaustiveAcrossEdgeReversals()
    {
        var random = new Random(0x1D3E7);
        for (int iteration = 0; iteration < 512; iteration++)
        {
            float scale =
                iteration
                % 4 switch
                {
                    0 => 0.00001f,
                    1 => 0.01f,
                    2 => 10f,
                    _ => 1e7f,
                };
            GraphPoint Next() => new(random.Next(-32, 33) * scale, random.Next(-32, 33) * scale);
            GraphPoint[] points = [Next(), Next(), Next(), Next()];

            for (int reversal = 0; reversal < 4; reversal++)
            {
                OrganicBodyValidationDiagnostics Validate(int bodyCount)
                {
                    var bodies = Enumerable.Repeat(new GraphRect(1000f, 1000f, 0f, 0f), bodyCount).ToArray();
                    var positions = Enumerable
                        .Range(0, bodyCount)
                        .ToDictionary(
                            body => body,
                            body => body < 4 ? points[body] : new GraphPoint(1e9f + (body * 10000f), 1e9f + (body * 20000f))
                        );
                    int firstSource = (reversal & 1) == 0 ? 0 : 1;
                    int firstTarget = (reversal & 1) == 0 ? 1 : 0;
                    int secondSource = (reversal & 2) == 0 ? 2 : 3;
                    int secondTarget = (reversal & 2) == 0 ? 3 : 2;
                    var input = new OrganicBodyPlacementInput(
                        bodies,
                        [
                            new OrganicBodyEdge(10, firstSource, firstTarget, [0], false),
                            new OrganicBodyEdge(11, secondSource, secondTarget, [1], false),
                        ],
                        positions,
                        [],
                        new Dictionary<int, IReadOnlyList<int>>(),
                        0f,
                        0
                    );
                    return OrganicBodyCompactor.ValidateGeometry(input, positions);
                }

                var exhaustive = Validate(4);
                var indexed = Validate(40);
                Assert.True(
                    exhaustive.IsValid == indexed.IsValid,
                    $"iteration {iteration}, reversal {reversal}: exhaustive={exhaustive.Failure}, indexed={indexed.Failure}"
                );
                Assert.Equal(exhaustive.Failure, indexed.Failure);
            }
        }
    }

    [Fact]
    public void HighDynamicEdgeReversalMatchesAcrossExhaustiveAndIndexedValidation()
    {
        GraphPoint[] points =
        [
            new(-4.658645e19f, -2.2188678e18f),
            new(1.3382001e-17f, 8.893825e-07f),
            new(-0.0013328197f, -1.1773816f),
            new(3.4596663e-08f, -1.996148e19f),
        ];

        OrganicBodyValidationDiagnostics Validate(int bodyCount, int reversal)
        {
            var positions = Enumerable
                .Range(0, bodyCount)
                .ToDictionary(
                    body => body,
                    body => body < 4 ? points[body] : new GraphPoint(1e25f + (body * 1e20f), 2e25f + (body * 1e20f))
                );
            var bodies = Enumerable
                .Range(0, bodyCount)
                .Select(body => new GraphRect(1e30f + (body * 1e25f), 2e30f + (body * 2e25f), 0f, 0f))
                .ToArray();
            int firstSource = (reversal & 1) == 0 ? 0 : 1;
            int firstTarget = (reversal & 1) == 0 ? 1 : 0;
            int secondSource = (reversal & 2) == 0 ? 2 : 3;
            int secondTarget = (reversal & 2) == 0 ? 3 : 2;
            var input = new OrganicBodyPlacementInput(
                bodies,
                [
                    new OrganicBodyEdge(10, firstSource, firstTarget, [0], false),
                    new OrganicBodyEdge(11, secondSource, secondTarget, [1], false),
                ],
                positions,
                [],
                new Dictionary<int, IReadOnlyList<int>>(),
                0f,
                0
            );
            return OrganicBodyCompactor.ValidateGeometry(input, positions);
        }

        var baseline = Validate(4, 0);
        for (int reversal = 0; reversal < 4; reversal++)
        {
            var exhaustive = Validate(4, reversal);
            var indexed = Validate(40, reversal);
            Assert.Equal(baseline.IsValid, exhaustive.IsValid);
            Assert.Equal(baseline.Failure, exhaustive.Failure);
            Assert.Equal(exhaustive.IsValid, indexed.IsValid);
            Assert.Equal(exhaustive.Failure, indexed.Failure);
        }
    }

    [Fact]
    public void LargeValidationKeepsHugeHorizontalEdgeWorkAxisLocal()
    {
        const int edgeCount = 64;
        const int bodyCount = edgeCount * 2;
        var bodies = Enumerable.Repeat(new GraphRect(0f, 0f, 0f, 0f), bodyCount).ToArray();
        var positions = new Dictionary<int, GraphPoint>(bodyCount);
        var edges = new OrganicBodyEdge[edgeCount];
        for (int edge = 0; edge < edgeCount; edge++)
        {
            float y = edge * 1e10f;
            positions[edge * 2] = new GraphPoint(-1e20f, y);
            positions[(edge * 2) + 1] = new GraphPoint(+1e20f, y);
            edges[edge] = new OrganicBodyEdge(edge, edge * 2, (edge * 2) + 1, [edge], false);
        }
        var input = new OrganicBodyPlacementInput(bodies, edges, positions, [], new Dictionary<int, IReadOnlyList<int>>(), 0f, 0);

        var result = OrganicBodyCompactor.ValidateGeometry(input, positions);

        Assert.True(result.IsValid, result.Failure);
        Assert.Equal(0, result.BodyEdgeCandidates);
        Assert.Equal(0, result.EdgePairCandidates);
        Assert.True(result.BodyEdgeBoundsTests < edgeCount * 64, $"body/edge bounds tests: {result.BodyEdgeBoundsTests}");
        Assert.True(result.EdgePairBoundsTests < edgeCount * 32, $"edge-pair bounds tests: {result.EdgePairBoundsTests}");
    }

    [Fact]
    public void LargeValidationWorkTracksBoundsCandidatesInsteadOfCoordinateSpan()
    {
        const int count = 128;
        var bodies = Enumerable.Repeat(new GraphRect(-5e7f, -5e7f, 1e8f, 1e8f), count).ToArray();
        var positions = Enumerable
            .Range(0, count)
            .ToDictionary(body => body, body => new GraphPoint(-5e19f + (body * 8e17f), 1e15f + (body * 2e12f)));
        positions[0] = new GraphPoint(-1e20f, 0f);
        positions[1] = new GraphPoint(+1e20f, 0f);
        var edges = new[] { new OrganicBodyEdge(0, 0, 1, [0], false) };
        var input = new OrganicBodyPlacementInput(bodies, edges, positions, [], new Dictionary<int, IReadOnlyList<int>>(), 0f, 0);

        var result = OrganicBodyCompactor.ValidateGeometry(input, positions);

        Assert.True(result.IsValid, result.Failure);
        Assert.Equal(0, result.BodyPairCandidates);
        Assert.Equal(0, result.BodyEdgeCandidates);
        Assert.Equal(0, result.EdgePairCandidates);
        Assert.True(result.BodyPairBoundsTests < count * 32, $"body bounds tests: {result.BodyPairBoundsTests}");
        Assert.True(result.BodyEdgeBoundsTests < count * 32, $"body/edge bounds tests: {result.BodyEdgeBoundsTests}");
        Assert.True(result.EdgePairBoundsTests < count * 32, $"edge bounds tests: {result.EdgePairBoundsTests}");
    }

    [Fact]
    public void ArticulationWedgeReversalIsRejectedSolelyByProtectedRotation()
    {
        var bodies = Enumerable.Repeat(new GraphRect(-4f, -4f, 8f, 8f), 5).ToArray();
        var edges = new[]
        {
            new OrganicBodyEdge(0, 0, 1, [0], false),
            new OrganicBodyEdge(1, 0, 2, [1], false),
            new OrganicBodyEdge(2, 0, 3, [2], false),
            new OrganicBodyEdge(3, 3, 4, [3], false),
        };
        var seed = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f),
            [1] = new(80f, 0f),
            [2] = new(0f, 80f),
            [3] = new(-80f, 0f),
            [4] = new(-160f, 0f),
        };
        var rotation = new Dictionary<int, IReadOnlyList<int>>
        {
            [0] = new[] { 0, 1, 2 },
            [1] = new[] { 0 },
            [2] = new[] { 1 },
            [3] = new[] { 2, 3 },
            [4] = new[] { 3 },
        };
        var input = new OrganicBodyPlacementInput(bodies, edges, seed, [], rotation, 4f, 0);
        var reversed = seed.ToDictionary(pair => pair.Key, pair => pair.Value);
        (reversed[1], reversed[2]) = (reversed[2], reversed[1]);

        var baseline = OrganicBodyCompactor.ValidateGeometry(input, seed);
        var mutation = OrganicBodyCompactor.ValidateGeometry(input, reversed);
        var withoutRotation = OrganicBodyCompactor.ValidateGeometry(
            input with
            {
                Rotation = new Dictionary<int, IReadOnlyList<int>>(),
            },
            reversed
        );

        Assert.True(baseline.IsValid, baseline.Failure);
        Assert.True(withoutRotation.IsValid, withoutRotation.Failure);
        Assert.False(mutation.IsValid);
        Assert.Equal("rotation at body 0", mutation.Failure);
    }

    [Fact]
    public void FiniteSeedThatOverflowsQuantizationFailsDeterministically()
    {
        var input = new OrganicBodyPlacementInput(
            [new GraphRect(-4f, -4f, 8f, 8f)],
            [],
            new Dictionary<int, GraphPoint> { [0] = new(float.MaxValue / 2f, float.MaxValue / 2f) },
            [],
            new Dictionary<int, IReadOnlyList<int>>(),
            4f,
            1
        );

        var first = Assert.Throws<InvalidOperationException>(() => OrganicBodyCompactor.Compact(input));
        var second = Assert.Throws<InvalidOperationException>(() => OrganicBodyCompactor.Compact(input));

        Assert.Equal(first.Message, second.Message);
        Assert.Contains("finite", first.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static OrganicBodyPlacementInput Input() =>
        new(
            Enumerable.Repeat(new GraphRect(-20f, -12f, 40f, 24f), 4).ToArray(),
            K4Edges,
            K4Seed,
            K4Faces,
            K4Rotation,
            Gap,
            Math.Min(160, 24 + (4 * 4))
        );

    private static float EdgeLength(IReadOnlyDictionary<int, GraphPoint> positions) =>
        K4Edges.Sum(edge =>
        {
            var a = positions[edge.SourceBody];
            var b = positions[edge.TargetBody];
            return MathF.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
        });

    private static void AssertBodyGaps(IReadOnlyDictionary<int, GraphPoint> positions, IReadOnlyList<GraphRect> bodies, float gap)
    {
        for (int first = 0; first < bodies.Count; first++)
        {
            for (int second = first + 1; second < bodies.Count; second++)
            {
                var a = At(bodies[first], positions[first]);
                var b = At(bodies[second], positions[second]);
                bool separated =
                    a.Right + gap <= b.X + GraphGeometry.Epsilon
                    || b.Right + gap <= a.X + GraphGeometry.Epsilon
                    || a.Bottom + gap <= b.Y + GraphGeometry.Epsilon
                    || b.Bottom + gap <= a.Y + GraphGeometry.Epsilon;
                Assert.True(separated, $"body {first} at {a} is within {gap} of body {second} at {b}");
            }
        }
    }

    private static void AssertNoBodyEdgeHits(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<GraphRect> bodies,
        IReadOnlyList<OrganicBodyEdge> edges,
        float gap
    )
    {
        foreach (var edge in edges)
        {
            foreach (int body in Enumerable.Range(0, bodies.Count))
            {
                if (body == edge.SourceBody || body == edge.TargetBody)
                    continue;
                Assert.False(
                    GraphGeometry.SegmentIntersectsRect(
                        positions[edge.SourceBody],
                        positions[edge.TargetBody],
                        Inflate(At(bodies[body], positions[body]), gap)
                    ),
                    $"edge {edge.Id} hits nonincident body {body}"
                );
            }
        }
    }

    private static void AssertNoEdgeCrossings(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<OrganicBodyEdge> edges
    )
    {
        for (int first = 0; first < edges.Count; first++)
        {
            for (int second = first + 1; second < edges.Count; second++)
            {
                var a = edges[first];
                var b = edges[second];
                bool incident =
                    a.SourceBody == b.SourceBody
                    || a.SourceBody == b.TargetBody
                    || a.TargetBody == b.SourceBody
                    || a.TargetBody == b.TargetBody;
                SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                    positions[a.SourceBody],
                    positions[a.TargetBody],
                    positions[b.SourceBody],
                    positions[b.TargetBody]
                );
                Assert.True(
                    incident ? kind == SegmentIntersectionKind.SharedEndpoint : kind == SegmentIntersectionKind.None,
                    $"edges {a.Id} and {b.Id} have {kind}"
                );
            }
        }
    }

    private static void AssertFaceSignsMatch(
        IReadOnlyDictionary<int, GraphPoint> seed,
        IReadOnlyDictionary<int, GraphPoint> result,
        IReadOnlyList<IReadOnlyList<int>> faces
    )
    {
        foreach (var face in faces)
            Assert.Equal(MathF.Sign(SignedArea(seed, face)), MathF.Sign(SignedArea(result, face)));
    }

    private static float SignedArea(IReadOnlyDictionary<int, GraphPoint> positions, IReadOnlyList<int> face)
    {
        float area = 0f;
        for (int i = 0; i < face.Count; i++)
        {
            var a = positions[face[i]];
            var b = positions[face[(i + 1) % face.Count]];
            area += (a.X * b.Y) - (a.Y * b.X);
        }

        return area;
    }

    private static GraphRect At(GraphRect body, GraphPoint position) =>
        new(position.X + body.X, position.Y + body.Y, body.Width, body.Height);

    private static GraphRect Inflate(GraphRect rect, float amount) =>
        new(rect.X - amount, rect.Y - amount, rect.Width + (2f * amount), rect.Height + (2f * amount));

    [Fact]
    public void ValidationNamesTheBodiesAFaultInvolvesSoAMoveCanRepairIt()
    {
        // A failure string is enough to refuse on but not to act on. Repairing a fault locally,
        // rather than scaling the whole drawing until it goes away, needs the offenders themselves.
        GraphRect[] bodies = [new(-50f, -20f, 100f, 40f), new(-50f, -20f, 100f, 40f), new(-10f, -10f, 20f, 20f)];
        var overlapping = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f),
            [1] = new(30f, 0f),
            [2] = new(0f, 400f),
        };
        var input = new OrganicBodyPlacementInput(bodies, [], overlapping, [], new Dictionary<int, IReadOnlyList<int>>(), 4f, 0);

        var pair = OrganicBodyCompactor.ValidateGeometry(input, overlapping);

        Assert.False(pair.IsValid);
        Assert.Equal(OrganicBodyFaultKind.BodyPair, pair.Fault.Kind);
        Assert.Equal(0, pair.Fault.Body);
        Assert.Equal(1, pair.Fault.Other);

        // An edge that runs through a third body names that body and the edge it is blocking.
        var blocked = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f),
            [1] = new(600f, 0f),
            [2] = new(300f, 0f),
        };
        var blocking = new OrganicBodyPlacementInput(
            bodies,
            [new OrganicBodyEdge(7, 0, 1, [0], true)],
            blocked,
            [],
            new Dictionary<int, IReadOnlyList<int>>(),
            4f,
            0
        );

        var edge = OrganicBodyCompactor.ValidateGeometry(blocking, blocked);

        Assert.False(edge.IsValid);
        Assert.Equal(OrganicBodyFaultKind.BodyEdge, edge.Fault.Kind);
        Assert.Equal(2, edge.Fault.Body);
        Assert.Equal(0, edge.Fault.Other);

        // A clean map leaves no fault to act on.
        var clear = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f),
            [1] = new(0f, 200f),
            [2] = new(0f, 400f),
        };
        Assert.Equal(
            OrganicBodyFaultKind.None,
            OrganicBodyCompactor
                .ValidateGeometry(
                    new OrganicBodyPlacementInput(bodies, [], clear, [], new Dictionary<int, IReadOnlyList<int>>(), 4f, 0),
                    clear
                )
                .Fault.Kind
        );
    }

    [Fact]
    public void CompactIsDeterministicWithTheBodyIndex()
    {
        var first = OrganicBodyCompactor.Compact(Input());
        var second = OrganicBodyCompactor.Compact(Input());
        Assert.Equal(first.OrderBy(pair => pair.Key), second.OrderBy(pair => pair.Key));
    }

    [Fact]
    public void AMutualPairKeepsItsSeedDirection()
    {
        // The embedding merges (A,B) and (B,A) into one representative, so mutuality can only
        // reach the compactor through the decomposer's directed pairs. Body 1 is seeded
        // north-west of body 0 — a direction the hooked-wedge rest abandons for east/south; a
        // mutual pair must keep it.
        var bodies = new GraphRect[] { new(0f, 0f, 40f, 20f), new(0f, 0f, 40f, 20f) };
        var edges = new[] { new OrganicBodyEdge(0, 0, 1, [0], false) };
        var seed = new Dictionary<int, GraphPoint> { [0] = new(0f, 0f), [1] = new(-160f, -120f) };
        var rotation = new Dictionary<int, IReadOnlyList<int>> { [0] = new[] { 0 }, [1] = new[] { 0 } };
        var input = new OrganicBodyPlacementInput(bodies, edges, seed, [], rotation, 8f, 40)
        {
            DirectedBodyPairs = new HashSet<(int Source, int Target)> { (0, 1), (1, 0) },
        };

        var placed = OrganicBodyCompactor.Compact(input);

        Assert.True(placed[1].X < placed[0].X, $"body 1 drifted east: {placed[1].X} vs {placed[0].X}");
        Assert.True(placed[1].Y < placed[0].Y, $"body 1 drifted south: {placed[1].Y} vs {placed[0].Y}");
    }
}
