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

    [Fact]
    public void CompactIsBitDeterministicAndQuantizesEveryAcceptedPositionToOneSixteenth()
    {
        var input = Input();

        var first = OrganicBodyCompactor.Compact(input);
        var second = OrganicBodyCompactor.Compact(input);

        Assert.Equal(first.OrderBy(pair => pair.Key), second.OrderBy(pair => pair.Key));
        Assert.All(first.Values, point =>
        {
            Assert.Equal(MathF.Round(point.X * 16f), point.X * 16f);
            Assert.Equal(MathF.Round(point.Y * 16f), point.Y * 16f);
        });
    }

    [Fact]
    public void PreferredFlowMovesTheTargetToTheRightOfItsSource()
    {
        var bodies = new[]
        {
            new GraphRect(-20f, -10f, 40f, 20f),
            new GraphRect(-20f, -10f, 40f, 20f),
        };
        var seed = new Dictionary<int, GraphPoint>
        {
            [0] = new(0f, 0f),
            [1] = new(0f, 200f),
        };
        var input = new OrganicBodyPlacementInput(
            bodies,
            [new OrganicBodyEdge(0, 0, 1, [0], true)],
            seed,
            [],
            Gap,
            Math.Min(160, 24 + (4 * bodies.Length)));

        var result = OrganicBodyCompactor.Compact(input);

        Assert.True(result[1].X > result[0].X, $"preferred target {result[1]} is not right of source {result[0]}");
    }

    private static OrganicBodyPlacementInput Input() => new(
        Enumerable.Repeat(new GraphRect(-20f, -12f, 40f, 24f), 4).ToArray(),
        K4Edges,
        K4Seed,
        K4Faces,
        Gap,
        Math.Min(160, 24 + (4 * 4)));

    private static float EdgeLength(IReadOnlyDictionary<int, GraphPoint> positions) =>
        K4Edges.Sum(edge =>
        {
            var a = positions[edge.SourceBody];
            var b = positions[edge.TargetBody];
            return MathF.Sqrt(((b.X - a.X) * (b.X - a.X)) + ((b.Y - a.Y) * (b.Y - a.Y)));
        });

    private static void AssertBodyGaps(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<GraphRect> bodies,
        float gap)
    {
        for (int first = 0; first < bodies.Count; first++)
        {
            for (int second = first + 1; second < bodies.Count; second++)
            {
                var a = At(bodies[first], positions[first]);
                var b = At(bodies[second], positions[second]);
                bool separated = a.Right + gap <= b.X + GraphGeometry.Epsilon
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
        float gap)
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
                        Inflate(At(bodies[body], positions[body]), gap)),
                    $"edge {edge.Id} hits nonincident body {body}");
            }
        }
    }

    private static void AssertNoEdgeCrossings(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<OrganicBodyEdge> edges)
    {
        for (int first = 0; first < edges.Count; first++)
        {
            for (int second = first + 1; second < edges.Count; second++)
            {
                var a = edges[first];
                var b = edges[second];
                bool incident = a.SourceBody == b.SourceBody || a.SourceBody == b.TargetBody
                    || a.TargetBody == b.SourceBody || a.TargetBody == b.TargetBody;
                SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                    positions[a.SourceBody],
                    positions[a.TargetBody],
                    positions[b.SourceBody],
                    positions[b.TargetBody]);
                Assert.True(
                    incident ? kind == SegmentIntersectionKind.SharedEndpoint : kind == SegmentIntersectionKind.None,
                    $"edges {a.Id} and {b.Id} have {kind}");
            }
        }
    }

    private static void AssertFaceSignsMatch(
        IReadOnlyDictionary<int, GraphPoint> seed,
        IReadOnlyDictionary<int, GraphPoint> result,
        IReadOnlyList<IReadOnlyList<int>> faces)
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
}
