// Origin: https://github.com/linebender/tiny-skia/blob/v0.12.0/path/src/path_geometry.rs
// Version: tiny-skia-path 0.12.0, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Stroking;

internal readonly record struct Vector(double X, double Y)
{
    // Skia's SK_ScalarNearlyZero.
    internal const double NearlyZero = 1.0 / 4096;

    internal bool IsZero => X == 0 && Y == 0;

    internal bool CanNormalize => double.IsFinite(X) && double.IsFinite(Y) && !IsZero;

    internal double LengthSquared => (X * X) + (Y * Y);

    // A quarter turn clockwise, as seen with y pointing down.
    internal Vector Clockwise => new(-Y, X);

    internal Vector CounterClockwise => new(Y, -X);

    public static implicit operator Vector(PointD point) => new(point.X, point.Y);

    public static implicit operator PointD(Vector vector) => new(vector.X, vector.Y);

    public static Vector operator +(Vector a, Vector b) => new(a.X + b.X, a.Y + b.Y);

    public static Vector operator -(Vector a, Vector b) => new(a.X - b.X, a.Y - b.Y);

    public static Vector operator -(Vector a) => new(-a.X, -a.Y);

    public static Vector operator *(Vector a, double scale) => new(a.X * scale, a.Y * scale);

    internal static double Dot(Vector a, Vector b) => (a.X * b.X) + (a.Y * b.Y);

    internal static double Cross(Vector a, Vector b) => (a.X * b.Y) - (a.Y * b.X);

    internal bool TryResize(double length, out Vector resized)
    {
        double scale = length / Math.Sqrt(LengthSquared);
        resized = this * scale;
        if (resized.CanNormalize)
            return true;
        resized = default;
        return false;
    }
}

// Points, tangents and special places of Bézier curves.
internal static class Curves
{
    internal static Vector PointOnQuadratic(ReadOnlySpan<Vector> p, double t)
    {
        Vector a = p[2] - (p[1] * 2) + p[0],
            b = (p[1] - p[0]) * 2;
        return (((a * t) + b) * t) + p[0];
    }

    internal static Vector TangentOfQuadratic(ReadOnlySpan<Vector> p, double t)
    {
        // The derivative is zero at an end that the control point lies on.
        if ((t == 0 && p[0] == p[1]) || (t == 1 && p[1] == p[2]))
            return p[2] - p[0];
        Vector b = p[1] - p[0],
            a = p[2] - p[1] - b;
        return ((a * t) + b) * 2;
    }

    internal static Vector PointOnCubic(ReadOnlySpan<Vector> p, double t)
    {
        Vector a = p[3] + ((p[1] - p[2]) * 3) - p[0],
            b = (p[2] - (p[1] * 2) + p[0]) * 3,
            c = (p[1] - p[0]) * 3;
        return (((((a * t) + b) * t) + c) * t) + p[0];
    }

    internal static Vector TangentOfCubic(ReadOnlySpan<Vector> p, double t)
    {
        if ((t != 0 || p[0] != p[1]) && (t != 1 || p[2] != p[3]))
            return DerivativeOfCubic(p, t);
        Vector tangent = t == 0 ? p[2] - p[0] : p[3] - p[1];
        return tangent.IsZero ? p[3] - p[0] : tangent;
    }

    internal static Vector DerivativeOfCubic(ReadOnlySpan<Vector> p, double t)
    {
        Vector a = p[3] + ((p[1] - p[2]) * 3) - p[0],
            b = (p[2] - (p[1] * 2) + p[0]) * 2,
            c = p[1] - p[0];
        return (((a * t) + b) * t) + c;
    }

    // The curve's speed: its derivative, never replaced where it is zero.
    internal static Vector TangentAlong(ReadOnlySpan<Vector> p, double t) =>
        p.Length == 3 ? ((p[1] - p[0]) * (2 * (1 - t))) + ((p[2] - p[1]) * (2 * t)) : DerivativeOfCubic(p, t) * 3;

    // The seven control points of the two halves, the middle one shared.
    internal static void SplitCubic(ReadOnlySpan<Vector> p, double t, Span<Vector> halves)
    {
        Vector ab = Between(p[0], p[1], t),
            bc = Between(p[1], p[2], t),
            cd = Between(p[2], p[3], t);
        Vector abc = Between(ab, bc, t),
            bcd = Between(bc, cd, t);
        halves[0] = p[0];
        halves[1] = ab;
        halves[2] = abc;
        halves[3] = Between(abc, bcd, t);
        halves[4] = bcd;
        halves[5] = cd;
        halves[6] = p[3];
    }

    internal static Vector Between(Vector a, Vector b, double t) => a + ((b - a) * t);

    internal static double MaxCurvatureOfQuadratic(ReadOnlySpan<Vector> p)
    {
        Vector a = p[1] - p[0],
            b = p[0] - p[1] - p[1] + p[2];
        double numerator = -Vector.Dot(a, b),
            denominator = b.LengthSquared;
        return numerator <= 0 ? 0
            : numerator >= denominator ? 1
            : numerator / denominator;
    }

