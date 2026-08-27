namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal sealed record OrganicBodyPlacementInput(
    IReadOnlyList<GraphRect> Bodies,
    IReadOnlyList<OrganicBodyEdge> Edges,
    IReadOnlyDictionary<int, GraphPoint> Seed,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    IReadOnlyDictionary<int, IReadOnlyList<int>> Rotation,
    float NodeGap,
    int Iterations);

internal sealed record OrganicBodyValidationDiagnostics(
    bool IsValid,
    string Failure,
    int BodyPairCandidates,
    int BodyEdgeCandidates,
    int EdgePairCandidates);

/// <summary>
/// Shortens quotient edges without leaving the straight-line embedding supplied by the planar
/// seed. Every quantized proposal is projected through the exact graph predicates before it is
/// committed; rejected proposals never mutate the accepted position map.
/// </summary>
internal static class OrganicBodyCompactor
{
    private const float Quantum = 1f / 16f;
    private const int ProjectionRetries = 8;
    private const int SeedScaleRetries = 24;
    private const int IndexedValidationCutoff = 32;

    public static IReadOnlyDictionary<int, GraphPoint> Compact(OrganicBodyPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ValidateInput(input);
        int count = input.Bodies.Count;
        if (count == 0)
            return new StableDictionary([]);

        var seed = Enumerable.Range(0, count)
            .ToDictionary(body => body, body => Quantize(input.Seed[body]));
        var accepted = PrepareValidSeed(input, seed);
        int iterations = Math.Min(input.Iterations, Math.Min(160, 24 + (4 * count)));

        for (int iteration = 0; iteration < iterations; iteration++)
        {
            var force = Forces(input, accepted);
            float cooling = MathF.Max(Quantum, MathF.Min(8f, MathF.Max(1f, input.NodeGap / 2f))
                * (1f - ((float)iteration / iterations)));
            float projectionScale = 1f;
            for (int retry = 0; retry < ProjectionRetries; retry++)
            {
                var projected = new Dictionary<int, GraphPoint>(count);
                bool moved = false;
                for (int body = 0; body < count; body++)
                {
                    float dx = force[body].X;
                    float dy = force[body].Y;
                    float length = Length(dx, dy, "force proposal length");
                    float stepScale = length <= GraphGeometry.Epsilon
                        ? 0f
                        : (MathF.Min(length, cooling) / length) * projectionScale;
                    var original = accepted[body];
                    var proposal = Quantize(new GraphPoint(
                        original.X + (dx * stepScale),
                        original.Y + (dy * stepScale)));
                    projected.Add(body, proposal);
                    moved |= proposal != original;
                }

                if (!moved)
                    break;
                if (ValidateGeometry(input, projected).IsValid)
                {
                    accepted = projected;
                    break;
                }

                projectionScale *= 0.5f;
            }
        }

        return new StableDictionary(accepted.OrderBy(pair => pair.Key));
    }

