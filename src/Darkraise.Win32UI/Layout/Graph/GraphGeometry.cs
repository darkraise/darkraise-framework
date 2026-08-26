namespace Darkraise.Win32UI.Layout.Graph;

using Darkraise.Win32UI.Controls;

internal enum SegmentIntersectionKind
{
    None,
    SharedEndpoint,
    EndpointOnInterior,
    Proper,
    CollinearOverlap,
}

/// <summary>Exact graph-space predicates used after broad-phase candidate filtering.</summary>
internal static class GraphGeometry
{
    /// <summary>One tolerance for all graph geometry predicates; tangencies within it intersect.</summary>
    internal const float Epsilon = 1e-4f;

    /// <summary>Returns whether a segment touches or enters an axis-aligned rectangle.</summary>
    public static bool SegmentIntersectsRect(GraphPoint a, GraphPoint b, GraphRect rect)
    {
        float minX = MathF.Min(rect.X, rect.Right);
        float maxX = MathF.Max(rect.X, rect.Right);
        float minY = MathF.Min(rect.Y, rect.Bottom);
        float maxY = MathF.Max(rect.Y, rect.Bottom);
        float t0 = 0f;
        float t1 = 1f;

        return Clip(a.X, b.X - a.X, minX, maxX, ref t0, ref t1)
            && Clip(a.Y, b.Y - a.Y, minY, maxY, ref t0, ref t1);
    }

    /// <summary>Classifies the intersection of two closed line segments.</summary>
    public static SegmentIntersectionKind IntersectSegments(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        float abc = Cross(a, b, c);
        float abd = Cross(a, b, d);
        float cda = Cross(c, d, a);
        float cdb = Cross(c, d, b);
        bool collinear = NearZero(abc) && NearZero(abd) && NearZero(cda) && NearZero(cdb);

        if (collinear)
            return ClassifyCollinear(a, b, c, d);

        if (Opposite(abc, abd) && Opposite(cda, cdb))
            return SegmentIntersectionKind.Proper;

        bool endpointOnOther = OnSegment(a, b, c) || OnSegment(a, b, d) || OnSegment(c, d, a) || OnSegment(c, d, b);
        if (!endpointOnOther)
            return SegmentIntersectionKind.None;

        return SamePoint(a, c) || SamePoint(a, d) || SamePoint(b, c) || SamePoint(b, d)
            ? SegmentIntersectionKind.SharedEndpoint
            : SegmentIntersectionKind.EndpointOnInterior;
    }

    /// <summary>Returns whether any segment of a polyline touches or enters a rectangle.</summary>
    public static bool PolylineIntersectsRect(IReadOnlyList<GraphPoint> points, GraphRect rect)
    {
        if (points.Count == 0)
            return false;

        if (points.Count == 1)
            return SegmentIntersectsRect(points[0], points[0], rect);

        for (int i = 1; i < points.Count; i++)
            if (SegmentIntersectsRect(points[i - 1], points[i], rect))
                return true;

        return false;
    }

    /// <summary>Lists every intersecting segment pair in deterministic source-segment then target-segment order.</summary>
    public static IReadOnlyList<(int A, int B, SegmentIntersectionKind Kind)> PolylineIntersections(
        IReadOnlyList<GraphPoint> a,
        IReadOnlyList<GraphPoint> b)
    {
        var intersections = new List<(int A, int B, SegmentIntersectionKind Kind)>();
        for (int ai = 1; ai < a.Count; ai++)
        {
            for (int bi = 1; bi < b.Count; bi++)
            {
                SegmentIntersectionKind kind = IntersectSegments(a[ai - 1], a[ai], b[bi - 1], b[bi]);
                if (kind != SegmentIntersectionKind.None)
                    intersections.Add((ai - 1, bi - 1, kind));
            }
        }

        return intersections;
    }

    private static bool Clip(float origin, float delta, float minimum, float maximum, ref float t0, ref float t1)
    {
        if (MathF.Abs(delta) <= Epsilon)
            return origin >= minimum - Epsilon && origin <= maximum + Epsilon;

        float near = (minimum - origin) / delta;
        float far = (maximum - origin) / delta;
        if (near > far)
            (near, far) = (far, near);

        t0 = MathF.Max(t0, near);
        t1 = MathF.Min(t1, far);
        return t0 <= t1 + Epsilon;
    }

    private static SegmentIntersectionKind ClassifyCollinear(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        bool useX = MathF.Abs(b.X - a.X) >= MathF.Abs(b.Y - a.Y);
        float a0 = useX ? a.X : a.Y;
        float a1 = useX ? b.X : b.Y;
        float c0 = useX ? c.X : c.Y;
        float c1 = useX ? d.X : d.Y;
        float overlapStart = MathF.Max(MathF.Min(a0, a1), MathF.Min(c0, c1));
        float overlapEnd = MathF.Min(MathF.Max(a0, a1), MathF.Max(c0, c1));

        if (overlapEnd < overlapStart - Epsilon)
            return SegmentIntersectionKind.None;

        return overlapEnd <= overlapStart + Epsilon
            ? SegmentIntersectionKind.SharedEndpoint
            : SegmentIntersectionKind.CollinearOverlap;
    }

    private static bool OnSegment(GraphPoint a, GraphPoint b, GraphPoint point) =>
        NearZero(Cross(a, b, point))
        && point.X >= MathF.Min(a.X, b.X) - Epsilon
        && point.X <= MathF.Max(a.X, b.X) + Epsilon
        && point.Y >= MathF.Min(a.Y, b.Y) - Epsilon
        && point.Y <= MathF.Max(a.Y, b.Y) + Epsilon;

    private static bool Opposite(float a, float b) =>
        (a > Epsilon && b < -Epsilon) || (a < -Epsilon && b > Epsilon);

    private static bool NearZero(float value) => MathF.Abs(value) <= Epsilon;

    private static bool SamePoint(GraphPoint a, GraphPoint b) =>
        MathF.Abs(a.X - b.X) <= Epsilon && MathF.Abs(a.Y - b.Y) <= Epsilon;

    private static float Cross(GraphPoint a, GraphPoint b, GraphPoint c) =>
        ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
}
