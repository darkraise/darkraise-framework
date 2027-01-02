// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/base/fast_math-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Simd;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// FastLog2f, FastPow2f and FastPowf over any lane width, with rational_polynomial-inl.h's EvalRationalPolynomial; MulAdd
// is fused and the division exact, as on libjxl's x86 and Arm targets.
internal static class JxlFastMath
{
    private static ReadOnlySpan<float> Log2P => [-1.8503833400518310E-06f, 1.4287160470083755E+00f, 7.4245873327820566E-01f];

    private static ReadOnlySpan<float> Log2Q => [9.9032814277590719E-01f, 1.0096718572241148E+00f, 1.7409343003366853E-01f];

    public static float FastPowf(float value, float exponent) => FastPowf(new JxlScalarLane(value), new(exponent)).Value;

    public static float FastLog2f(float x) => FastLog2f(new JxlScalarLane(x)).Value;

    public static float FastPow2f(float x) => FastPow2f(new JxlScalarLane(x)).Value;

    public static float EvalRationalPolynomial(float x, ReadOnlySpan<float> p, ReadOnlySpan<float> q) =>
        EvalRationalPolynomial(new JxlScalarLane(x), p, q).Value;

    public static T FastPowf<T>(T value, T exponent)
        where T : unmanaged, IJxlLane<T> => FastPow2f(FastLog2f(value) * exponent);

    public static T FastLog2f<T>(T x)
        where T : unmanaged, IJxlLane<T>
    {
        T mantissa = T.Mantissa(x, out T expShifted);
        return EvalRationalPolynomial(mantissa - T.Splat(1.0f), Log2P, Log2Q) + expShifted;
    }

    public static T FastPow2f<T>(T x)
        where T : unmanaged, IJxlLane<T>
    {
        T floorx = T.Floor(x);
        T exp = T.PowerOfTwo(floorx);
        T frac = x - floorx;
        T num = frac + T.Splat((float)1.01749063e+01);
        num = T.MulAdd(num, frac, T.Splat((float)4.88687798e+01));
        num = T.MulAdd(num, frac, T.Splat((float)9.85506591e+01));
        num *= exp;
        T den = T.MulAdd(frac, T.Splat((float)2.10242958e-01), T.Splat((float)-2.22328856e-02));
        den = T.MulAdd(den, frac, T.Splat((float)-1.94414990e+01));
        den = T.MulAdd(den, frac, T.Splat((float)9.85506633e+01));
        return num / den;
    }

    // EvalRationalPolynomial: p and q from the lowest degree up, by Horner's rule, then p / q.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static T EvalRationalPolynomial<T>(T x, ReadOnlySpan<float> p, ReadOnlySpan<float> q)
        where T : unmanaged, IJxlLane<T>
    {
        T yp = T.Splat(p[^1]);
        T yq = T.Splat(q[^1]);
        for (int n = 1; n < Math.Max(p.Length, q.Length); n++)
        {
            if (p.Length - 1 >= n)
            {
                yp = T.MulAdd(yp, x, T.Splat(p[p.Length - 1 - n]));
            }

            if (q.Length - 1 >= n)
            {
                yq = T.MulAdd(yq, x, T.Splat(q[q.Length - 1 - n]));
            }
        }

        return yp / yq;
    }
}