    private static (float X, float Y)[] Forces(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        int count = input.Bodies.Count;
        var force = new (float X, float Y)[count];
        foreach (var edge in input.Edges)
        {
            int first = edge.SourceBody;
            int second = edge.TargetBody;
            var a = Centre(input.Bodies[first], positions[first]);
            var b = Centre(input.Bodies[second], positions[second]);
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            RequireFinite(dx, "spring delta X");
            RequireFinite(dy, "spring delta Y");
            float distance = MathF.Max(1f, Length(dx, dy, "spring distance"));
            float ux = dx / distance;
            float uy = dy / distance;
            float desired = DirectionalRadius(input.Bodies[first], ux, uy)
                + DirectionalRadius(input.Bodies[second], ux, uy)
                + input.NodeGap;
            RequireFinite(desired, "spring desired distance");
            float attraction = MathF.Max(0f, distance - desired) * 0.08f;
            RequireFinite(attraction, "spring attraction");
            Add(force, first, ux * attraction, uy * attraction);
            Add(force, second, -ux * attraction, -uy * attraction);

            if (!edge.PreferredFlow)
                continue;

            float requiredX = (input.Bodies[first].Width / 2f)
                + (input.Bodies[second].Width / 2f)
                + input.NodeGap;
            RequireFinite(requiredX, "preferred-flow clearance");
            float penalty = MathF.Max(0f, requiredX - dx) * 0.06f;
            RequireFinite(penalty, "preferred-flow penalty");
            Add(force, first, -penalty, dy * 0.01f);
            Add(force, second, penalty, -dy * 0.01f);

        }

        float median = input.Bodies
            .Select(rect => MathF.Max(rect.Width, rect.Height))
            .OrderBy(value => value)
            .ElementAt(count / 2);
        float range = MathF.Max(input.NodeGap * 3f, median + input.NodeGap);
        RequireFinite(range, "repulsion range");
        var index = new GraphSpatialIndex<int>(MathF.Max(1f, median + input.NodeGap));
        for (int body = 0; body < count; body++)
            index.Add(body, Inflate(At(input.Bodies[body], positions[body]), range));

        for (int first = 0; first < count; first++)
        {
            var area = Inflate(At(input.Bodies[first], positions[first]), range);
            foreach (int second in index.Query(area))
            {
                if (second <= first)
                    continue;
                var a = Centre(input.Bodies[first], positions[first]);
                var b = Centre(input.Bodies[second], positions[second]);
                float dx = b.X - a.X;
                float dy = b.Y - a.Y;
                RequireFinite(dx, "repulsion delta X");
                RequireFinite(dy, "repulsion delta Y");
                if (MathF.Abs(dx) <= GraphGeometry.Epsilon && MathF.Abs(dy) <= GraphGeometry.Epsilon)
                    dx = first < second ? 1f : -1f;
                float distance = MathF.Max(1f, Length(dx, dy, "repulsion distance"));
                float ux = dx / distance;
                float uy = dy / distance;
                float desired = DirectionalRadius(input.Bodies[first], ux, uy)
                    + DirectionalRadius(input.Bodies[second], ux, uy)
                    + (2f * input.NodeGap);
                RequireFinite(desired, "repulsion desired distance");
                if (distance >= desired)
                    continue;
                float repulsion = (desired - distance) * 0.12f;
                RequireFinite(repulsion, "repulsion magnitude");
                Add(force, first, -ux * repulsion, -uy * repulsion);
                Add(force, second, ux * repulsion, uy * repulsion);
            }
        }

        return force;
    }

    private static Dictionary<int, GraphPoint> PrepareValidSeed(
        OrganicBodyPlacementInput input,
        Dictionary<int, GraphPoint> seed)
    {
        var scaled = seed;
        string failure = "unknown geometry failure";
        for (int retry = 0; retry <= SeedScaleRetries; retry++)
        {
            var diagnostics = ValidateGeometry(input, scaled);
            failure = diagnostics.Failure;
            if (diagnostics.IsValid)
                return scaled;
            scaled = scaled.ToDictionary(
                pair => pair.Key,
                pair => Quantize(new GraphPoint(pair.Value.X * 2f, pair.Value.Y * 2f)));
        }

        throw new InvalidOperationException($"The planar seed cannot be expanded to satisfy body clearance: {failure}");
    }

    internal static OrganicBodyValidationDiagnostics ValidateGeometry(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(positions);
        ValidateInput(input);
        if (positions.Count != input.Bodies.Count
            || Enumerable.Range(0, input.Bodies.Count).Any(body => !positions.TryGetValue(body, out var point)
                || !float.IsFinite(point.X) || !float.IsFinite(point.Y)))
            throw new ArgumentException("Positions must exactly name every body with finite coordinates.", nameof(positions));

        return input.Bodies.Count > IndexedValidationCutoff
            ? ValidateIndexed(input, positions)
            : ValidateExhaustive(input, positions);
    }

