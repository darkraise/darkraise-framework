namespace Darkraise.Tests.Win32UI;

using System.Numerics;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout.Graph;

/// <summary>
/// Test-only reference classifier. It evaluates finite float coordinates as exact binary rationals
/// and intentionally shares no arithmetic or orientation helper with the production predicate.
/// </summary>
internal static class ExactSegmentOracle
{
    // Every finite binary32 value is an integer multiple of 2^-149. Keeping the oracle in that
    // one fixed unit is intentionally independent from production's variable-exponent dyadics.
    private static readonly BigInteger Epsilon = FloatUnits(GraphGeometry.Epsilon);
    private static readonly BigInteger EpsilonSquared = Epsilon * Epsilon;

    public static SegmentIntersectionKind IntersectSegments(
        GraphPoint a,
        GraphPoint b,
        GraphPoint c,
        GraphPoint d)
    {
        var first = ExactSegment.From(a, b);
        var second = ExactSegment.From(c, d);
        if (IsDegenerate(first) || IsDegenerate(second))
            throw new ArgumentException("The high-dynamic oracle corpus requires nondegenerate segments.");

        bool sharedEndpoint = SamePoint(first.A, second.A)
            || SamePoint(first.A, second.B)
            || SamePoint(first.B, second.A)
            || SamePoint(first.B, second.B);
        int abc = Orientation(first.A, first.B, second.A);
        int abd = Orientation(first.A, first.B, second.B);
        int cda = Orientation(second.A, second.B, first.A);
        int cdb = Orientation(second.A, second.B, first.B);

        if (abc == 0 && abd == 0 && cda == 0 && cdb == 0)
            return ClassifyCollinear(first, second, sharedEndpoint);
        if (abc == -abd && abc != 0 && cda == -cdb && cda != 0)
            return SegmentIntersectionKind.Proper;
        if (sharedEndpoint)
            return SegmentIntersectionKind.SharedEndpoint;
        return OnSegment(first, second.A) || OnSegment(first, second.B)
            || OnSegment(second, first.A) || OnSegment(second, first.B)
                ? SegmentIntersectionKind.EndpointOnInterior
                : SegmentIntersectionKind.None;
    }

    public static bool IsNondegenerate(GraphPoint a, GraphPoint b) =>
        !IsDegenerate(ExactSegment.From(a, b));

    private static SegmentIntersectionKind ClassifyCollinear(
        ExactSegment first,
        ExactSegment second,
        bool sharedEndpoint)
    {
        BigInteger minX = Min(Min(first.A.X, first.B.X), Min(second.A.X, second.B.X));
        BigInteger maxX = Max(Max(first.A.X, first.B.X), Max(second.A.X, second.B.X));
        BigInteger minY = Min(Min(first.A.Y, first.B.Y), Min(second.A.Y, second.B.Y));
        BigInteger maxY = Max(Max(first.A.Y, first.B.Y), Max(second.A.Y, second.B.Y));
        bool useX = maxX - minX >= maxY - minY;
        BigInteger a0 = useX ? first.A.X : first.A.Y;
        BigInteger a1 = useX ? first.B.X : first.B.Y;
        BigInteger c0 = useX ? second.A.X : second.A.Y;
        BigInteger c1 = useX ? second.B.X : second.B.Y;
        BigInteger overlapStart = Max(Min(a0, a1), Min(c0, c1));
        BigInteger overlapEnd = Min(Max(a0, a1), Max(c0, c1));

        if (overlapEnd < overlapStart - Epsilon)
            return SegmentIntersectionKind.None;
        if (overlapEnd > overlapStart + Epsilon)
            return SegmentIntersectionKind.CollinearOverlap;
        if (sharedEndpoint)
            return SegmentIntersectionKind.SharedEndpoint;
        return OnSegment(first, second.A) || OnSegment(first, second.B)
            || OnSegment(second, first.A) || OnSegment(second, first.B)
                ? SegmentIntersectionKind.EndpointOnInterior
                : SegmentIntersectionKind.None;
    }

    private static int Orientation(ExactPoint a, ExactPoint b, ExactPoint point)
    {
        BigInteger deltaX = b.X - a.X;
        BigInteger deltaY = b.Y - a.Y;
        BigInteger pointX = point.X - a.X;
        BigInteger pointY = point.Y - a.Y;
        BigInteger cross = (deltaX * pointY) - (deltaY * pointX);
        BigInteger thresholdSquared = EpsilonSquared
            * ((deltaX * deltaX) + (deltaY * deltaY));
        if ((cross * cross) <= thresholdSquared)
            return 0;
        return cross.Sign;
    }

    private static bool OnSegment(ExactSegment segment, ExactPoint point) =>
        Orientation(segment.A, segment.B, point) == 0
        && point.X >= Min(segment.A.X, segment.B.X) - Epsilon
        && point.X <= Max(segment.A.X, segment.B.X) + Epsilon
        && point.Y >= Min(segment.A.Y, segment.B.Y) - Epsilon
        && point.Y <= Max(segment.A.Y, segment.B.Y) + Epsilon;

    private static bool IsDegenerate(ExactSegment segment) =>
        Abs(segment.A.X - segment.B.X) <= Epsilon
        && Abs(segment.A.Y - segment.B.Y) <= Epsilon;

    private static bool SamePoint(ExactPoint first, ExactPoint second) =>
        Abs(first.X - second.X) <= Epsilon
        && Abs(first.Y - second.Y) <= Epsilon;

    private static BigInteger Abs(BigInteger value) => BigInteger.Abs(value);
    private static BigInteger Min(BigInteger first, BigInteger second) => BigInteger.Min(first, second);
    private static BigInteger Max(BigInteger first, BigInteger second) => BigInteger.Max(first, second);

    private readonly record struct ExactSegment(ExactPoint A, ExactPoint B)
    {
        public static ExactSegment From(GraphPoint a, GraphPoint b) =>
            new(ExactPoint.From(a), ExactPoint.From(b));
    }

    private readonly record struct ExactPoint(BigInteger X, BigInteger Y)
    {
        public static ExactPoint From(GraphPoint point) =>
            new(FloatUnits(point.X), FloatUnits(point.Y));
    }

    private static BigInteger FloatUnits(float value)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value));
        int bits = BitConverter.SingleToInt32Bits(value);
        int exponentBits = (bits >> 23) & 0xff;
        int fraction = bits & 0x7fffff;
        if (exponentBits == 0 && fraction == 0)
            return BigInteger.Zero;

        BigInteger units = exponentBits == 0
            ? fraction
            : new BigInteger((1 << 23) | fraction) << (exponentBits - 1);
        return bits < 0 ? -units : units;
    }
}
