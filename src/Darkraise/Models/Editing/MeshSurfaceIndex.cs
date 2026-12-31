using System.Numerics;

namespace Darkraise.Models.Editing;

/// <summary>The triangles of one primitive, with its positions in the space the index is built in.</summary>
/// <param name="Positions">The vertex positions.</param>
/// <param name="Indices">Three vertex indices per triangle.</param>
public readonly record struct SurfaceGeometry(ReadOnlyMemory<Vector3> Positions, ReadOnlyMemory<uint> Indices);

/// <summary>A point on an indexed surface.</summary>
/// <param name="Primitive">The primitive's index in the list the index was built from.</param>
/// <param name="Triangle">The triangle's index in that primitive: its first vertex index is at three times this.</param>
/// <param name="Barycentric">The weights of the triangle's three vertices at the point.</param>
/// <param name="Position">The point.</param>
/// <param name="Normal">The triangle's unit normal, by its winding.</param>
/// <param name="Distance">The distance from the query point, or along the ray.</param>
public readonly record struct SurfaceHit(
    int Primitive,
    int Triangle,
    Vector3 Barycentric,
    Vector3 Position,
    Vector3 Normal,
    float Distance
);

/// <summary>
/// A bounding volume hierarchy over the triangles of one or more primitives in one space, for closest-point and ray
/// queries. It does not change after it is built, so queries may run on several threads. Triangles without area, with
/// an index out of range or with a position that is not finite are left out.
/// </summary>
public sealed class MeshSurfaceIndex
{
    private const int LeafSize = 4;

    // One triangle per entry, in the order the leaves hold them.
    private readonly Vector3[] _a;
    private readonly Vector3[] _b;
    private readonly Vector3[] _c;
    private readonly int[] _primitive;
    private readonly int[] _triangle;

    // One node per entry: its box, and either its first triangle and count (a leaf) or its left child (the right one
    // follows it) and a count of 0.
    private readonly Vector3[] _min;
    private readonly Vector3[] _max;
    private readonly int[] _first;
    private readonly int[] _count;

    private MeshSurfaceIndex(Vector3[] a, Vector3[] b, Vector3[] c, int[] primitive, int[] triangle)
    {
        int count = a.Length;
        var centroids = new Vector3[count];
        int[] order = new int[count];
        for (int i = 0; i < count; i++)
        {
            centroids[i] = (a[i] + b[i] + c[i]) / 3;
            order[i] = i;
        }

        var min = new List<Vector3>();
        var max = new List<Vector3>();
        var first = new List<int>();
        var counts = new List<int>();
        if (count > 0)
        {
            min.Add(default);
            max.Add(default);
            first.Add(0);
            counts.Add(0);
            float[] keys = new float[count];
            var pending = new Stack<(int Node, int Start, int Count)>();
            pending.Push((0, 0, count));
            while (pending.Count > 0)
            {
                (int node, int start, int length) = pending.Pop();
                Vector3 low = new(float.PositiveInfinity);
                Vector3 high = new(float.NegativeInfinity);
                Vector3 centroidLow = low;
                Vector3 centroidHigh = high;
                for (int i = start; i < start + length; i++)
                {
                    int t = order[i];
                    low = Vector3.Min(low, Vector3.Min(a[t], Vector3.Min(b[t], c[t])));
                    high = Vector3.Max(high, Vector3.Max(a[t], Vector3.Max(b[t], c[t])));
                    centroidLow = Vector3.Min(centroidLow, centroids[t]);
                    centroidHigh = Vector3.Max(centroidHigh, centroids[t]);
                }

                min[node] = low;
                max[node] = high;
                if (length <= LeafSize)
                {
                    first[node] = start;
                    counts[node] = length;
                    continue;
                }

                // Split at the median along the axis the centroids spread most on.
                Vector3 spread = centroidHigh - centroidLow;
                int axis =
                    spread.X >= spread.Y && spread.X >= spread.Z ? 0
                    : spread.Y >= spread.Z ? 1
                    : 2;
                for (int i = start; i < start + length; i++)
                    keys[i] = centroids[order[i]][axis];
                keys.AsSpan(start, length).Sort(order.AsSpan(start, length));
                int half = length / 2;
                int left = min.Count;
                for (int child = 0; child < 2; child++)
                {
                    min.Add(default);
                    max.Add(default);
                    first.Add(0);
                    counts.Add(0);
                }

                first[node] = left;
                counts[node] = 0;
                pending.Push((left, start, half));
                pending.Push((left + 1, start + half, length - half));
            }
        }

        _a = new Vector3[count];
        _b = new Vector3[count];
        _c = new Vector3[count];
        _primitive = new int[count];
        _triangle = new int[count];
        for (int i = 0; i < count; i++)
        {
            int t = order[i];
            _a[i] = a[t];
            _b[i] = b[t];
            _c[i] = c[t];
            _primitive[i] = primitive[t];
            _triangle[i] = triangle[t];
        }

        _min = [.. min];
        _max = [.. max];
        _first = [.. first];
        _count = [.. counts];
    }

