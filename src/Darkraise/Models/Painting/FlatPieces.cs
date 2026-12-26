using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace Darkraise.Models.Painting;

/// <summary>Triangles that hang together, laid flat: seen from the side most of them face, turned so that they need little room.</summary>
/// <param name="Triangles">The triangles, each beside one before it.</param>
/// <param name="Corners">Three places for each, from 0 on.</param>
/// <param name="Size">The width and the height; it is at least as high as it is wide.</param>
/// <param name="Detail">How many times its usual length it gets on the sheet.</param>
[Experimental("DRMODEL001")]
internal sealed record FlatPiece(int[] Triangles, Vector2[] Corners, Vector2 Size, double Detail)
{
    /// <summary>The room it takes on the sheet at its detail.</summary>
    public double Area
    {
        get
        {
            double twice = 0;
            for (int i = 0; i < Corners.Length; i += 3)
            {
                Vector2 to = Corners[i + 1] - Corners[i];
                Vector2 other = Corners[i + 2] - Corners[i];
                twice += Math.Abs(((double)to.X * other.Y) - ((double)to.Y * other.X));
            }

            return twice / 2 * Detail * Detail;
        }
    }
}

/// <summary>The surface of a model as single triangles, which know those beside them, and the way to take it apart and lay it flat.</summary>
[Experimental("DRMODEL001")]
internal sealed class FlatPieces
{
    /// <summary>The cosine of the most a triangle may be turned away from the side its piece is seen from.</summary>
    private static readonly float Facing = (float)Math.Cos(66 * Math.PI / 180);

    private readonly Vector3[] _corners;
    private readonly double[] _details;
    private readonly Vector3[] _normals;
    private readonly float[] _areas;
    private readonly int[] _firstBeside;
    private readonly int[] _beside;

    /// <param name="corners">Three places for each triangle.</param>
    /// <param name="points">For each corner a number that two corners share when they are the same point.</param>
    /// <param name="details">The detail of each triangle; those of one point have the same.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public FlatPieces(Vector3[] corners, int[] points, double[] details, CancellationToken cancellationToken)
    {
        _corners = corners;
        _details = details;
        int count = corners.Length / 3;
        _normals = new Vector3[count];
        _areas = new float[count];
        for (int t = 0; t < count; t++)
        {
            Vector3 across = Vector3.Cross(corners[(3 * t) + 1] - corners[3 * t], corners[(3 * t) + 2] - corners[3 * t]);
            float length = across.Length();
            _areas[t] = length;
            _normals[t] = length > 0 ? across / length : Vector3.Zero;
        }

        (_firstBeside, _beside) = Neighbours(points, cancellationToken);
    }

    /// <summary>Takes the whole surface apart: from the largest triangle on, all beside it that face nearly the same way.</summary>
    public List<FlatPiece> TakeApart(CancellationToken cancellationToken)
    {
        int count = _areas.Length;
        int[] order = [.. Enumerable.Range(0, count)];
        float[] keys = [.. _areas.Select(area => -area)];
        Array.Sort(keys, order);
        // Equal ones in the order of the model: a sort alone promises nothing about them.
        for (int from = 0; from < count; )
        {
            int to = from + 1;
            while (to < count && keys[to] == keys[from])
                to++;
            Array.Sort(order, from, to - from);
            from = to;
        }

        var isTaken = new bool[count];
        var seen = new int[count];
        int flood = 0;
        var pieces = new List<FlatPiece>();
        foreach (int seed in order)
        {
            if (isTaken[seed])
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            Vector3 axis = _normals[seed];
            List<int> members = Flood(seed, axis);
            for (int round = 0; round < 2; round++)
            {
                Vector3 mean = Vector3.Zero;
                foreach (int t in members)
                    mean += _normals[t] * _areas[t];
                mean = mean.Length() > 0 ? Vector3.Normalize(mean) : axis;
                if (Vector3.Dot(mean, _normals[seed]) < Facing)
                    break;
                axis = mean;
                members = Flood(seed, axis);
            }

            foreach (int t in members)
                isTaken[t] = true;
            pieces.Add(Lay([.. members], axis));
        }

        return pieces;

        List<int> Flood(int seed, Vector3 axis)
        {
            flood++;
            var members = new List<int> { seed };
            seen[seed] = flood;
            for (int i = 0; i < members.Count; i++)
            {
                foreach (int other in Beside(members[i]))
                {
                    if (seen[other] == flood || isTaken[other])
                        continue;
                    // One without area faces nowhere and takes no room.
                    if (_areas[other] > 0 && Vector3.Dot(_normals[other], axis) < Facing)
                        continue;
                    seen[other] = flood;
                    members.Add(other);
                }
            }

            return members;
        }
    }

    /// <summary>Makes pieces of some triangles of a piece: one for all that hang together.</summary>
    public List<FlatPiece> Again(List<int> triangles)
    {
        var left = new HashSet<int>(triangles);
        var pieces = new List<FlatPiece>();
        foreach (int seed in triangles)
        {
            if (!left.Remove(seed))
                continue;
            var members = new List<int> { seed };
            Vector3 mean = Vector3.Zero;
            for (int i = 0; i < members.Count; i++)
            {
                mean += _normals[members[i]] * _areas[members[i]];
                foreach (int other in Beside(members[i]))
                    if (left.Remove(other))
                        members.Add(other);
            }

            // They faced one side before, so their mean is at most as far from any of them as two of them can be.
            mean = mean.Length() > 0 ? Vector3.Normalize(mean) : _normals[seed];
            pieces.Add(Lay([.. members], mean));
        }

        return pieces;
    }

