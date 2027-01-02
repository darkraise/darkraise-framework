// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jidctred.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

// jidctred.c's jpeg_idct_4x4, _2x2 and _1x1 for DCT-domain scaled decode. Scalar at both bit depths but for the
// 8-bit _4x4, which JpegIdct.Reduced.Vector.cs also has in vectors: int
// dequantization and workspace, 64-bit where the C code uses JLONG; each core yields RANGE_MASK table indices that the
// 8- or 12-bit entry point maps to samples.
internal static partial class JpegIdct
{
    private const int Fix0_211164243 = 1730;
    private const int Fix0_509795579 = 4176;
    private const int Fix0_601344887 = 4926;
    private const int Fix0_720959822 = 5906;
    private const int Fix0_850430095 = 6967;
    private const int Fix1_061594337 = 8697;
    private const int Fix1_272758580 = 10426;
    private const int Fix1_451774981 = 11893;
    private const int Fix2_172734803 = 17799;
    private const int Fix3_624509785 = 29692;

    public static void Islow4x4(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> multipliers, Span<byte> output, int stride)
    {
        CheckReduced(4, coefficients.Length, multipliers.Length, output.Length, stride);
        if (Width == SimdWidth.Scalar || !TryIslow4x4V128(coefficients, multipliers, output, stride))
            Islow4x4Scalar(coefficients, multipliers, output, stride);
    }

    internal static void Islow4x4Scalar(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        Span<byte> output,
        int stride
    )
    {
        Span<int> dequantized = stackalloc int[64];
        Span<int> indices = stackalloc int[16];
        for (int i = 0; i < 64; i++)
            dequantized[i] = coefficients[i] * multipliers[i];
        Reduced4x4(coefficients, dequantized, Pass1Bits8, RangeMask8, indices);
        Write(indices, 4, RangeLimit8, output, stride);
    }

    public static void Islow2x2(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> multipliers, Span<byte> output, int stride)
    {
        CheckReduced(2, coefficients.Length, multipliers.Length, output.Length, stride);
        Span<int> dequantized = stackalloc int[64];
        Span<int> indices = stackalloc int[4];
        for (int i = 0; i < 64; i++)
            dequantized[i] = coefficients[i] * multipliers[i];
        Reduced2x2(coefficients, dequantized, Pass1Bits8, RangeMask8, indices);
        Write(indices, 2, RangeLimit8, output, stride);
    }

    public static void Islow1x1(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> multipliers, Span<byte> output, int stride)
    {
        CheckReduced(1, coefficients.Length, multipliers.Length, output.Length, stride);
        output[0] = RangeLimit8[(int)Descale((long)(coefficients[0] * multipliers[0]), 3) & RangeMask8];
    }

    public static void Islow4x4Bits12(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<int> multipliers,
        Span<short> output,
        int stride
    )
    {
        CheckReduced(4, coefficients.Length, multipliers.Length, output.Length, stride);
        Span<int> dequantized = stackalloc int[64];
        Span<int> indices = stackalloc int[16];
        for (int i = 0; i < 64; i++)
            dequantized[i] = coefficients[i] * multipliers[i];
        Reduced4x4(coefficients, dequantized, Pass1Bits12, RangeMask12, indices);
        Write(indices, 4, RangeLimit12, output, stride);
    }

    public static void Islow2x2Bits12(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<int> multipliers,
        Span<short> output,
        int stride
    )
    {
        CheckReduced(2, coefficients.Length, multipliers.Length, output.Length, stride);
        Span<int> dequantized = stackalloc int[64];
        Span<int> indices = stackalloc int[4];
        for (int i = 0; i < 64; i++)
            dequantized[i] = coefficients[i] * multipliers[i];
        Reduced2x2(coefficients, dequantized, Pass1Bits12, RangeMask12, indices);
        Write(indices, 2, RangeLimit12, output, stride);
    }

    public static void Islow1x1Bits12(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<int> multipliers,
        Span<short> output,
        int stride
    )
    {
        CheckReduced(1, coefficients.Length, multipliers.Length, output.Length, stride);
        output[0] = RangeLimit12[(int)Descale((long)(coefficients[0] * multipliers[0]), 3) & RangeMask12];
    }

