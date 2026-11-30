namespace Darkraise.Imaging.Tests.Codecs.Dct;

// Test-only references: the orthonormal 8x8 DCT pair in doubles (coefficient index vertical frequency * 8 +
// horizontal, sample index row * 8 + column), and jpeg_idct_islow as libjpeg-turbo built for LP64 computes it (int
// dequantization and workspace, 64-bit JLONG intermediates), written independently of the shipped kernel.
internal static class DctReference
{
    private static readonly double[,] Basis = BuildBasis();

    public static double[] Idct8x8(ReadOnlySpan<double> coefficients) => Separable(coefficients, inverse: true);

    public static double[] Fdct8x8(ReadOnlySpan<double> samples) => Separable(samples, inverse: false);

    // The 2-D transform as a 1-D transform of every column, then of every row.
    private static double[] Separable(ReadOnlySpan<double> input, bool inverse)
    {
        var columns = new double[64];
        for (int c = 0; c < 8; c++)
        for (int k = 0; k < 8; k++)
        {
            double sum = 0;
            for (int n = 0; n < 8; n++)
                sum += input[(n * 8) + c] * (inverse ? Basis[n, k] : Basis[k, n]);
            columns[(k * 8) + c] = sum;
        }
        var output = new double[64];
        for (int r = 0; r < 8; r++)
        for (int k = 0; k < 8; k++)
        {
            double sum = 0;
            for (int n = 0; n < 8; n++)
                sum += columns[(r * 8) + n] * (inverse ? Basis[n, k] : Basis[k, n]);
            output[(r * 8) + k] = sum;
        }
        return output;
    }

    // jidctred.c's jpeg_idct_4x4, _2x2 and _1x1 with the FIX constants at their real values and no rounding: the n x n
    // samples before the level shift, row-major. PASS1_BITS cancels out, so one formula serves both bit depths.
    public static double[] Reduced(int n, ReadOnlySpan<double> d)
    {
        if (n == 1)
            return [d[0] / 8];
        var workspace = new double[n * 8];
        for (int c = 0; c < 8; c++)
        {
            var input = new double[8];
            for (int r = 0; r < 8; r++)
                input[r] = d[(r * 8) + c];
            double[] column = Reduced1D(n, input);
            for (int r = 0; r < n; r++)
                workspace[(r * 8) + c] = column[r];
        }
        var output = new double[n * n];
        for (int r = 0; r < n; r++)
        {
            double[] row = Reduced1D(n, workspace.AsSpan(r * 8, 8).ToArray());
            for (int c = 0; c < n; c++)
                output[(r * n) + c] = row[c] / 8;
        }
        return output;
    }

    private static double[] Reduced1D(int n, double[] x)
    {
        if (n == 4)
        {
            double even0 = x[0] * 2;
            double even2 = (x[2] * 1.847759065) - (x[6] * 0.765366865);
            double odd0 = (x[7] * -0.211164243) + (x[5] * 1.451774981) + (x[3] * -2.172734803) + (x[1] * 1.061594337);
            double odd2 = (x[7] * -0.509795579) + (x[5] * -0.601344887) + (x[3] * 0.899976223) + (x[1] * 2.562915447);
            double tmp10 = even0 + even2,
                tmp12 = even0 - even2;
            return [(tmp10 + odd2) / 2, (tmp12 + odd0) / 2, (tmp12 - odd0) / 2, (tmp10 - odd2) / 2];
        }
        double t10 = x[0] * 4;
        double t0 = (x[7] * -0.720959822) + (x[5] * 0.850430095) + (x[3] * -1.272758580) + (x[1] * 3.624509785);
        return [(t10 + t0) / 4, (t10 - t0) / 4];
    }

