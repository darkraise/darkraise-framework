namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal sealed record OrganicBodyPlacementInput(
    IReadOnlyList<GraphRect> Bodies,
    IReadOnlyList<OrganicBodyEdge> Edges,
    IReadOnlyDictionary<int, GraphPoint> Seed,
    IReadOnlyList<IReadOnlyList<int>> ProtectedFaces,
    float NodeGap,
    int Iterations);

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

    public static IReadOnlyDictionary<int, GraphPoint> Compact(OrganicBodyPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        Validate(input);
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
                    float length = MathF.Sqrt((dx * dx) + (dy * dy));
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
                if (GeometryIsValid(input, projected, input.Seed))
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
            float distance = MathF.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
            float ux = dx / distance;
            float uy = dy / distance;
            float desired = DirectionalRadius(input.Bodies[first], ux, uy)
                + DirectionalRadius(input.Bodies[second], ux, uy)
                + input.NodeGap;
            float attraction = MathF.Max(0f, distance - desired) * 0.08f;
            Add(force, first, ux * attraction, uy * attraction);
            Add(force, second, -ux * attraction, -uy * attraction);

            if (!edge.PreferredFlow)
                continue;

            float requiredX = (input.Bodies[first].Width / 2f)
                + (input.Bodies[second].Width / 2f)
                + input.NodeGap;
            float penalty = MathF.Max(0f, requiredX - dx) * 0.06f;
            Add(force, first, -penalty, dy * 0.01f);
            Add(force, second, penalty, -dy * 0.01f);

        }

        float median = input.Bodies
            .Select(rect => MathF.Max(rect.Width, rect.Height))
            .OrderBy(value => value)
            .ElementAt(count / 2);
        float range = MathF.Max(input.NodeGap * 3f, median + input.NodeGap);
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
                if (MathF.Abs(dx) <= GraphGeometry.Epsilon && MathF.Abs(dy) <= GraphGeometry.Epsilon)
                    dx = first < second ? 1f : -1f;
                float distance = MathF.Max(1f, MathF.Sqrt((dx * dx) + (dy * dy)));
                float ux = dx / distance;
                float uy = dy / distance;
                float desired = DirectionalRadius(input.Bodies[first], ux, uy)
                    + DirectionalRadius(input.Bodies[second], ux, uy)
                    + (2f * input.NodeGap);
                if (distance >= desired)
                    continue;
                float repulsion = (desired - distance) * 0.12f;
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
            if (GeometryIsValid(input, scaled, input.Seed, out failure))
                return scaled;
            scaled = scaled.ToDictionary(
                pair => pair.Key,
                pair => Quantize(new GraphPoint(pair.Value.X * 2f, pair.Value.Y * 2f)));
        }

        throw new InvalidOperationException($"The planar seed cannot be expanded to satisfy body clearance: {failure}");
    }

    private static bool GeometryIsValid(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> faceReference) =>
        GeometryIsValid(input, positions, faceReference, out _);

    private static bool GeometryIsValid(
        OrganicBodyPlacementInput input,
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyDictionary<int, GraphPoint> faceReference,
        out string failure)
    {
        for (int first = 0; first < input.Bodies.Count; first++)
        {
            var a = At(input.Bodies[first], positions[first]);
            for (int second = first + 1; second < input.Bodies.Count; second++)
            {
                var b = At(input.Bodies[second], positions[second]);
                if (!SeparatedBy(a, b, input.NodeGap))
                {
                    failure = $"bodies {first} and {second}";
                    return false;
                }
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
                if (GraphGeometry.SegmentIntersectsRect(
                    start,
                    end,
                    Inflate(At(input.Bodies[body], positions[body]), input.NodeGap)))
                {
                    failure = $"edge {edge.Id} and body {body}";
                    return false;
                }
            }
        }

        for (int first = 0; first < input.Edges.Count; first++)
        {
            var a = input.Edges[first];
            for (int second = first + 1; second < input.Edges.Count; second++)
            {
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
                {
                    failure = $"edges {a.Id} and {b.Id}: {kind}";
                    return false;
                }
            }
        }

        foreach (var face in input.ProtectedFaces)
        {
            float before = SignedArea(faceReference, face);
            float after = SignedArea(positions, face);
            if (MathF.Abs(before) <= GraphGeometry.Epsilon
                || MathF.Abs(after) <= GraphGeometry.Epsilon
                || MathF.Sign(before) != MathF.Sign(after))
            {
                failure = $"protected face {string.Join(',', face)}";
                return false;
            }
        }

        failure = string.Empty;
        return true;
    }

    private static void Validate(OrganicBodyPlacementInput input)
    {
        ArgumentNullException.ThrowIfNull(input.Bodies);
        ArgumentNullException.ThrowIfNull(input.Edges);
        ArgumentNullException.ThrowIfNull(input.Seed);
        ArgumentNullException.ThrowIfNull(input.ProtectedFaces);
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
    }

    private static GraphPoint Quantize(GraphPoint point) => new(
        MathF.Round(point.X / Quantum, MidpointRounding.AwayFromZero) * Quantum,
        MathF.Round(point.Y / Quantum, MidpointRounding.AwayFromZero) * Quantum);

    private static GraphRect At(GraphRect body, GraphPoint position) =>
        new(position.X + body.X, position.Y + body.Y, body.Width, body.Height);

    private static GraphPoint Centre(GraphRect body, GraphPoint position) =>
        new(position.X + body.X + (body.Width / 2f), position.Y + body.Y + (body.Height / 2f));

    private static GraphRect Inflate(GraphRect rect, float amount) =>
        new(rect.X - amount, rect.Y - amount, rect.Width + (2f * amount), rect.Height + (2f * amount));

    private static bool SeparatedBy(GraphRect a, GraphRect b, float gap) =>
        a.Right + gap <= b.X + GraphGeometry.Epsilon
        || b.Right + gap <= a.X + GraphGeometry.Epsilon
        || a.Bottom + gap <= b.Y + GraphGeometry.Epsilon
        || b.Bottom + gap <= a.Y + GraphGeometry.Epsilon;

    private static float DirectionalRadius(GraphRect rect, float ux, float uy) =>
        (MathF.Abs(ux) * rect.Width / 2f) + (MathF.Abs(uy) * rect.Height / 2f);

    private static float SignedArea(
        IReadOnlyDictionary<int, GraphPoint> positions,
        IReadOnlyList<int> face)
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

    private static void Add((float X, float Y)[] values, int index, float x, float y) =>
        values[index] = (values[index].X + x, values[index].Y + y);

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