    /// <summary>The number of triangles indexed.</summary>
    public int TriangleCount => _a.Length;

    /// <summary>The box around every indexed triangle; empty when there is none.</summary>
    public Rendering.ModelBounds Bounds => _min.Length == 0 ? Rendering.ModelBounds.Empty : new(_min[0], _max[0]);

    /// <summary>Builds the index of the triangles of <paramref name="primitives"/>.</summary>
    /// <param name="primitives">The primitives, their positions all in one space.</param>
    /// <returns>The index; a hit's <see cref="SurfaceHit.Primitive"/> is a position in <paramref name="primitives"/>.</returns>
    public static MeshSurfaceIndex Build(IReadOnlyList<SurfaceGeometry> primitives)
    {
        ArgumentNullException.ThrowIfNull(primitives);
        var a = new List<Vector3>();
        var b = new List<Vector3>();
        var c = new List<Vector3>();
        var primitive = new List<int>();
        var triangle = new List<int>();
        for (int p = 0; p < primitives.Count; p++)
        {
            ReadOnlySpan<Vector3> positions = primitives[p].Positions.Span;
            ReadOnlySpan<uint> indices = primitives[p].Indices.Span;
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                if (indices[t] >= positions.Length || indices[t + 1] >= positions.Length || indices[t + 2] >= positions.Length)
                    continue;
                Vector3 pa = positions[(int)indices[t]];
                Vector3 pb = positions[(int)indices[t + 1]];
                Vector3 pc = positions[(int)indices[t + 2]];
                float area = Vector3.Cross(pb - pa, pc - pa).LengthSquared();
                if (!(area > 0) || !float.IsFinite(area) || !EditTools.IsFinite(pa + pb + pc))
                    continue;
                a.Add(pa);
                b.Add(pb);
                c.Add(pc);
                primitive.Add(p);
                triangle.Add(t / 3);
            }
        }