    // The 8-bit islow with every JLONG as long; returns the 64 range-limited samples, row-major.
    public static int[] Islow8x8Wide(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> multipliers)
    {
        const int constBits = 13;
        const int pass1Bits = 2;
        var workspace = new int[64];
        for (int c = 0; c < 8; c++)
        {
            bool acZero = true;
            for (int r = 1; r < 8; r++)
                acZero &= coefficients[(r * 8) + c] == 0;
            if (acZero)
            {
                int dc = (int)((long)(coefficients[c] * multipliers[c]) << pass1Bits);
                for (int r = 0; r < 8; r++)
                    workspace[(r * 8) + c] = dc;
                continue;
            }
            long[] input = new long[8];
            for (int r = 0; r < 8; r++)
                input[r] = coefficients[(r * 8) + c] * multipliers[(r * 8) + c];
            long[] result = Butterfly(input, constBits - pass1Bits);
            for (int r = 0; r < 8; r++)
                workspace[(r * 8) + c] = (int)result[r];
        }

        var output = new int[64];
        for (int r = 0; r < 8; r++)
        {
            bool acZero = true;
            for (int c = 1; c < 8; c++)
                acZero &= workspace[(r * 8) + c] == 0;
            if (acZero)
            {
                int dc = RangeLimit((int)Descale(workspace[r * 8], pass1Bits + 3));
                for (int c = 0; c < 8; c++)
                    output[(r * 8) + c] = dc;
                continue;
            }
            long[] input = new long[8];
            for (int c = 0; c < 8; c++)
                input[c] = workspace[(r * 8) + c];
            long[] result = Butterfly(input, constBits + pass1Bits + 3);
            for (int c = 0; c < 8; c++)
                output[(r * 8) + c] = RangeLimit((int)result[c]);
        }
        return output;
    }

    // One islow pass over eight inputs, descaled by shift.
    private static long[] Butterfly(long[] x, int shift)
    {
        long z2 = x[2];
        long z3 = x[6];
        long z1 = (z2 + z3) * 4433;
        long tmp2 = z1 + (z3 * -15137);
        long tmp3 = z1 + (z2 * 6270);
        long tmp0 = (x[0] + x[4]) << 13;
        long tmp1 = (x[0] - x[4]) << 13;
        long tmp10 = tmp0 + tmp3;
        long tmp13 = tmp0 - tmp3;
        long tmp11 = tmp1 + tmp2;
        long tmp12 = tmp1 - tmp2;

        tmp0 = x[7];
        tmp1 = x[5];
        tmp2 = x[3];
        tmp3 = x[1];
        z1 = tmp0 + tmp3;
        z2 = tmp1 + tmp2;
        z3 = tmp0 + tmp2;
        long z4 = tmp1 + tmp3;
        long z5 = (z3 + z4) * 9633;
        tmp0 *= 2446;
        tmp1 *= 16819;
        tmp2 *= 25172;
        tmp3 *= 12299;
        z1 *= -7373;
        z2 *= -20995;
        z3 *= -16069;
        z4 *= -3196;
        z3 += z5;
        z4 += z5;
        tmp0 += z1 + z3;
        tmp1 += z2 + z4;
        tmp2 += z2 + z3;
        tmp3 += z1 + z4;

        return
        [
            Descale(tmp10 + tmp3, shift),
            Descale(tmp11 + tmp2, shift),
            Descale(tmp12 + tmp1, shift),
            Descale(tmp13 + tmp0, shift),
            Descale(tmp13 - tmp0, shift),
            Descale(tmp12 - tmp1, shift),
            Descale(tmp11 - tmp2, shift),
            Descale(tmp10 - tmp3, shift),
        ];
    }

    private static long Descale(long x, int n) => (x + (1L << (n - 1))) >> n;

    // range_limit[x & RANGE_MASK] for 8-bit samples, from prepare_range_limit_table's layout.
    private static int RangeLimit(int x)
    {
        int index = x & 1023;
        if (index < 128)
            return index + 128;
        if (index < 512)
            return 255;
        if (index < 896)
            return 0;
        return index - 896;
    }

    private static double[,] BuildBasis()
    {
        var basis = new double[8, 8];
        for (int k = 0; k < 8; k++)
        for (int n = 0; n < 8; n++)
            basis[k, n] = (k == 0 ? Math.Sqrt(0.125) : 0.5) * Math.Cos(((2 * n) + 1) * k * Math.PI / 16);
        return basis;
    }
}
