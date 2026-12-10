// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/cmsgamma.c
// Version: Little CMS 2.19.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// LittleCMS's parametric curve functions (<c>DefaultEvalParametricFn</c>): type 1 to 5 is ICC function 0 to 4 with
/// its parameters g, a, b, c, d, e, f, and the negative of a type is that function's inverse. Neither direction clamps
/// to 0..1, which is what lets a float conversion keep values outside a profile's range.
/// </summary>
internal static class IccParametric
{
    private const double Tolerance = 0.0001;

    // LittleCMS's PLUS_INF, a float constant: the domain of a curve and the bound of what it returns
    // (EvalSegmentedFn).
    private const double Bound = 1e22f;

    public static double Evaluate(int type, double[] p, double r)
    {
        if (!(r > -Bound && r <= Bound))
            return -Bound;

        double value = Function(type, p, r);
        if (double.IsPositiveInfinity(value))
            return Bound;
        return double.IsNegativeInfinity(value) ? -Bound : value;
    }

    private static double Function(int type, double[] p, double r)
    {
        double g = p[0],
            a = p[1],
            b = p[2],
            c = p[3],
            d = p[4],
            e = p[5],
            f = p[6];
        switch (type)
        {
            case 1:
                if (r < 0)
                    return Math.Abs(g - 1.0) < Tolerance ? r : 0;
                return Math.Pow(r, g);

            case -1:
                if (r < 0)
                    return Math.Abs(g - 1.0) < Tolerance ? r : 0;
                return Math.Abs(g) < Tolerance ? Bound : Math.Pow(r, 1 / g);

            case 2:
            {
                if (Math.Abs(a) < Tolerance)
                    return 0;
                if (r < -b / a)
                    return 0;
                double x = (a * r) + b;
                return x > 0 ? Math.Pow(x, g) : 0;
            }

            case -2:
            {
                if (Math.Abs(g) < Tolerance || Math.Abs(a) < Tolerance)
                    return 0;
                double value = r < 0 ? 0 : (Math.Pow(r, 1.0 / g) - b) / a;
                return value < 0 ? 0 : value;
            }

            case 3:
            {
                if (Math.Abs(a) < Tolerance)
                    return 0;
                double start = Math.Max(-b / a, 0);
                if (r < start)
                    return c;
                double x = (a * r) + b;
                return x > 0 ? Math.Pow(x, g) + c : 0;
            }

            case -3:
            {
                if (Math.Abs(g) < Tolerance || Math.Abs(a) < Tolerance)
                    return 0;
                if (r < c)
                    return -b / a;
                double x = r - c;
                return x > 0 ? (Math.Pow(x, 1 / g) - b) / a : 0;
            }

            case 4:
            {
                if (r < d)
                    return r * c;
                double x = (a * r) + b;
                return x > 0 ? Math.Pow(x, g) : 0;
            }

            case -4:
            {
                double x = (a * d) + b;
                double start = x < 0 ? 0 : Math.Pow(x, g);
                if (r >= start)
                    return Math.Abs(g) < Tolerance || Math.Abs(a) < Tolerance ? 0 : (Math.Pow(r, 1.0 / g) - b) / a;
                return Math.Abs(c) < Tolerance ? 0 : r / c;
            }

            case 5:
            {
                if (r < d)
                    return (r * c) + f;
                double x = (a * r) + b;
                return x > 0 ? Math.Pow(x, g) + e : e;
            }

            case -5:
            {
                if (r >= (c * d) + f)
                {
                    double x = r - e;
                    if (x < 0)
                        return 0;
                    return Math.Abs(g) < Tolerance || Math.Abs(a) < Tolerance ? 0 : (Math.Pow(x, 1.0 / g) - b) / a;
                }
                return Math.Abs(c) < Tolerance ? 0 : (r - f) / c;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }
}