        return new MeshSurfaceIndex([.. a], [.. b], [.. c], [.. primitive], [.. triangle]);
    }

    /// <summary>Builds the index of one primitive's triangles.</summary>
    /// <param name="positions">The vertex positions.</param>
    /// <param name="indices">Three vertex indices per triangle.</param>
    /// <returns>The index.</returns>
    public static MeshSurfaceIndex Build(ReadOnlyMemory<Vector3> positions, ReadOnlyMemory<uint> indices) =>
        Build([new SurfaceGeometry(positions, indices)]);

    /// <summary>The point of the surface closest to <paramref name="point"/>.</summary>
    /// <param name="point">The query point.</param>
    /// <param name="maxDistance">The farthest a point of the surface may be.</param>
    /// <returns>The closest point, or null when the surface is empty or farther than <paramref name="maxDistance"/>.</returns>
    public SurfaceHit? Closest(Vector3 point, float maxDistance = float.PositiveInfinity) => Closest(point, maxDistance, null);

    /// <summary>The same among the triangles whose number in their primitive <paramref name="counts"/> says yes to.</summary>
    internal SurfaceHit? Closest(Vector3 point, float maxDistance, Func<int, bool>? counts)
    {
        if (_a.Length == 0 || !EditTools.IsFinite(point) || !(maxDistance >= 0))
            return null;
        float best = float.IsPositiveInfinity(maxDistance) ? float.PositiveInfinity : maxDistance * maxDistance;
        // A point exactly at the limit still counts.
        if (!float.IsPositiveInfinity(best))
            best = MathF.BitIncrement(best);
        int found = -1;
        Vector3 foundWeights = default;
        Span<int> stack = stackalloc int[64];
        Span<float> stackDistance = stackalloc float[64];
        int depth = 0;
        stack[depth] = 0;
        stackDistance[depth++] = BoxDistance(0, point);
        while (depth > 0)
        {
            int node = stack[--depth];
            if (stackDistance[depth] >= best)
                continue;
            int count = _count[node];
            if (count > 0)
            {
                int start = _first[node];
                for (int i = start; i < start + count; i++)
                {
                    if (counts is not null && !counts(_triangle[i]))
                        continue;
                    Vector3 weights = EditTools.ClosestBarycentric(point, _a[i], _b[i], _c[i]);
                    Vector3 at = (_a[i] * weights.X) + (_b[i] * weights.Y) + (_c[i] * weights.Z);
                    float distance = Vector3.DistanceSquared(at, point);
                    if (distance < best)
                    {
                        best = distance;
                        found = i;
                        foundWeights = weights;
                    }
                }

                continue;
            }

            int left = _first[node];
            float leftDistance = BoxDistance(left, point);
            float rightDistance = BoxDistance(left + 1, point);
            // The nearer child is visited first, so it is pushed last.
            if (leftDistance < rightDistance)
            {
                Push(stack, stackDistance, ref depth, left + 1, rightDistance, best);
                Push(stack, stackDistance, ref depth, left, leftDistance, best);
            }
            else
            {
                Push(stack, stackDistance, ref depth, left, leftDistance, best);
                Push(stack, stackDistance, ref depth, left + 1, rightDistance, best);
            }
        }

        if (found < 0)
            return null;
        Vector3 position = (_a[found] * foundWeights.X) + (_b[found] * foundWeights.Y) + (_c[found] * foundWeights.Z);
        return new SurfaceHit(_primitive[found], _triangle[found], foundWeights, position, NormalOf(found), MathF.Sqrt(best));
    }

    /// <summary>The closest point of the surface to each of <paramref name="points"/>, found on several threads.</summary>
    /// <param name="points">The query points.</param>
    /// <param name="maxDistance">The farthest a point of the surface may be.</param>
    /// <returns>One result per point, null where <see cref="Closest(Vector3, float)"/> gives null.</returns>
    public SurfaceHit?[] ClosestMany(ReadOnlyMemory<Vector3> points, float maxDistance = float.PositiveInfinity)
    {
        var result = new SurfaceHit?[points.Length];
        if (points.Length < 2048)
        {
            ReadOnlySpan<Vector3> span = points.Span;
            for (int i = 0; i < span.Length; i++)
                result[i] = Closest(span[i], maxDistance);
            return result;
        }

        const int Chunk = 1024;
        Parallel.For(
            0,
            (points.Length + Chunk - 1) / Chunk,
            chunk =>
            {
                ReadOnlySpan<Vector3> span = points.Span;
                int end = Math.Min(span.Length, (chunk + 1) * Chunk);
                for (int i = chunk * Chunk; i < end; i++)
                    result[i] = Closest(span[i], maxDistance);
            }
        );
        return result;
    }

    /// <summary>The first point of the surface a ray meets, from either side.</summary>
    /// <param name="origin">Where the ray starts.</param>
    /// <param name="direction">Where it goes; it need not be a unit vector.</param>
    /// <param name="maxDistance">How far along the ray to look.</param>
    /// <returns>The nearest hit, its distance measured from <paramref name="origin"/>, or null.</returns>
    public SurfaceHit? Raycast(Vector3 origin, Vector3 direction, float maxDistance = float.PositiveInfinity) =>
        Cast(origin, direction, maxDistance, facing: false);

    /// <summary>Whether a ray meets a triangle that looks the way the ray comes from, whatever else it meets before it.</summary>
    internal bool MeetsFacing(Vector3 origin, Vector3 direction, float maxDistance) =>
        Cast(origin, direction, maxDistance, facing: true) is not null;

    private SurfaceHit? Cast(Vector3 origin, Vector3 direction, float maxDistance, bool facing)
    {
        float length = direction.Length();
        if (_a.Length == 0 || !EditTools.IsFinite(origin) || !(length > 0) || !float.IsFinite(length) || !(maxDistance >= 0))
            return null;
        direction /= length;
        float best = maxDistance;
        int found = -1;
        Vector3 foundWeights = default;
        Span<int> stack = stackalloc int[64];
        int depth = 0;
        stack[depth++] = 0;
        while (depth > 0)
        {
            int node = stack[--depth];
            if (!RayMeetsBox(node, origin, direction, best))
                continue;
            int count = _count[node];
            if (count > 0)
            {
                int start = _first[node];
                for (int i = start; i < start + count; i++)
                {
                    if (
                        RayMeetsTriangle(origin, direction, _a[i], _b[i], _c[i], out float distance, out Vector3 weights)
                        && distance <= best
                        && (!facing || Vector3.Dot(NormalOf(i), direction) < 0)
                    )
                    {
                        best = distance;
                        found = i;
                        foundWeights = weights;
                    }
                }

                continue;
            }

            if (depth + 2 > stack.Length)
                continue;
            stack[depth++] = _first[node];
            stack[depth++] = _first[node] + 1;
        }

        if (found < 0)
            return null;
        return new SurfaceHit(
            _primitive[found],
            _triangle[found],
            foundWeights,
            origin + (direction * best),
            NormalOf(found),
            best
        );
    }

    /// <summary>
    /// Whether a ray meets the surface within one reach or only within a farther one, from either side: what
    /// <see cref="Raycast"/> would tell, found sooner, because the place of the hit is not looked for.
    /// </summary>
    /// <param name="origin">Where the ray starts, finite.</param>
    /// <param name="direction">Where it goes, a unit vector.</param>
    /// <param name="near">The nearer reach.</param>
    /// <param name="far">The farther reach, at least <paramref name="near"/>.</param>
    /// <returns>2 for a hit within <paramref name="near"/>, 1 for one within <paramref name="far"/> alone, 0 for none.</returns>
    internal int Meets(Vector3 origin, Vector3 direction, float near, float far)
    {
        if (_a.Length == 0)
            return 0;
        // A ray along an axis gets a hair's breadth of slant, so that no share is 0 times infinity.
        Vector3 inverse = new(1 / Slanted(direction.X), 1 / Slanted(direction.Y), 1 / Slanted(direction.Z));
        int met = 0;
        float reach = far;
        Span<int> stack = stackalloc int[64];
        int depth = 0;
        stack[depth++] = 0;
        while (depth > 0)
        {
            int node = stack[--depth];
            Vector3 low = (_min[node] - origin) * inverse;
            Vector3 high = (_max[node] - origin) * inverse;
            Vector3 enters = Vector3.MinNative(low, high);
            Vector3 leaves = Vector3.MaxNative(low, high);
            float enter = Math.Max(0, Math.Max(enters.X, Math.Max(enters.Y, enters.Z)));
            float leave = Math.Min(reach, Math.Min(leaves.X, Math.Min(leaves.Y, leaves.Z)));
            // A little more room than the numbers say, because a flat box is entered and left at once.
            if (enter > leave * 1.000001f)
                continue;
            int count = _count[node];
            if (count == 0)
            {
                if (depth + 2 > stack.Length)
                    continue;
                stack[depth++] = _first[node];
                stack[depth++] = _first[node] + 1;
                continue;
            }

            int start = _first[node];
            for (int i = start; i < start + count; i++)
            {
                if (!RayMeetsTriangle(origin, direction, _a[i], _b[i], _c[i], out float distance, out _) || distance > reach)
                    continue;
                if (distance <= near)
                    return 2;
                // Something is within the far reach: from now on only the near one is of interest.
                met = 1;
                reach = near;
            }
        }

        return met;

        static float Slanted(float way) => way == 0 ? 1e-30f : way;
    }

    private static void Push(Span<int> stack, Span<float> distances, ref int depth, int node, float distance, float best)
    {
        if (distance >= best || depth >= stack.Length)
            return;
        stack[depth] = node;
        distances[depth++] = distance;
    }

    private Vector3 NormalOf(int triangle) =>
        EditTools.SafeNormalize(Vector3.Cross(_b[triangle] - _a[triangle], _c[triangle] - _a[triangle]), Vector3.UnitY);

    private float BoxDistance(int node, Vector3 point) =>
        Vector3.DistanceSquared(point, Vector3.Clamp(point, _min[node], _max[node]));

    private bool RayMeetsBox(int node, Vector3 origin, Vector3 direction, float limit)
    {
        float enter = 0;
        float exit = limit;
        for (int axis = 0; axis < 3; axis++)
        {
            float low = _min[node][axis];
            float high = _max[node][axis];
            float from = origin[axis];
            float along = direction[axis];
            if (along == 0)
            {
                // Parallel to the slab: the ray is inside it all the way or never.
                if (from < low || from > high)
                    return false;
                continue;
            }

            float t0 = (low - from) / along;
            float t1 = (high - from) / along;
            enter = MathF.Max(enter, MathF.Min(t0, t1));
            exit = MathF.Min(exit, MathF.Max(t0, t1));
        }

        return enter <= exit;
    }

    private static bool RayMeetsTriangle(
        Vector3 origin,
        Vector3 direction,
        Vector3 a,
        Vector3 b,
        Vector3 c,
        out float distance,
        out Vector3 weights
    )
    {
        distance = 0;
        weights = default;
        Vector3 ab = b - a;
        Vector3 ac = c - a;
        Vector3 p = Vector3.Cross(direction, ac);
        float determinant = Vector3.Dot(ab, p);
        if (determinant == 0 || !float.IsFinite(determinant))
            return false;
        float inverse = 1 / determinant;
        Vector3 s = origin - a;
        float u = Vector3.Dot(s, p) * inverse;
        if (!(u >= 0 && u <= 1))
            return false;
        Vector3 q = Vector3.Cross(s, ab);
        float v = Vector3.Dot(direction, q) * inverse;
        if (!(v >= 0 && u + v <= 1))
            return false;
        distance = Vector3.Dot(ac, q) * inverse;
        if (!(distance >= 0))
            return false;
        weights = new Vector3(1 - u - v, u, v);
        return true;
    }
}