    private static OrganicBodyValidationDiagnostics ValidateExhaustive(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        int bodyPairs = 0;
        int bodyEdges = 0;
        int edgePairs = 0;
        for (int first = 0; first < input.Bodies.Count; first++)
        {
            var a = At(input.Bodies[first], positions[first]);
            for (int second = first + 1; second < input.Bodies.Count; second++)
            {
                bodyPairs++;
                var b = At(input.Bodies[second], positions[second]);
                if (!SeparatedBy(a, b, input.NodeGap))
                    return Invalid($"bodies {first} and {second}", bodyPairs, bodyEdges, edgePairs);
            }
        }

        foreach (var edge in input.Edges)
        {
            var start = positions[edge.SourceBody];
            var end = positions[edge.TargetBody];
            for (int body = 0; body < input.Bodies.Count; body++)
            {
                if (body == edge.SourceBody || body == edge.TargetBody)
                    continue;
                bodyEdges++;
                if (GraphGeometry.SegmentIntersectsRect(
                    start,
                    end,
                    Inflate(At(input.Bodies[body], positions[body]), input.NodeGap)))
                    return Invalid($"edge {edge.Id} and body {body}", bodyPairs, bodyEdges, edgePairs);
            }
        }

        for (int first = 0; first < input.Edges.Count; first++)
        {
            var a = input.Edges[first];
            for (int second = first + 1; second < input.Edges.Count; second++)
            {
                edgePairs++;
                var b = input.Edges[second];
                bool incident = a.SourceBody == b.SourceBody || a.SourceBody == b.TargetBody
                    || a.TargetBody == b.SourceBody || a.TargetBody == b.TargetBody;
                SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                    positions[a.SourceBody],
                    positions[a.TargetBody],
                    positions[b.SourceBody],
                    positions[b.TargetBody]);
                if ((!incident && kind != SegmentIntersectionKind.None)
                    || (incident && kind != SegmentIntersectionKind.SharedEndpoint))
                    return Invalid($"edges {a.Id} and {b.Id}: {kind}", bodyPairs, bodyEdges, edgePairs);
            }
        }

