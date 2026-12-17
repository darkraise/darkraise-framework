// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/base/matrix_ops.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Color;

// libjxl's Matrix3x3 is a row-major float[9] here and its Vector3 a float[3].
internal static class JxlMatrix
{
    // C = A * B: each product of a float entry and the double transposed column is summed in double.
    public static float[] Mul3x3Matrix(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var c = new float[9];
        for (int x = 0; x < 3; x++)
        {
            double t0 = b[x];
            double t1 = b[3 + x];
            double t2 = b[6 + x];
            for (int y = 0; y < 3; y++)
                c[(y * 3) + x] = (float)((a[y * 3] * t0) + (a[(y * 3) + 1] * t1) + (a[(y * 3) + 2] * t2));
        }
        return c;
    }

    // C = A * b: each product is a float product, and only the sum is kept in double.
    public static float[] Mul3x3Vector(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        var c = new float[3];
        for (int y = 0; y < 3; y++)
        {
            double e = 0;
            for (int x = 0; x < 3; x++)
                e += a[(y * 3) + x] * b[x];
            c[y] = (float)e;
        }
        return c;
    }

    // Inverts in place; false when the determinant is too close to 0.
    public static bool Inv3x3Matrix(Span<float> m)
    {
        Span<double> t = stackalloc double[9];
        t[0] = ((double)m[4] * m[8]) - ((double)m[5] * m[7]);
        t[1] = ((double)m[2] * m[7]) - ((double)m[1] * m[8]);
        t[2] = ((double)m[1] * m[5]) - ((double)m[2] * m[4]);
        t[3] = ((double)m[5] * m[6]) - ((double)m[3] * m[8]);
        t[4] = ((double)m[0] * m[8]) - ((double)m[2] * m[6]);
        t[5] = ((double)m[2] * m[3]) - ((double)m[0] * m[5]);
        t[6] = ((double)m[3] * m[7]) - ((double)m[4] * m[6]);
        t[7] = ((double)m[1] * m[6]) - ((double)m[0] * m[7]);
        t[8] = ((double)m[0] * m[4]) - ((double)m[1] * m[3]);
        double det = (m[0] * t[0]) + (m[1] * t[3]) + (m[2] * t[6]);
        if (Math.Abs(det) < 1e-10)
            return false;
        double idet = 1.0 / det;
        for (int i = 0; i < 9; i++)
            m[i] = (float)(t[i] * idet);
        return true;
    }
}
