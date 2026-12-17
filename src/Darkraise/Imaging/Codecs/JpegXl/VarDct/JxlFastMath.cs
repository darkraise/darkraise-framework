// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/base/fast_math-inl.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// FastLog2f, FastPow2f and FastPowf one lane at a time, with rational_polynomial-inl.h's EvalRationalPolynomial; MulAdd
// is fused and the division exact, as on libjxl's x86 and Arm targets.
internal static class JxlFastMath
{
    private static ReadOnlySpan<float> Log2P => [-1.8503833400518310E-06f, 1.4287160470083755E+00f, 7.4245873327820566E-01f];

    private static ReadOnlySpan<float> Log2Q => [9.9032814277590719E-01f, 1.0096718572241148E+00f, 1.7409343003366853E-01f];

    public static float FastPowf(float value, float exponent) => FastPow2f(FastLog2f(value) * exponent);

    public static float FastLog2f(float x)
    {
        int bits = BitConverter.SingleToInt32Bits(x);
        int expShifted = (bits - 0x3f2aaaab) >> 23;
        float mantissa = BitConverter.Int32BitsToSingle(bits - (expShifted << 23));
        return EvalRationalPolynomial(mantissa - 1.0f, Log2P, Log2Q) + expShifted;
    }

    public static float FastPow2f(float x)
    {
        float floorx = MathF.Floor(x);
        float exp = BitConverter.Int32BitsToSingle(((int)floorx + 127) << 23);
        float frac = x - floorx;
        float num = frac + (float)1.01749063e+01;
        num = MathF.FusedMultiplyAdd(num, frac, (float)4.88687798e+01);
        num = MathF.FusedMultiplyAdd(num, frac, (float)9.85506591e+01);
        num *= exp;
        float den = MathF.FusedMultiplyAdd(frac, (float)2.10242958e-01, (float)-2.22328856e-02);
        den = MathF.FusedMultiplyAdd(den, frac, (float)-1.94414990e+01);
        den = MathF.FusedMultiplyAdd(den, frac, (float)9.85506633e+01);
        return num / den;
    }

    // EvalRationalPolynomial: p and q from the lowest degree up, by Horner's rule, then p / q.
    public static float EvalRationalPolynomial(float x, ReadOnlySpan<float> p, ReadOnlySpan<float> q)
    {
        float yp = p[^1];
        float yq = q[^1];
        for (int n = 1; n < Math.Max(p.Length, q.Length); n++)
        {
            if (p.Length - 1 >= n)
            {
                yp = MathF.FusedMultiplyAdd(yp, x, p[p.Length - 1 - n]);
            }

            if (q.Length - 1 >= n)
            {
                yq = MathF.FusedMultiplyAdd(yq, x, q[q.Length - 1 - n]);
            }
        }

        return yp / yq;
    }
}