        string invariantFailure = InvariantFailure(input, positions);
        return invariantFailure.Length == 0
            ? new(true, string.Empty, bodyPairs, bodyEdges, edgePairs)
            : Invalid(invariantFailure, bodyPairs, bodyEdges, edgePairs);
    }

    private static OrganicBodyValidationDiagnostics ValidateIndexed(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        float median = input.Bodies.Select(rect => MathF.Max(rect.Width, rect.Height))
            .OrderBy(value => value)
            .ElementAt(input.Bodies.Count / 2);
        float cellSize = MathF.Max(1f, median + input.NodeGap);
        RequireFinite(cellSize, "validation cell size");

        var bodyIndex = new GraphSpatialIndex<int>(cellSize);
        var bodyBounds = new GraphRect[input.Bodies.Count];
        for (int body = 0; body < input.Bodies.Count; body++)
        {
            bodyBounds[body] = At(input.Bodies[body], positions[body]);
            bodyIndex.Add(body, Inflate(bodyBounds[body], input.NodeGap / 2f));
        }

        var bodyPairCandidates = new HashSet<(int First, int Second)>();
        for (int first = 0; first < input.Bodies.Count; first++)
        {
            foreach (int second in bodyIndex.Query(Inflate(bodyBounds[first], input.NodeGap / 2f)))
            {
                if (second > first)
                    bodyPairCandidates.Add((first, second));
            }
        }
        int bodyPairs = 0;
        foreach (var pair in bodyPairCandidates.OrderBy(pair => pair.First).ThenBy(pair => pair.Second))
        {
            bodyPairs++;
            if (!SeparatedBy(bodyBounds[pair.First], bodyBounds[pair.Second], input.NodeGap))
                return Invalid($"bodies {pair.First} and {pair.Second}", bodyPairs, 0, 0);
        }

        float medianEdgeSpan = input.Edges.Count == 0
            ? 0f
            : input.Edges.Select(edge =>
                {
                    var first = positions[edge.SourceBody];
                    var second = positions[edge.TargetBody];
                    return MathF.Max(MathF.Abs(second.X - first.X), MathF.Abs(second.Y - first.Y));
                })
                .OrderBy(length => length)
                .ElementAt(input.Edges.Count / 2);
        RequireFinite(medianEdgeSpan, "body-edge validation cell size");
        var clearanceIndex = new GraphSpatialIndex<int>(MathF.Max(cellSize, MathF.Max(1f, medianEdgeSpan)));
        for (int body = 0; body < input.Bodies.Count; body++)
            clearanceIndex.Add(body, Inflate(bodyBounds[body], input.NodeGap));
        var bodyEdgeCandidates = new List<(int Edge, int Body)>();
        for (int edge = 0; edge < input.Edges.Count; edge++)
        {
            var value = input.Edges[edge];
            foreach (int body in clearanceIndex.Query(SegmentBounds(positions[value.SourceBody], positions[value.TargetBody])))
            {
                if (body != value.SourceBody && body != value.TargetBody)
                    bodyEdgeCandidates.Add((edge, body));
            }
        }
        int bodyEdges = 0;
        foreach (var pair in bodyEdgeCandidates.OrderBy(pair => pair.Edge).ThenBy(pair => pair.Body))
        {
            bodyEdges++;
            var edge = input.Edges[pair.Edge];
            if (GraphGeometry.SegmentIntersectsRect(
                positions[edge.SourceBody],
                positions[edge.TargetBody],
                Inflate(bodyBounds[pair.Body], input.NodeGap)))
                return Invalid($"edge {edge.Id} and body {pair.Body}", bodyPairs, bodyEdges, 0);
        }

        var segmentBounds = new GraphRect[input.Edges.Count];
        for (int edge = 0; edge < input.Edges.Count; edge++)
        {
            var value = input.Edges[edge];
            segmentBounds[edge] = SegmentBounds(positions[value.SourceBody], positions[value.TargetBody]);
        }
        float segmentCellSize = MathF.Max(cellSize, medianEdgeSpan);
        RequireFinite(segmentCellSize, "segment validation cell size");
        var segmentIndex = new GraphSpatialIndex<int>(MathF.Max(1f, segmentCellSize));
        for (int edge = 0; edge < input.Edges.Count; edge++)
            segmentIndex.Add(edge, segmentBounds[edge]);
        var edgePairCandidates = new HashSet<(int First, int Second)>();
        for (int first = 0; first < input.Edges.Count; first++)
        {
            foreach (int second in segmentIndex.Query(segmentBounds[first]))
            {
                if (second > first)
                    edgePairCandidates.Add((first, second));
            }
        }
        int edgePairs = 0;
        foreach (var pair in edgePairCandidates.OrderBy(pair => pair.First).ThenBy(pair => pair.Second))
        {
            edgePairs++;
            var a = input.Edges[pair.First];
            var b = input.Edges[pair.Second];
            bool incident = a.SourceBody == b.SourceBody || a.SourceBody == b.TargetBody
                || a.TargetBody == b.SourceBody || a.TargetBody == b.TargetBody;
            SegmentIntersectionKind kind = GraphGeometry.IntersectSegments(
                positions[a.SourceBody], positions[a.TargetBody], positions[b.SourceBody], positions[b.TargetBody]);
            if ((!incident && kind != SegmentIntersectionKind.None)
                || (incident && kind != SegmentIntersectionKind.SharedEndpoint))
                return Invalid($"edges {a.Id} and {b.Id}: {kind}", bodyPairs, bodyEdges, edgePairs);
        }

        string invariantFailure = InvariantFailure(input, positions);
        return invariantFailure.Length == 0
            ? new(true, string.Empty, bodyPairs, bodyEdges, edgePairs)
            : Invalid(invariantFailure, bodyPairs, bodyEdges, edgePairs);
    }

    private static string InvariantFailure(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions)
    {
        foreach (var face in input.ProtectedFaces)
        {
            double before = SignedArea(input.Seed, face);
            double after = SignedArea(positions, face);
            if (Math.Abs(before) <= GraphGeometry.Epsilon
                || Math.Abs(after) <= GraphGeometry.Epsilon
                || Math.Sign(before) != Math.Sign(after))
                return $"protected face {string.Join(',', face)}";
        }

        if (input.Rotation.Count != 0)
        {
            var byId = input.Edges.ToDictionary(edge => edge.Id);
            foreach (int body in Enumerable.Range(0, input.Bodies.Count))
            {
                var expected = input.Rotation[body];
                if (expected.Count < 3)
                    continue;
                var actual = expected.OrderBy(edgeId => edgeId, Comparer<int>.Create(CompareRays)).ToArray();
                if (!CyclicEqual(expected, actual))
                    return $"rotation at body {body}";

                int CompareRays(int leftId, int rightId)
                {
                    var at = positions[body];
                    var left = positions[Other(byId[leftId], body)];
                    var right = positions[Other(byId[rightId], body)];
                    double leftX = left.X - at.X;
                    double leftY = left.Y - at.Y;
                    double rightX = right.X - at.X;
                    double rightY = right.Y - at.Y;
                    int half = HalfPlane(leftX, leftY).CompareTo(HalfPlane(rightX, rightY));
                    if (half != 0)
                        return half;
                    double cross = (leftX * rightY) - (leftY * rightX);
                    return cross != 0d ? (cross > 0d ? -1 : 1) : leftId.CompareTo(rightId);
                }
            }
        }

        return string.Empty;
    }

    private static OrganicBodyValidationDiagnostics Invalid(
        string failure,
        int bodyPairs,
        int bodyEdges,
        int edgePairs) => new(false, failure, bodyPairs, bodyEdges, edgePairs);

    private static void ValidateInput(OrganicBodyPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input.Bodies);
        ArgumentNullException.ThrowIfNull(input.Edges);
        ArgumentNullException.ThrowIfNull(input.Seed);
        ArgumentNullException.ThrowIfNull(input.ProtectedFaces);
        ArgumentNullException.ThrowIfNull(input.Rotation);
        if (!float.IsFinite(input.NodeGap) || input.NodeGap < 0f)
            throw new ArgumentOutOfRangeException(nameof(input), "Node gap must be finite and non-negative.");
        if (input.Iterations < 0)
            throw new ArgumentOutOfRangeException(nameof(input), "Iteration hint cannot be negative.");

        for (int body = 0; body < input.Bodies.Count; body++)
        {
            var rect = input.Bodies[body];
            if (!float.IsFinite(rect.X) || !float.IsFinite(rect.Y)
                || !float.IsFinite(rect.Width) || !float.IsFinite(rect.Height)
                || rect.Width < 0f || rect.Height < 0f)
                throw new ArgumentException($"Body {body} has invalid bounds.", nameof(input));
            if (!input.Seed.TryGetValue(body, out var point)
                || !float.IsFinite(point.X) || !float.IsFinite(point.Y))
                throw new ArgumentException($"Body {body} has no finite seed position.", nameof(input));
        }
        if (input.Seed.Count != input.Bodies.Count)
            throw new ArgumentException("Seed keys must exactly match body indices.", nameof(input));

        foreach (var edge in input.Edges)
            if ((uint)edge.SourceBody >= (uint)input.Bodies.Count
                || (uint)edge.TargetBody >= (uint)input.Bodies.Count
                || edge.SourceBody == edge.TargetBody)
                throw new ArgumentException($"Edge {edge.Id} has invalid body endpoints.", nameof(input));
        foreach (var face in input.ProtectedFaces)
            if (face.Count < 3 || face.Any(body => (uint)body >= (uint)input.Bodies.Count))
                throw new ArgumentException("Protected faces must name at least three valid bodies.", nameof(input));

        if (input.Rotation.Count != 0)
        {
            if (input.Rotation.Count != input.Bodies.Count)
                throw new ArgumentException("Rotation must contain exactly one entry for every body.", nameof(input));
            var edgeById = input.Edges.ToDictionary(edge => edge.Id);
            for (int body = 0; body < input.Bodies.Count; body++)
            {
                if (!input.Rotation.TryGetValue(body, out var around) || around is null)
                    throw new ArgumentException($"Rotation at body {body} is missing.", nameof(input));
                var incident = input.Edges.Where(edge => edge.SourceBody == body || edge.TargetBody == body)
                    .Select(edge => edge.Id).OrderBy(id => id).ToArray();
                if (around.Distinct().OrderBy(id => id).SequenceEqual(incident) == false
                    || around.Any(id => !edgeById.ContainsKey(id)))
                    throw new ArgumentException($"Rotation at body {body} must contain every incident edge once.", nameof(input));
            }
        }
    }

    private static int Other(OrganicBodyEdge edge, int body) =>
        edge.SourceBody == body ? edge.TargetBody : edge.SourceBody;

    private static int HalfPlane(double x, double y) => y > 0d || (y == 0d && x >= 0d) ? 0 : 1;

    private static bool CyclicEqual(IReadOnlyList<int> expected, IReadOnlyList<int> actual)
    {
        for (int start = 0; start < actual.Count; start++)
        {
            bool equal = true;
            for (int index = 0; index < expected.Count; index++)
                equal &= expected[index] == actual[(start + index) % actual.Count];
            if (equal)
                return true;
        }
        return false;
    }

    private static GraphPoint Quantize(GraphPoint point)
    {
        RequireFinite(point.X, "quantization input X");
        RequireFinite(point.Y, "quantization input Y");
        float x = MathF.Round(point.X / Quantum, MidpointRounding.AwayFromZero) * Quantum;
        float y = MathF.Round(point.Y / Quantum, MidpointRounding.AwayFromZero) * Quantum;
        RequireFinite(x, "quantized X");
        RequireFinite(y, "quantized Y");
        return new(x, y);
    }

    private static GraphRect At(GraphRect body, GraphPoint position) => FiniteRect(new(
        position.X + body.X, position.Y + body.Y, body.Width, body.Height), "placed body bounds");

    private static GraphPoint Centre(GraphRect body, GraphPoint position) => FinitePoint(new(
        position.X + body.X + (body.Width / 2f),
        position.Y + body.Y + (body.Height / 2f)), "body centre");

    private static GraphRect Inflate(GraphRect rect, float amount) => FiniteRect(new(
        rect.X - amount, rect.Y - amount,
        rect.Width + (2f * amount), rect.Height + (2f * amount)), "inflated body bounds");

    private static GraphRect SegmentBounds(GraphPoint first, GraphPoint second) => FiniteRect(new(
        MathF.Min(first.X, second.X),
        MathF.Min(first.Y, second.Y),
        MathF.Abs(second.X - first.X),
        MathF.Abs(second.Y - first.Y)), "segment bounds");

    private static bool SeparatedBy(GraphRect a, GraphRect b, float gap) =>
        a.Right + gap <= b.X + GraphGeometry.Epsilon
        || b.Right + gap <= a.X + GraphGeometry.Epsilon
        || a.Bottom + gap <= b.Y + GraphGeometry.Epsilon
        || b.Bottom + gap <= a.Y + GraphGeometry.Epsilon;

    private static float DirectionalRadius(GraphRect rect, float ux, float uy) =>
        (MathF.Abs(ux) * rect.Width / 2f) + (MathF.Abs(uy) * rect.Height / 2f);

    private static double SignedArea(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<int> face)
    {
        double area = 0d;
        for (int i = 0; i < face.Count; i++)
        {
            var a = positions[face[i]];
            var b = positions[face[(i + 1) % face.Count]];
            area += ((double)a.X * b.Y) - ((double)a.Y * b.X);
            if (!double.IsFinite(area))
                throw new InvalidOperationException("Compaction derived a non-finite protected-face area.");
        }
        return area;
    }

    private static void Add((float X, float Y)[] values, int index, float x, float y)
    {
        float nextX = values[index].X + x;
        float nextY = values[index].Y + y;
        RequireFinite(nextX, "accumulated force X");
        RequireFinite(nextY, "accumulated force Y");
        values[index] = (nextX, nextY);
    }

    private static float Length(float x, float y, string name)
    {
        double length = Math.Sqrt(((double)x * x) + ((double)y * y));
        if (!double.IsFinite(length) || length > float.MaxValue)
            throw new InvalidOperationException($"Compaction derived a non-finite {name}.");
        return (float)length;
    }

    private static GraphPoint FinitePoint(GraphPoint point, string name)
    {
        RequireFinite(point.X, $"{name} X");
        RequireFinite(point.Y, $"{name} Y");
        return point;
    }

    private static GraphRect FiniteRect(GraphRect rect, string name)
    {
        RequireFinite(rect.X, $"{name} X");
        RequireFinite(rect.Y, $"{name} Y");
        RequireFinite(rect.Width, $"{name} width");
        RequireFinite(rect.Height, $"{name} height");
        return rect;
    }

    private static void RequireFinite(float value, string name)
    {
        if (!float.IsFinite(value))
            throw new InvalidOperationException($"Compaction derived a non-finite {name}.");
    }

    private sealed class StableDictionary(IEnumerable<KeyValuePair<int, GraphPoint>> values)
        : IReadOnlyDictionary<int, GraphPoint>
    {
        private readonly KeyValuePair<int, GraphPoint>[] _ordered = values.ToArray();
        private readonly Dictionary<int, GraphPoint> _values = values.ToDictionary(pair => pair.Key, pair => pair.Value);

        public int Count => _ordered.Length;
        public IEnumerable<int> Keys => _ordered.Select(pair => pair.Key);
        public IEnumerable<GraphPoint> Values => _ordered.Select(pair => pair.Value);
        public GraphPoint this[int key] => _values[key];
        public bool ContainsKey(int key) => _values.ContainsKey(key);
        public bool TryGetValue(int key, out GraphPoint value) => _values.TryGetValue(key, out value);
        public IEnumerator<KeyValuePair<int, GraphPoint>> GetEnumerator() =>
            ((IEnumerable<KeyValuePair<int, GraphPoint>>)_ordered).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public override bool Equals(object? obj) => obj is IReadOnlyDictionary<int, GraphPoint> other
            && Count == other.Count
            && _ordered.All(pair => other.TryGetValue(pair.Key, out var value) && value == pair.Value);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var pair in _ordered)
            {
                hash.Add(pair.Key);
                hash.Add(pair.Value);
            }
            return hash.ToHashCode();
        }
    }
}
