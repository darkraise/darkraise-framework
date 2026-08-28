namespace Darkraise.Win32UI.Layout.Graph;

using System.Numerics;
using Darkraise.Win32UI.Controls;

internal enum SegmentIntersectionKind
{
    None,
    SharedEndpoint,
    EndpointOnInterior,
    Proper,
    CollinearOverlap,
}

/// <summary>
/// Canonical exact identity for one physical point contact. The display point may be a nearby
/// binary32 representative, so it is deliberately not part of equality or hashing.
/// </summary>
internal readonly record struct ExactContactIdentity(ExactRational X, ExactRational Y);

internal readonly record struct GraphContact(GraphPoint At, ExactContactIdentity Identity);

internal readonly struct ExactRational : IEquatable<ExactRational>
{
    internal ExactRational(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero)
            throw new DivideByZeroException();
        if (denominator.Sign < 0)
        {
            numerator = -numerator;
            denominator = -denominator;
        }
        if (numerator.IsZero)
        {
            Numerator = BigInteger.Zero;
            Denominator = BigInteger.One;
            return;
        }

        BigInteger divisor = BigInteger.GreatestCommonDivisor(BigInteger.Abs(numerator), denominator);
        Numerator = numerator / divisor;
        Denominator = denominator / divisor;
    }

    internal BigInteger Numerator { get; }

    internal BigInteger Denominator { get; }

    public bool Equals(ExactRational other) =>
        Numerator == other.Numerator && Denominator == other.Denominator;

    public override bool Equals(object? obj) => obj is ExactRational other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Numerator, Denominator);

    public static ExactRational operator +(ExactRational left, ExactRational right) => new(
        (left.Numerator * right.Denominator) + (right.Numerator * left.Denominator),
        left.Denominator * right.Denominator);

    public static ExactRational operator *(ExactRational left, ExactRational right) => new(
        left.Numerator * right.Numerator,
        left.Denominator * right.Denominator);

    public static ExactRational operator /(ExactRational left, ExactRational right) => new(
        left.Numerator * right.Denominator,
        left.Denominator * right.Numerator);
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
        bool sharedEndpoint = HasSharedEndpoint(a, b, c, d);
        if ((abIsPoint || cdIsPoint) && sharedEndpoint)
            return SegmentIntersectionKind.SharedEndpoint;
        if (abIsPoint && cdIsPoint)
            return SegmentIntersectionKind.None;
        if (abIsPoint)
            return ClassifyPointSegment(Midpoint(a, b), c, d);
        if (cdIsPoint)
            return ClassifyPointSegment(Midpoint(c, d), a, b);

        int abc = Orientation(a, b, c);
        int abd = Orientation(a, b, d);
        int cda = Orientation(c, d, a);
        int cdb = Orientation(c, d, b);
        bool collinear = abc == 0 && abd == 0 && cda == 0 && cdb == 0;

        if (collinear)
            return ClassifyCollinear(a, b, c, d);

        if (abc == -abd && abc != 0 && cda == -cdb && cda != 0)
            return SegmentIntersectionKind.Proper;

        if (sharedEndpoint)
            return SegmentIntersectionKind.SharedEndpoint;

        bool endpointOnOther = OnSegment(a, b, c) || OnSegment(a, b, d) || OnSegment(c, d, a) || OnSegment(c, d, b);
        if (!endpointOnOther)
            return SegmentIntersectionKind.None;

        return SegmentIntersectionKind.EndpointOnInterior;
    }

    /// <summary>
    /// Returns the deterministic physical contact represented by a point intersection. Direction
    /// and segment permutation do not affect the result. Proper intersections use the exact dyadic
    /// determinant of the binary32 inputs. Exact parameters prove a Proper contact is strictly
    /// interior even when no binary32 point can represent that fact. If final rounding collapses
    /// the contact onto a segment boundary, the nearest finite strict-interior representation in a
    /// bounded symmetric neighbourhood is preferred; if none exists, the nearest canonical finite
    /// non-endpoint display representative is used. Endpoint contacts return the canonical endpoint
    /// accepted by the same epsilon-aware predicate as <see cref="IntersectSegments"/>.
    /// </summary>
    internal static GraphPoint ContactPoint(
        GraphPoint a,
        GraphPoint b,
        GraphPoint c,
        GraphPoint d,
        SegmentIntersectionKind kind) => CalculateContact(a, b, c, d, kind).At;

    /// <summary>
    /// Returns both the finite display representative and the normalized exact rational identity
    /// used for contact cardinality. Reversing either segment or swapping the segment pair preserves
    /// both values.
    /// </summary>
    internal static GraphContact Contact(
        GraphPoint a,
        GraphPoint b,
        GraphPoint c,
        GraphPoint d,
        SegmentIntersectionKind kind)
    {
        ContactCalculation contact = CalculateContact(a, b, c, d, kind);
        if (!contact.HasSupportingLine)
        {
            return new GraphContact(
                contact.At,
                new ExactContactIdentity(
                    ToRational(Dyadic.FromFloat(contact.At.X)),
                    ToRational(Dyadic.FromFloat(contact.At.Y))));
        }

        ExactRational parameter = ToRational(contact.TNumerator) / ToRational(contact.Denominator);
        ExactRational exactX = ToRational(contact.OriginX) + (ToRational(contact.DirectionX) * parameter);
        ExactRational exactY = ToRational(contact.OriginY) + (ToRational(contact.DirectionY) * parameter);
        return new GraphContact(contact.At, new ExactContactIdentity(exactX, exactY));
    }

    private static ContactCalculation CalculateContact(
        GraphPoint a,
        GraphPoint b,
        GraphPoint c,
        GraphPoint d,
        SegmentIntersectionKind kind)
    {
        if (kind is not (SegmentIntersectionKind.Proper or SegmentIntersectionKind.EndpointOnInterior))
            throw new ArgumentOutOfRangeException(nameof(kind));
        RequireFinite(a);
        RequireFinite(b);
        RequireFinite(c);
        RequireFinite(d);

        if (ComparePoint(a, b) > 0)
            (a, b) = (b, a);
        if (ComparePoint(c, d) > 0)
            (c, d) = (d, c);
        if (CompareSegment(a, b, c, d) > 0)
            (a, b, c, d) = (c, d, a, b);

        if (kind == SegmentIntersectionKind.EndpointOnInterior)
        {
            GraphPoint[] endpoints =
            [
                .. new[] { a, b }.Where(point => OnSegment(c, d, point)),
                .. new[] { c, d }.Where(point => OnSegment(a, b, point)),
            ];
            if (endpoints.Length > 0)
            {
                GraphPoint endpoint = endpoints.OrderBy(point => point.X).ThenBy(point => point.Y).First();
                return new ContactCalculation(endpoint, default, default, default, default, default, default, false);
            }
        }

        Dyadic originX = Dyadic.FromFloat(a.X);
        Dyadic originY = Dyadic.FromFloat(a.Y);
        Dyadic rx = Dyadic.FromFloat(b.X) - Dyadic.FromFloat(a.X);
        Dyadic ry = Dyadic.FromFloat(b.Y) - Dyadic.FromFloat(a.Y);
        Dyadic sx = Dyadic.FromFloat(d.X) - Dyadic.FromFloat(c.X);
        Dyadic sy = Dyadic.FromFloat(d.Y) - Dyadic.FromFloat(c.Y);
        Dyadic qx = Dyadic.FromFloat(c.X) - Dyadic.FromFloat(a.X);
        Dyadic qy = Dyadic.FromFloat(c.Y) - Dyadic.FromFloat(a.Y);
        Dyadic denominator = (rx * sy) - (ry * sx);
        if (denominator.Sign == 0)
            throw new InvalidOperationException("A point intersection has no unique supporting-line contact.");
        Dyadic tNumerator = (qx * sy) - (qy * sx);
        double t = Dyadic.Divide(tNumerator, denominator);
        double exactX = (double)a.X + (t * ((double)b.X - a.X));
        double exactY = (double)a.Y + (t * ((double)b.Y - a.Y));
        var contact = new GraphPoint((float)exactX, (float)exactY);
        RequireFinite(contact);
        if (kind == SegmentIntersectionKind.Proper
            && (!HasStrictlyInteriorProjection(contact, a, b)
                || !HasStrictlyInteriorProjection(contact, c, d)))
        {
            Dyadic uNumerator = (qx * ry) - (qy * rx);
            if (!IsStrictUnitRatio(tNumerator, denominator)
                || !IsStrictUnitRatio(uNumerator, denominator))
            {
                throw new InvalidOperationException("A Proper intersection must have exact interior parameters.");
            }
            contact = ClosestRepresentableContact(contact, exactX, exactY, a, b, c, d);
        }
        return new ContactCalculation(contact, originX, originY, rx, ry, tNumerator, denominator, true);
    }

    private static ExactRational ToRational(Dyadic value) => value.Exponent >= 0
        ? new ExactRational(value.Significand << value.Exponent, BigInteger.One)
        : new ExactRational(value.Significand, BigInteger.One << -value.Exponent);

    private static GraphPoint ClosestRepresentableContact(
        GraphPoint rounded,
        double exactX,
        double exactY,
        GraphPoint a,
        GraphPoint b,
        GraphPoint c,
        GraphPoint d)
    {
        IReadOnlyList<float> xs = RepresentableNeighbourhood(rounded.X);
        IReadOnlyList<float> ys = RepresentableNeighbourhood(rounded.Y);
        GraphPoint? closestInterior = null;
        GraphPoint? closestDisplay = null;
        double interiorDistance = double.PositiveInfinity;
        double displayDistance = double.PositiveInfinity;
        foreach (float x in xs)
        {
            foreach (float y in ys)
            {
                var candidate = new GraphPoint(x, y);
                if (!float.IsFinite(x)
                    || !float.IsFinite(y)
                    || candidate == a
                    || candidate == b
                    || candidate == c
                    || candidate == d)
                {
                    continue;
                }

                double dx = (double)x - exactX;
                double dy = (double)y - exactY;
                double distance = (dx * dx) + (dy * dy);
                SelectCloser(candidate, distance, ref closestDisplay, ref displayDistance);
                if (HasStrictlyInteriorProjection(candidate, a, b)
                    && HasStrictlyInteriorProjection(candidate, c, d))
                {
                    SelectCloser(candidate, distance, ref closestInterior, ref interiorDistance);
                }
            }
        }

        return closestInterior
            ?? closestDisplay
            ?? throw new InvalidOperationException("A Proper contact has no finite non-endpoint display representative.");
    }

    private static IReadOnlyList<float> RepresentableNeighbourhood(float value)
    {
        // Two steps are a proof-derived constant bound, not a routing search limit: even when
        // value is float.MaxValue (or -float.MaxValue), three finite values remain on each axis.
        // Their nine pairs cannot all be the four excluded segment endpoints.
        const int radius = 2;
        var values = new List<float>((radius * 2) + 1) { value };
        float lower = value;
        float upper = value;
        for (int step = 0; step < radius; step++)
        {
            lower = MathF.BitDecrement(lower);
            upper = MathF.BitIncrement(upper);
            if (float.IsFinite(lower))
                values.Add(lower);
            if (float.IsFinite(upper))
                values.Add(upper);
        }
        return values;
    }

    private static void SelectCloser(
        GraphPoint candidate,
        double distance,
        ref GraphPoint? closest,
        ref double closestDistance)
    {
        if (distance < closestDistance
            || (distance == closestDistance
                && (closest is null || ComparePoint(candidate, closest.Value) < 0)))
        {
            closest = candidate;
            closestDistance = distance;
        }
    }

    private static bool IsStrictUnitRatio(Dyadic numerator, Dyadic denominator)
    {
        var zero = new Dyadic(BigInteger.Zero, 0);
        return denominator.Sign > 0
            ? numerator.CompareTo(zero) > 0 && numerator.CompareTo(denominator) < 0
            : numerator.CompareTo(zero) < 0 && numerator.CompareTo(denominator) > 0;
    }

    private static bool HasStrictlyInteriorProjection(GraphPoint point, GraphPoint a, GraphPoint b)
    {
        double dx = (double)b.X - a.X;
        double dy = (double)b.Y - a.Y;
        double parameter = ((((double)point.X - a.X) * dx) + (((double)point.Y - a.Y) * dy))
            / ((dx * dx) + (dy * dy));
        return parameter > 0d && parameter < 1d;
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
        double minX = Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X));
        double maxX = Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X));
        double minY = Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
        double maxY = Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));
        // Choose from the combined pair, with X as the deterministic exact-tie winner. Choosing
        // from only the caller's first segment made pair swapping change overlap classification.
        bool useX = maxX - minX >= maxY - minY;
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

    private static SegmentIntersectionKind ClassifyPointSegment(GraphPoint point, GraphPoint a, GraphPoint b) =>
        OnSegment(a, b, point)
            ? SegmentIntersectionKind.EndpointOnInterior
            : SegmentIntersectionKind.None;

    private static GraphPoint Midpoint(GraphPoint a, GraphPoint b) => new(
        (float)(((double)a.X + b.X) / 2d),
        (float)(((double)a.Y + b.Y) / 2d));

    // Compare perpendicular distance to the shared graph-coordinate epsilon. Raw cross-product
    // tolerance is scale dependent: it made remote tiny parallel segments look collinear while
    // rejecting long segments whose separation was within the coordinate tolerance.
    private static int Orientation(GraphPoint a, GraphPoint b, GraphPoint point)
    {
        int direction = 1;
        if (ComparePoint(a, b) > 0)
        {
            (a, b) = (b, a);
            direction = -1;
        }

        double deltaX = (double)b.X - a.X;
        double deltaY = (double)b.Y - a.Y;
        double pointX = (double)point.X - a.X;
        double pointY = (double)point.Y - a.Y;
        double left = deltaX * pointY;
        double right = deltaY * pointX;
        double cross = left - right;
        double tolerance = Epsilon * Math.Sqrt((deltaX * deltaX) + (deltaY * deltaY));
        double absoluteCross = Math.Abs(cross);

        // For binary64 round-to-nearest, Shewchuk's orient2d first-stage bound
        // (3 + 16u)u(|left| + |right|) encloses subtraction/product error, including the
        // coordinate differences. The length path needs five basic operations and sqrt; 16u is
        // a conservative relative enclosure. Only values separated from both intervals are used.
        const double unitRoundoff = 1.1102230246251565e-16; // 2^-53
        double crossError = ((3d + (16d * unitRoundoff)) * unitRoundoff)
            * (Math.Abs(left) + Math.Abs(right));
        double toleranceError = 16d * unitRoundoff * tolerance;
        double guard = crossError + toleranceError;
        if (absoluteCross < tolerance - guard)
            return 0;
        if (absoluteCross > tolerance + guard)
            return (cross < 0d ? -1 : 1) * direction;

        return ExactOrientation(a, b, point) * direction;
    }

    private static int ExactOrientation(GraphPoint a, GraphPoint b, GraphPoint point)
    {
        Dyadic deltaX = Dyadic.FromFloat(b.X) - Dyadic.FromFloat(a.X);
        Dyadic deltaY = Dyadic.FromFloat(b.Y) - Dyadic.FromFloat(a.Y);
        Dyadic pointX = Dyadic.FromFloat(point.X) - Dyadic.FromFloat(a.X);
        Dyadic pointY = Dyadic.FromFloat(point.Y) - Dyadic.FromFloat(a.Y);
        Dyadic cross = (deltaX * pointY) - (deltaY * pointX);
        Dyadic epsilon = Dyadic.FromFloat(Epsilon);
        Dyadic thresholdSquared = (epsilon * epsilon)
            * ((deltaX * deltaX) + (deltaY * deltaY));
        return (cross * cross) <= thresholdSquared ? 0 : cross.Sign;
    }

    private static int ComparePoint(GraphPoint first, GraphPoint second)
    {
        int x = first.X.CompareTo(second.X);
        return x != 0 ? x : first.Y.CompareTo(second.Y);
    }

    private static int CompareSegment(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d)
    {
        int start = ComparePoint(a, c);
        return start != 0 ? start : ComparePoint(b, d);
    }

    private static void RequireFinite(GraphPoint point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
            throw new ArgumentException("Segment endpoints must be finite.");
    }

    private static bool SamePoint(GraphPoint a, GraphPoint b) =>
        MathF.Abs(a.X - b.X) <= Epsilon && MathF.Abs(a.Y - b.Y) <= Epsilon;

    private static bool HasSharedEndpoint(GraphPoint a, GraphPoint b, GraphPoint c, GraphPoint d) =>
        SamePoint(a, c) || SamePoint(a, d) || SamePoint(b, c) || SamePoint(b, d);

    private readonly record struct Dyadic(BigInteger Significand, int Exponent) : IComparable<Dyadic>
    {
        public int Sign => Significand.Sign;

        public static double Divide(Dyadic numerator, Dyadic denominator)
        {
            if (denominator.Significand.IsZero)
                throw new DivideByZeroException();
            if (numerator.Significand.IsZero)
                return 0d;

            const int retainedBits = 60;
            int numeratorShift = Math.Max(0, checked((int)BigInteger.Abs(numerator.Significand).GetBitLength()) - retainedBits);
            int denominatorShift = Math.Max(0, checked((int)BigInteger.Abs(denominator.Significand).GetBitLength()) - retainedBits);
            double numeratorMantissa = (double)(numerator.Significand >> numeratorShift);
            double denominatorMantissa = (double)(denominator.Significand >> denominatorShift);
            int exponent = checked(
                numerator.Exponent + numeratorShift - denominator.Exponent - denominatorShift);
            return Math.ScaleB(numeratorMantissa / denominatorMantissa, exponent);
        }

        public static Dyadic FromFloat(float value)
        {
            int bits = BitConverter.SingleToInt32Bits(value);
            bool negative = bits < 0;
            int exponentBits = (bits >> 23) & 0xff;
            int fraction = bits & 0x7fffff;
            if (exponentBits == 0 && fraction == 0)
                return new(BigInteger.Zero, 0);

            BigInteger significand = exponentBits == 0
                ? fraction
                : (1 << 23) | fraction;
            if (negative)
                significand = -significand;
            return new(significand, exponentBits == 0 ? -149 : exponentBits - 150);
        }

        public int CompareTo(Dyadic other)
        {
            int exponent = Math.Min(Exponent, other.Exponent);
            BigInteger left = Significand << (Exponent - exponent);
            BigInteger right = other.Significand << (other.Exponent - exponent);
            return left.CompareTo(right);
        }

        public static Dyadic operator +(Dyadic left, Dyadic right)
        {
            int exponent = Math.Min(left.Exponent, right.Exponent);
            return new(
                (left.Significand << (left.Exponent - exponent))
                    + (right.Significand << (right.Exponent - exponent)),
                exponent);
        }

        public static Dyadic operator -(Dyadic left, Dyadic right) => left + -right;
        public static Dyadic operator -(Dyadic value) => new(-value.Significand, value.Exponent);
        public static Dyadic operator *(Dyadic left, Dyadic right) =>
            new(left.Significand * right.Significand, left.Exponent + right.Exponent);
        public static bool operator <=(Dyadic left, Dyadic right) => left.CompareTo(right) <= 0;
        public static bool operator >=(Dyadic left, Dyadic right) => left.CompareTo(right) >= 0;
    }

    private readonly record struct ContactCalculation(
        GraphPoint At,
        Dyadic OriginX,
        Dyadic OriginY,
        Dyadic DirectionX,
        Dyadic DirectionY,
        Dyadic TNumerator,
        Dyadic Denominator,
        bool HasSupportingLine);
}
