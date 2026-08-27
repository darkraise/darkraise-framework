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
        RequireFinite(a);
        RequireFinite(b);
        RequireFinite(c);
        RequireFinite(d);

        bool abIsPoint = SamePoint(a, b);
        bool cdIsPoint = SamePoint(c, d);
        if (abIsPoint && cdIsPoint)
            return SamePoint(a, c) ? SegmentIntersectionKind.SharedEndpoint : SegmentIntersectionKind.None;
        if (abIsPoint)
            return ClassifyPointSegment(a, c, d);
        if (cdIsPoint)
            return ClassifyPointSegment(c, a, b);

        int abc = Orientation(a, b, c);
        int abd = Orientation(a, b, d);
        int cda = Orientation(c, d, a);
        int cdb = Orientation(c, d, b);
        bool collinear = abc == 0 && abd == 0 && cda == 0 && cdb == 0;

        if (collinear)
            return ClassifyCollinear(a, b, c, d);

        if (abc == -abd && abc != 0 && cda == -cdb && cda != 0)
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
        double a0 = useX ? a.X : a.Y;
        double a1 = useX ? b.X : b.Y;
        double c0 = useX ? c.X : c.Y;
        double c1 = useX ? d.X : d.Y;
        double overlapStart = Math.Max(Math.Min(a0, a1), Math.Min(c0, c1));
        double overlapEnd = Math.Min(Math.Max(a0, a1), Math.Max(c0, c1));

        if (overlapEnd < overlapStart - Epsilon)
            return SegmentIntersectionKind.None;

        if (overlapEnd > overlapStart + Epsilon)
            return SegmentIntersectionKind.CollinearOverlap;

        if (SamePoint(a, c) || SamePoint(a, d) || SamePoint(b, c) || SamePoint(b, d))
            return SegmentIntersectionKind.SharedEndpoint;

        return OnSegment(a, b, c) || OnSegment(a, b, d) || OnSegment(c, d, a) || OnSegment(c, d, b)
            ? SegmentIntersectionKind.EndpointOnInterior
            : SegmentIntersectionKind.None;
    }

    private static bool OnSegment(GraphPoint a, GraphPoint b, GraphPoint point) =>
        Orientation(a, b, point) == 0
        && point.X >= MathF.Min(a.X, b.X) - Epsilon
        && point.X <= MathF.Max(a.X, b.X) + Epsilon
        && point.Y >= MathF.Min(a.Y, b.Y) - Epsilon
        && point.Y <= MathF.Max(a.Y, b.Y) + Epsilon;

    private static SegmentIntersectionKind ClassifyPointSegment(GraphPoint point, GraphPoint a, GraphPoint b)
    {
        if (!OnSegment(a, b, point))
            return SegmentIntersectionKind.None;

        return SamePoint(point, a) || SamePoint(point, b)
            ? SegmentIntersectionKind.SharedEndpoint
            : SegmentIntersectionKind.EndpointOnInterior;
    }

    // Compare perpendicular distance to the shared graph-coordinate epsilon. Raw cross-product
    // tolerance is scale dependent: it made remote tiny parallel segments look collinear while
    // rejecting long segments whose separation was within the coordinate tolerance.
    private static int Orientation(GraphPoint a, GraphPoint b, GraphPoint point)
    {
        double deltaX = (double)b.X - a.X;
        double deltaY = (double)b.Y - a.Y;
        double pointX = (double)point.X - a.X;
        double pointY = (double)point.Y - a.Y;
        double cross = (deltaX * pointY) - (deltaY * pointX);
        double tolerance = Epsilon * Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
        if (Math.Abs(cross) <= tolerance)
            return 0;

        return cross < 0d ? -1 : 1;
    }

    private static void RequireFinite(GraphPoint point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
            throw new ArgumentException("Segment endpoints must be finite.");
    }

    private static bool SamePoint(GraphPoint a, GraphPoint b) =>
        MathF.Abs(a.X - b.X) <= Epsilon && MathF.Abs(a.Y - b.Y) <= Epsilon;

}
