using System.Numerics;

namespace Darkraise.Models.Polygons;

/// <summary>
/// Rounds normals to two angles of 16 bits, counted from the mesh's own normal at the point, as modelling programs do that
/// keep edited normals small. A ray that grazes an edge is decided by the last digits of the normal it is turned by, so
/// only with the same rounding does shade come out as such a program would have it.
/// </summary>
/// <remarks>
/// The first angle is the tilt away from the own normal, in steps of the mean angle between that normal and the edges
/// at the point. The second goes round the normal, from the edge the point's first face leaves by, in steps of the whole
/// turn or, at a border, of the part the faces take up. The cosines are taken in single precision and turned back by a
/// cubic, on purpose: near a flat tilt that decides which step comes out.
/// </remarks>
internal static class NormalRounding
{
    private const float Steps = short.MaxValue;

    // Two directions whose parts differ by less than this are taken as one.
    private const float Same = 1e-4f;

    /// <summary>Rounds <paramref name="wanted"/>, a normal for each point, in place.</summary>
    /// <param name="graph">The faces.</param>
    /// <param name="points">The points.</param>
    /// <param name="own">The mesh's own normal at each point.</param>
    /// <param name="wanted">The normals to round.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    public static void Round(
        FaceGraph graph,
        ReadOnlySpan<Vector3> points,
        Double3[] own,
        Double3[] wanted,
        CancellationToken cancellationToken
    )
    {
        (int[] first, (int Next, int Previous)[] ways) = WaysAt(graph);
        var fan = new List<int>();
        for (int point = 0; point < wanted.Length; point++)
        {
            if ((point & 0xFFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<(int Next, int Previous)> here = ways.AsSpan(first[point]..first[point + 1]);
            // Where faces make no single fan there is no edge to count from; such a point keeps its normal.
            if (TryFan(here, fan, out bool closed))
                wanted[point] = Rounded(points, point, fan, closed, own[point].ToSingle(), wanted[point].ToSingle());
        }
    }

    private static Double3 Rounded(
        ReadOnlySpan<Vector3> points,
        int point,
        List<int> fan,
        bool closed,
        Vector3 own,
        Vector3 wanted
    )
    {
        wanted /= wanted.Length();
        var normal = new Double3(own);
        Vector3 apart = Vector3.Abs(wanted - own);
        if (!(MathF.Max(apart.X, MathF.Max(apart.Y, apart.Z)) >= Same))
            return normal;

        double mean = 0;
        var at = new Double3(points[point]);
        foreach (int other in fan)
            mean += Angle((new Double3(points[other]) - at).Unit(), normal);
        mean /= fan.Count;
        Double3 from = Flat(new Double3(points[fan[0]]) - at, normal);
        Double3 across = Double3.Cross(normal, from);
        double whole = closed ? Math.Tau : Around(Flat(new Double3(points[fan[^1]]) - at, normal), from, across);
        double tilt = Rounded(CubicAngle(Dot(own, wanted)), mean);
        double turn = Rounded(Around(Flat(new Double3(wanted), normal), from, across), whole);

        (double sinTilt, double cosTilt) = Math.SinCos(tilt);
        (double sinTurn, double cosTurn) = Math.SinCos(turn);
        return (normal * cosTilt) + (((from * cosTurn) + (across * sinTurn)) * sinTilt);
    }

    /// <summary>An angle in steps of a part of the turn, and beyond that part in steps of the rest.</summary>
    private static double Rounded(double angle, double part) =>
        angle <= part
            ? Math.Round(angle / part * Steps) / Steps * part
            : Math.Tau - (Math.Round((Math.Tau - angle) / (Math.Tau - part) * Steps) / Steps * (Math.Tau - part));

    /// <summary>
    /// The points around <paramref name="fan"/>'s middle in the order of its faces, from the first corner's next point or,
    /// at a border, from where the faces begin. A closed fan has its first point once.
    /// </summary>
    private static bool TryFan(ReadOnlySpan<(int Next, int Previous)> ways, List<int> fan, out bool closed)
    {
        fan.Clear();
        closed = true;
        if (ways.Length == 0)
            return false;
        int start = ways[0].Next;
        foreach ((int next, _) in ways)
        {
            if (Find(ways, next, byNext: false) >= 0)
                continue;
            if (!closed)
                return false;
            closed = false;
            start = next;
        }

        fan.Add(start);
        for (int step = 0; step < ways.Length; step++)
        {
            int face = Find(ways, fan[^1], byNext: true);
            if (face < 0)
                return false;
            fan.Add(ways[face].Previous);
            if (step < ways.Length - 1 && fan[^1] == start)
                return false;
        }

        if (closed)
            fan.RemoveAt(fan.Count - 1);
        return true;
    }

    /// <summary>The only face that has a point on this side; less than 0 when none or two have it.</summary>
    private static int Find(ReadOnlySpan<(int Next, int Previous)> ways, int point, bool byNext)
    {
        int found = -1;
        for (int i = 0; i < ways.Length; i++)
        {
            if ((byNext ? ways[i].Next : ways[i].Previous) != point)
                continue;
            if (byNext && found >= 0)
                return -1;
            found = i;
        }

        return found;
    }

    /// <summary>For each point its corners in their order, each with the next and the previous point of its face.</summary>
    private static (int[] First, (int Next, int Previous)[] Ways) WaysAt(FaceGraph graph)
    {
        int[] first = new int[graph.PointCount + 1];
        foreach (int point in graph.Corners)
            first[point + 1]++;
        for (int i = 0; i < graph.PointCount; i++)
            first[i + 1] += first[i];
        int[] filled = first[..^1];
        var ways = new (int, int)[graph.Corners.Length];
        int corner = 0;
        foreach (int size in graph.Sizes)
        {
            for (int i = 0; i < size; i++)
            {
                (int next, int previous) = (corner + ((i + 1) % size), corner + ((i + size - 1) % size));
                ways[filled[graph.Corners[corner + i]]++] = (graph.Corners[next], graph.Corners[previous]);
            }

            corner += size;
        }

        return (first, ways);
    }

    private static Double3 Flat(Double3 way, Double3 normal) => (way - (normal * Double3.Dot(way, normal))).Unit();

    private static double Around(Double3 way, Double3 from, Double3 across)
    {
        double angle = Math.Atan2(Double3.Dot(across, way), Double3.Dot(from, way));
        return angle < 0 ? angle + Math.Tau : angle;
    }

    private static double Angle(Double3 a, Double3 b) => Math.Acos(Math.Clamp(Double3.Dot(a, b), -1, 1));

    // Summed from X to Z and nothing else: another order gives another last bit.
    private static float Dot(Vector3 a, Vector3 b)
    {
        float sum = a.X * b.X;
        sum += a.Y * b.Y;
        return sum + (a.Z * b.Z);
    }

    /// <summary>The angle of a cosine by a cubic, good to 0.0004 radians.</summary>
    private static float CubicAngle(float cosine)
    {
        float x = MathF.Min(MathF.Abs(cosine), 1);
        float cubic = 1.5707963267f + (x * (-0.213300989f + (x * (0.077980478f + (x * -0.02164095f)))));
        float angle = MathF.Sqrt(1 - x) * cubic;
        return cosine < 0 ? MathF.PI - angle : angle;
    }
}