    internal static int MaxCurvatureOfCubic(ReadOnlySpan<Vector> p, Span<double> ts)
    {
        // F' . F'' = 0
        Vector a = p[1] - p[0],
            b = p[2] - (p[1] * 2) + p[0],
            c = p[3] + ((p[1] - p[2]) * 3) - p[0];
        return SolveCubic(
            Vector.Dot(c, c),
            3 * Vector.Dot(b, c),
            (2 * Vector.Dot(b, b)) + Vector.Dot(c, a),
            Vector.Dot(a, b),
            ts
        );
    }

    internal static int Inflections(ReadOnlySpan<Vector> p, Span<double> ts)
    {
        Vector a = p[1] - p[0],
            b = p[2] - (p[1] * 2) + p[0],
            c = p[3] + ((p[1] - p[2]) * 3) - p[0];
        return RootsInside(Vector.Cross(b, c), Vector.Cross(a, c), Vector.Cross(a, b), ts);
    }

    // Where the curve turns back on itself, or null.
    internal static double? Cusp(ReadOnlySpan<Vector> p)
    {
        // A control point on its end acts like a cusp there; rounding would move it inside.
        if (p[0] == p[1] || p[2] == p[3])
            return null;
        // Only a curve whose two control lines cross has one.
        if (OnSameSide(p, 0, 2) || OnSameSide(p, 2, 0))
            return null;
        Span<double> ts = stackalloc double[3];
        int count = MaxCurvatureOfCubic(p, ts);
        double small = ((p[1] - p[0]).LengthSquared + (p[2] - p[1]).LengthSquared + (p[3] - p[2]).LengthSquared) * 1e-8;
        foreach (double t in ts[..count])
        {
            if (t is > 0 and < 1 && DerivativeOfCubic(p, t).LengthSquared < small)
                return t;
        }

        return null;
    }

    private static bool OnSameSide(ReadOnlySpan<Vector> p, int test, int line)
    {
        Vector origin = p[line],
            along = p[line + 1] - origin;
        return Vector.Cross(along, p[test] - origin) * Vector.Cross(along, p[test + 1] - origin) >= 0;
    }

    // The roots of a t^2 + b t + c between 0 and 1, both left out, in rising order.
    internal static int RootsInside(double a, double b, double c, Span<double> roots)
    {
        int count = 0;
        if (a == 0)
        {
            Keep(-c, b, roots, ref count);
            return count;
        }

        double root = Math.Sqrt((b * b) - (4 * a * c));
        if (!double.IsFinite(root))
            return 0;
        double q = b < 0 ? -(b - root) / 2 : -(b + root) / 2;
        Keep(q, a, roots, ref count);
        Keep(c, q, roots, ref count);
        if (count == 2)
        {
            if (roots[0] > roots[1])
                (roots[0], roots[1]) = (roots[1], roots[0]);
            else if (roots[0] == roots[1])
                count--;
        }

        return count;
    }

    private static void Keep(double numerator, double denominator, Span<double> roots, ref int count)
    {
        double t = numerator / denominator;
        if (t is > 0 and < 1)
            roots[count++] = t;
    }

    // The real roots, each moved into 0 to 1.
    private static int SolveCubic(double c3, double c2, double c1, double c0, Span<double> ts)
    {
        if (Math.Abs(c3) <= Vector.NearlyZero)
            return RootsInside(c2, c1, c0, ts);
        double a = c2 / c3,
            b = c1 / c3,
            c = c0 / c3;
        double q = ((a * a) - (b * 3)) / 9,
            r = ((2 * a * a * a) - (9 * a * b) + (27 * c)) / 54;
        double q3 = q * q * q,
            rest = (r * r) - q3,
            third = a / 3;
        if (rest >= 0)
        {
            double single = Math.Cbrt(Math.Abs(r) + Math.Sqrt(rest));
            if (r > 0)
                single = -single;
            if (single != 0)
                single += q / single;
            ts[0] = Math.Clamp(single - third, 0, 1);
            return 1;
        }

        double theta = Math.Acos(Math.Clamp(r / Math.Sqrt(q3), -1, 1)),
            size = -2 * Math.Sqrt(q);
        ts[0] = Math.Clamp((size * Math.Cos(theta / 3)) - third, 0, 1);
        ts[1] = Math.Clamp((size * Math.Cos((theta + (2 * Math.PI)) / 3)) - third, 0, 1);
        ts[2] = Math.Clamp((size * Math.Cos((theta - (2 * Math.PI)) / 3)) - third, 0, 1);
        ts[..3].Sort();
        int count = 1;
        for (int i = 1; i < 3; i++)
        {
            if (ts[i] != ts[count - 1])
                ts[count++] = ts[i];
        }

        return count;
    }
}