    private ReadOnlySpan<int> Beside(int triangle) =>
        _beside.AsSpan(_firstBeside[triangle], _firstBeside[triangle + 1] - _firstBeside[triangle]);

    private FlatPiece Lay(int[] triangles, Vector3 axis)
    {
        if (axis == Vector3.Zero)
            axis = Vector3.UnitZ;
        Vector3 right = Vector3.Normalize(Vector3.Cross(Math.Abs(axis.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX, axis));
        Vector3 up = Vector3.Cross(axis, right);
        var corners = new Vector2[triangles.Length * 3];
        for (int i = 0; i < corners.Length; i++)
        {
            Vector3 place = _corners[(triangles[i / 3] * 3) + (i % 3)];
            corners[i] = new Vector2(Vector3.Dot(place, right), Vector3.Dot(place, up));
        }

        Vector2 along = LongSide(corners);
        Vector2 least = new(float.MaxValue);
        Vector2 most = new(float.MinValue);
        for (int i = 0; i < corners.Length; i++)
        {
            corners[i] = new Vector2((corners[i].X * along.Y) - (corners[i].Y * along.X), Vector2.Dot(corners[i], along));
            least = Vector2.Min(least, corners[i]);
            most = Vector2.Max(most, corners[i]);
        }

        for (int i = 0; i < corners.Length; i++)
            corners[i] -= least;
        return new FlatPiece(triangles, corners, most - least, _details[triangles[0]]);
    }

    /// <summary>The direction of the longer side of the smallest rectangle round some places.</summary>
    private static Vector2 LongSide(Vector2[] places)
    {
        List<Vector2> hull = Hull(places);
        Vector2 best = Vector2.UnitY;
        double smallest = double.MaxValue;
        for (int i = 0; i < hull.Count; i++)
        {
            Vector2 side = hull[(i + 1) % hull.Count] - hull[i];
            if (side.Length() <= 0)
                continue;
            side = Vector2.Normalize(side);
            var other = new Vector2(-side.Y, side.X);
            (double least, double most, double low, double high) = (
                double.MaxValue,
                double.MinValue,
                double.MaxValue,
                double.MinValue
            );
            foreach (Vector2 place in hull)
            {
                double along = Vector2.Dot(place, side);
                double across = Vector2.Dot(place, other);
                (least, most) = (Math.Min(least, along), Math.Max(most, along));
                (low, high) = (Math.Min(low, across), Math.Max(high, across));
            }

            double area = (most - least) * (high - low);
            if (area < smallest)
                (smallest, best) = (area, most - least >= high - low ? side : other);
        }

        return best;
    }

    /// <summary>The outermost of some places, one after the other round them.</summary>
    private static List<Vector2> Hull(Vector2[] places)
    {
        Vector2[] sorted = [.. places.Distinct().OrderBy(place => place.X).ThenBy(place => place.Y)];
        var hull = new List<Vector2>();
        for (int half = 0; half < 2; half++)
        {
            int start = hull.Count;
            foreach (Vector2 place in sorted)
            {
                while (hull.Count >= start + 2 && !IsLeft(hull[^2], hull[^1], place))
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(place);
            }

            if (hull.Count > 1)
                hull.RemoveAt(hull.Count - 1);
            Array.Reverse(sorted);
        }

        return hull;

        static bool IsLeft(Vector2 a, Vector2 b, Vector2 c) =>
            (((double)b.X - a.X) * ((double)c.Y - a.Y)) - (((double)b.Y - a.Y) * ((double)c.X - a.X)) > 0;
    }

    /// <summary>For every triangle those that share an edge with it, one after the other, and where each one's begin.</summary>
    private static (int[] First, int[] Beside) Neighbours(int[] points, CancellationToken cancellationToken)
    {
        var edges = new long[points.Length];
        var owners = new int[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            int a = points[i];
            int b = points[i - (i % 3) + ((i + 1) % 3)];
            edges[i] = ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
            owners[i] = i / 3;
        }

        Array.Sort(edges, owners);
        cancellationToken.ThrowIfCancellationRequested();
        var pairs = new List<(int A, int B)>(points.Length / 2);
        for (int from = 0; from < edges.Length; )
        {
            int to = from + 1;
            while (to < edges.Length && edges[to] == edges[from])
                to++;
            Array.Sort(owners, from, to - from);
            // An edge of many triangles joins them as a chain does.
            for (int i = from + 1; i < to; i++)
                if (owners[i] != owners[i - 1])
                    pairs.Add((owners[i - 1], owners[i]));
            from = to;
        }

        var first = new int[(points.Length / 3) + 1];
        foreach ((int a, int b) in pairs)
        {
            first[a + 1]++;
            first[b + 1]++;
        }

        for (int i = 1; i < first.Length; i++)
            first[i] += first[i - 1];
        int[] next = [.. first];
        var beside = new int[pairs.Count * 2];
        foreach ((int a, int b) in pairs)
        {
            beside[next[a]++] = b;
            beside[next[b]++] = a;
        }

        return (first, beside);
    }
}