    // The zero tests read the coefficients, as the C code reads inptr; the arithmetic reads the dequantized values.
    private static void Reduced4x4(ReadOnlySpan<short> c, ReadOnlySpan<int> d, int pass1Bits, int rangeMask, Span<int> indices)
    {
        Span<int> workspace = stackalloc int[32];
        int pass1Shift = ConstBits - pass1Bits + 1;
        for (int column = 0; column < 8; column++)
        {
            // The second pass never reads column 4.
            if (column == 4)
                continue;
            if (
                c[8 + column] == 0
                && c[16 + column] == 0
                && c[24 + column] == 0
                && c[40 + column] == 0
                && c[48 + column] == 0
                && c[56 + column] == 0
            )
            {
                int dc = d[column] << pass1Bits;
                workspace[column] = dc;
                workspace[8 + column] = dc;
                workspace[16 + column] = dc;
                workspace[24 + column] = dc;
                continue;
            }

            long tmp0 = (long)d[column] << (ConstBits + 1);
            long tmp2 = ((long)d[16 + column] * Fix1_847759065) + ((long)d[48 + column] * -Fix0_765366865);
            long tmp10 = tmp0 + tmp2;
            long tmp12 = tmp0 - tmp2;
            Odd4(d[56 + column], d[40 + column], d[24 + column], d[8 + column], out tmp0, out tmp2);

            workspace[column] = (int)Descale(tmp10 + tmp2, pass1Shift);
            workspace[24 + column] = (int)Descale(tmp10 - tmp2, pass1Shift);
            workspace[8 + column] = (int)Descale(tmp12 + tmp0, pass1Shift);
            workspace[16 + column] = (int)Descale(tmp12 - tmp0, pass1Shift);
        }

        int pass2Shift = ConstBits + pass1Bits + 3 + 1;
        for (int row = 0; row < 4; row++)
        {
            ReadOnlySpan<int> ws = workspace.Slice(row * 8, 8);
            Span<int> outRow = indices.Slice(row * 4, 4);
            if (ws[1] == 0 && ws[2] == 0 && ws[3] == 0 && ws[5] == 0 && ws[6] == 0 && ws[7] == 0)
            {
                outRow.Fill((int)Descale((long)ws[0], pass1Bits + 3) & rangeMask);
                continue;
            }

            long tmp0 = (long)ws[0] << (ConstBits + 1);
            long tmp2 = ((long)ws[2] * Fix1_847759065) + ((long)ws[6] * -Fix0_765366865);
            long tmp10 = tmp0 + tmp2;
            long tmp12 = tmp0 - tmp2;
            Odd4(ws[7], ws[5], ws[3], ws[1], out tmp0, out tmp2);

            outRow[0] = (int)Descale(tmp10 + tmp2, pass2Shift) & rangeMask;
            outRow[3] = (int)Descale(tmp10 - tmp2, pass2Shift) & rangeMask;
            outRow[1] = (int)Descale(tmp12 + tmp0, pass2Shift) & rangeMask;
            outRow[2] = (int)Descale(tmp12 - tmp0, pass2Shift) & rangeMask;
        }
    }

    private static void Odd4(long z1, long z2, long z3, long z4, out long tmp0, out long tmp2)
    {
        tmp0 = (z1 * -Fix0_211164243) + (z2 * Fix1_451774981) + (z3 * -Fix2_172734803) + (z4 * Fix1_061594337);
        tmp2 = (z1 * -Fix0_509795579) + (z2 * -Fix0_601344887) + (z3 * Fix0_899976223) + (z4 * Fix2_562915447);
    }

    private static void Reduced2x2(ReadOnlySpan<short> c, ReadOnlySpan<int> d, int pass1Bits, int rangeMask, Span<int> indices)
    {
        Span<int> workspace = stackalloc int[16];
        int pass1Shift = ConstBits - pass1Bits + 2;
        for (int column = 0; column < 8; column++)
        {
            // The second pass never reads columns 2, 4 and 6.
            if (column is 2 or 4 or 6)
                continue;
            if (c[8 + column] == 0 && c[24 + column] == 0 && c[40 + column] == 0 && c[56 + column] == 0)
            {
                int dc = d[column] << pass1Bits;
                workspace[column] = dc;
                workspace[8 + column] = dc;
                continue;
            }

            long tmp10 = (long)d[column] << (ConstBits + 2);
            long tmp0 = Odd2(d[56 + column], d[40 + column], d[24 + column], d[8 + column]);
            workspace[column] = (int)Descale(tmp10 + tmp0, pass1Shift);
            workspace[8 + column] = (int)Descale(tmp10 - tmp0, pass1Shift);
        }

        int pass2Shift = ConstBits + pass1Bits + 3 + 2;
        for (int row = 0; row < 2; row++)
        {
            ReadOnlySpan<int> ws = workspace.Slice(row * 8, 8);
            if (ws[1] == 0 && ws[3] == 0 && ws[5] == 0 && ws[7] == 0)
            {
                int dc = (int)Descale((long)ws[0], pass1Bits + 3) & rangeMask;
                indices[row * 2] = dc;
                indices[(row * 2) + 1] = dc;
                continue;
            }

            long tmp10 = (long)ws[0] << (ConstBits + 2);
            long tmp0 = Odd2(ws[7], ws[5], ws[3], ws[1]);
            indices[row * 2] = (int)Descale(tmp10 + tmp0, pass2Shift) & rangeMask;
            indices[(row * 2) + 1] = (int)Descale(tmp10 - tmp0, pass2Shift) & rangeMask;
        }
    }

    private static long Odd2(long z7, long z5, long z3, long z1) =>
        (z7 * -Fix0_720959822) + (z5 * Fix0_850430095) + (z3 * -Fix1_272758580) + (z1 * Fix3_624509785);

    private static void Write<T>(ReadOnlySpan<int> indices, int n, T[] limit, Span<T> output, int stride)
    {
        for (int row = 0; row < n; row++)
        for (int column = 0; column < n; column++)
            output[(row * stride) + column] = limit[indices[(row * n) + column]];
    }

    private static void CheckReduced(int n, int coefficients, int multipliers, int output, int stride)
    {
        if (coefficients < 64)
            throw new ArgumentException("A block holds 64 coefficients.", nameof(coefficients));
        if (multipliers < 64)
            throw new ArgumentException("A quantization table holds 64 multipliers.", nameof(multipliers));
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, n);
        if (output < ((n - 1) * stride) + n)
            throw new ArgumentException($"The output must hold {n} rows of {n} samples at the stride.", nameof(output));
    }
}
