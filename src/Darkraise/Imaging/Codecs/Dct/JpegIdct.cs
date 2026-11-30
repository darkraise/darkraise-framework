// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jidctint.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

// jidctint.c's jpeg_idct_islow. The 8-bit kernel computes in unchecked 32-bit int, so it is defined for every input
// and equals libjpeg-turbo built for LP64 while no intermediate leaves 32 bits (dequantized magnitudes up to B = 1173).
// The 12-bit kernel uses 64-bit intermediates where the C code uses JLONG and truncates to int where it stores to its
// int workspace. Outputs are range-limited through RANGE_MASK tables, which clamp a descaled value in
// [-2 * (MAX + 1), 2 * (MAX + 1)) and wrap outside it, as jdmaster.c's prepare_range_limit_table builds them.
internal static partial class JpegIdct
{
    private const int ConstBits = 13;
    private const int Pass1Bits8 = 2;
    private const int Pass1Bits12 = 1;
    private const int RangeMask8 = 255 * 4 + 3;
    private const int RangeMask12 = 4095 * 4 + 3;

    private const int Fix0_298631336 = 2446;
    private const int Fix0_390180644 = 3196;
    private const int Fix0_541196100 = 4433;
    private const int Fix0_765366865 = 6270;
    private const int Fix0_899976223 = 7373;
    private const int Fix1_175875602 = 9633;
    private const int Fix1_501321110 = 12299;
    private const int Fix1_847759065 = 15137;
    private const int Fix1_961570560 = 16069;
    private const int Fix2_053119869 = 16819;
    private const int Fix2_562915447 = 20995;
    private const int Fix3_072711026 = 25172;

    private static readonly SimdWidth Width = SimdSupport.Detected;
    private static readonly byte[] RangeLimit8 = BuildRangeLimit8();
    private static readonly short[] RangeLimit12 = BuildRangeLimit12();

    public static void Islow8x8(ReadOnlySpan<short> coefficients, ReadOnlySpan<short> multipliers, Span<byte> output, int stride)
    {
        switch (Width)
        {
            case SimdWidth.V256:
                Islow8x8V256(coefficients, multipliers, output, stride);
                break;
            case SimdWidth.V128:
                Islow8x8V128(coefficients, multipliers, output, stride);
                break;
            default:
                Islow8x8Scalar(coefficients, multipliers, output, stride);
                break;
        }
    }

    public static void Islow8x8Scalar(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        Span<byte> output,
        int stride
    )
    {
        CheckArguments(coefficients.Length, multipliers.Length, output.Length, stride);
        Span<int> workspace = stackalloc int[64];
        const int pass1Shift = ConstBits - Pass1Bits8;

        for (int column = 0; column < 8; column++)
        {
            if (
                coefficients[8 + column] == 0
                && coefficients[16 + column] == 0
                && coefficients[24 + column] == 0
                && coefficients[32 + column] == 0
                && coefficients[40 + column] == 0
                && coefficients[48 + column] == 0
                && coefficients[56 + column] == 0
            )
            {
                int dc = (coefficients[column] * multipliers[column]) << Pass1Bits8;
                for (int row = 0; row < 8; row++)
                    workspace[(row * 8) + column] = dc;
                continue;
            }

            int z2 = coefficients[16 + column] * multipliers[16 + column];
            int z3 = coefficients[48 + column] * multipliers[48 + column];
            int z1 = (z2 + z3) * Fix0_541196100;
            int tmp2 = z1 + (z3 * -Fix1_847759065);
            int tmp3 = z1 + (z2 * Fix0_765366865);

            z2 = coefficients[column] * multipliers[column];
            z3 = coefficients[32 + column] * multipliers[32 + column];
            int tmp0 = (z2 + z3) << ConstBits;
            int tmp1 = (z2 - z3) << ConstBits;

            int tmp10 = tmp0 + tmp3;
            int tmp13 = tmp0 - tmp3;
            int tmp11 = tmp1 + tmp2;
            int tmp12 = tmp1 - tmp2;

            tmp0 = coefficients[56 + column] * multipliers[56 + column];
            tmp1 = coefficients[40 + column] * multipliers[40 + column];
            tmp2 = coefficients[24 + column] * multipliers[24 + column];
            tmp3 = coefficients[8 + column] * multipliers[8 + column];
            OddPart(ref tmp0, ref tmp1, ref tmp2, ref tmp3);

            workspace[column] = Descale(tmp10 + tmp3, pass1Shift);
            workspace[56 + column] = Descale(tmp10 - tmp3, pass1Shift);
            workspace[8 + column] = Descale(tmp11 + tmp2, pass1Shift);
            workspace[48 + column] = Descale(tmp11 - tmp2, pass1Shift);
            workspace[16 + column] = Descale(tmp12 + tmp1, pass1Shift);
            workspace[40 + column] = Descale(tmp12 - tmp1, pass1Shift);
            workspace[24 + column] = Descale(tmp13 + tmp0, pass1Shift);
            workspace[32 + column] = Descale(tmp13 - tmp0, pass1Shift);
        }

        const int pass2Shift = ConstBits + Pass1Bits8 + 3;
        byte[] limit = RangeLimit8;
        for (int row = 0; row < 8; row++)
        {
            ReadOnlySpan<int> ws = workspace.Slice(row * 8, 8);
            Span<byte> outRow = output.Slice(row * stride, 8);
            if (ws[1] == 0 && ws[2] == 0 && ws[3] == 0 && ws[4] == 0 && ws[5] == 0 && ws[6] == 0 && ws[7] == 0)
            {
                outRow.Fill(limit[Descale(ws[0], Pass1Bits8 + 3) & RangeMask8]);
                continue;
            }

            int z2 = ws[2];
            int z3 = ws[6];
            int z1 = (z2 + z3) * Fix0_541196100;
            int tmp2 = z1 + (z3 * -Fix1_847759065);
            int tmp3 = z1 + (z2 * Fix0_765366865);

            int tmp0 = (ws[0] + ws[4]) << ConstBits;
            int tmp1 = (ws[0] - ws[4]) << ConstBits;

            int tmp10 = tmp0 + tmp3;
            int tmp13 = tmp0 - tmp3;
            int tmp11 = tmp1 + tmp2;
            int tmp12 = tmp1 - tmp2;

            tmp0 = ws[7];
            tmp1 = ws[5];
            tmp2 = ws[3];
            tmp3 = ws[1];
            OddPart(ref tmp0, ref tmp1, ref tmp2, ref tmp3);

            outRow[0] = limit[Descale(tmp10 + tmp3, pass2Shift) & RangeMask8];
            outRow[7] = limit[Descale(tmp10 - tmp3, pass2Shift) & RangeMask8];
            outRow[1] = limit[Descale(tmp11 + tmp2, pass2Shift) & RangeMask8];
            outRow[6] = limit[Descale(tmp11 - tmp2, pass2Shift) & RangeMask8];
            outRow[2] = limit[Descale(tmp12 + tmp1, pass2Shift) & RangeMask8];
            outRow[5] = limit[Descale(tmp12 - tmp1, pass2Shift) & RangeMask8];
            outRow[3] = limit[Descale(tmp13 + tmp0, pass2Shift) & RangeMask8];
            outRow[4] = limit[Descale(tmp13 - tmp0, pass2Shift) & RangeMask8];
        }
    }

    public static void Islow8x8Bits12(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<int> multipliers,
        Span<short> output,
        int stride
    )
    {
        CheckArguments(coefficients.Length, multipliers.Length, output.Length, stride);
        Span<int> workspace = stackalloc int[64];
        const int pass1Shift = ConstBits - Pass1Bits12;

        for (int column = 0; column < 8; column++)
        {
            if (
                coefficients[8 + column] == 0
                && coefficients[16 + column] == 0
                && coefficients[24 + column] == 0
                && coefficients[32 + column] == 0
                && coefficients[40 + column] == 0
                && coefficients[48 + column] == 0
                && coefficients[56 + column] == 0
            )
            {
                int dc = (coefficients[column] * multipliers[column]) << Pass1Bits12;
                for (int row = 0; row < 8; row++)
                    workspace[(row * 8) + column] = dc;
                continue;
            }

            // DEQUANTIZE is an int product in the C code; only the arithmetic after it is JLONG.
            long z2 = coefficients[16 + column] * multipliers[16 + column];
            long z3 = coefficients[48 + column] * multipliers[48 + column];
            long z1 = (z2 + z3) * Fix0_541196100;
            long tmp2 = z1 + (z3 * -Fix1_847759065);
            long tmp3 = z1 + (z2 * Fix0_765366865);

            z2 = coefficients[column] * multipliers[column];
            z3 = coefficients[32 + column] * multipliers[32 + column];
            long tmp0 = (z2 + z3) << ConstBits;
            long tmp1 = (z2 - z3) << ConstBits;

            long tmp10 = tmp0 + tmp3;
            long tmp13 = tmp0 - tmp3;
            long tmp11 = tmp1 + tmp2;
            long tmp12 = tmp1 - tmp2;

            tmp0 = coefficients[56 + column] * multipliers[56 + column];
            tmp1 = coefficients[40 + column] * multipliers[40 + column];
            tmp2 = coefficients[24 + column] * multipliers[24 + column];
            tmp3 = coefficients[8 + column] * multipliers[8 + column];
            OddPart(ref tmp0, ref tmp1, ref tmp2, ref tmp3);

            workspace[column] = (int)Descale(tmp10 + tmp3, pass1Shift);
            workspace[56 + column] = (int)Descale(tmp10 - tmp3, pass1Shift);
            workspace[8 + column] = (int)Descale(tmp11 + tmp2, pass1Shift);
            workspace[48 + column] = (int)Descale(tmp11 - tmp2, pass1Shift);
            workspace[16 + column] = (int)Descale(tmp12 + tmp1, pass1Shift);
            workspace[40 + column] = (int)Descale(tmp12 - tmp1, pass1Shift);
            workspace[24 + column] = (int)Descale(tmp13 + tmp0, pass1Shift);
            workspace[32 + column] = (int)Descale(tmp13 - tmp0, pass1Shift);
        }

        const int pass2Shift = ConstBits + Pass1Bits12 + 3;
        short[] limit = RangeLimit12;
        for (int row = 0; row < 8; row++)
        {
            ReadOnlySpan<int> ws = workspace.Slice(row * 8, 8);
            Span<short> outRow = output.Slice(row * stride, 8);
            if (ws[1] == 0 && ws[2] == 0 && ws[3] == 0 && ws[4] == 0 && ws[5] == 0 && ws[6] == 0 && ws[7] == 0)
            {
                outRow.Fill(limit[(int)Descale((long)ws[0], Pass1Bits12 + 3) & RangeMask12]);
                continue;
            }

            long z2 = ws[2];
            long z3 = ws[6];
            long z1 = (z2 + z3) * Fix0_541196100;
            long tmp2 = z1 + (z3 * -Fix1_847759065);
            long tmp3 = z1 + (z2 * Fix0_765366865);

            long tmp0 = ((long)ws[0] + ws[4]) << ConstBits;
            long tmp1 = ((long)ws[0] - ws[4]) << ConstBits;

            long tmp10 = tmp0 + tmp3;
            long tmp13 = tmp0 - tmp3;
            long tmp11 = tmp1 + tmp2;
            long tmp12 = tmp1 - tmp2;

            tmp0 = ws[7];
            tmp1 = ws[5];
            tmp2 = ws[3];
            tmp3 = ws[1];
            OddPart(ref tmp0, ref tmp1, ref tmp2, ref tmp3);

            outRow[0] = limit[(int)Descale(tmp10 + tmp3, pass2Shift) & RangeMask12];
            outRow[7] = limit[(int)Descale(tmp10 - tmp3, pass2Shift) & RangeMask12];
            outRow[1] = limit[(int)Descale(tmp11 + tmp2, pass2Shift) & RangeMask12];
            outRow[6] = limit[(int)Descale(tmp11 - tmp2, pass2Shift) & RangeMask12];
            outRow[2] = limit[(int)Descale(tmp12 + tmp1, pass2Shift) & RangeMask12];
            outRow[5] = limit[(int)Descale(tmp12 - tmp1, pass2Shift) & RangeMask12];
            outRow[3] = limit[(int)Descale(tmp13 + tmp0, pass2Shift) & RangeMask12];
            outRow[4] = limit[(int)Descale(tmp13 - tmp0, pass2Shift) & RangeMask12];
        }
    }

    // Figure 8's odd part: tmp0-tmp3 enter as inputs 7, 5, 3 and 1 and leave as the terms the even part combines with.
    private static void OddPart(ref int tmp0, ref int tmp1, ref int tmp2, ref int tmp3)
    {
        int z1 = tmp0 + tmp3;
        int z2 = tmp1 + tmp2;
        int z3 = tmp0 + tmp2;
        int z4 = tmp1 + tmp3;
        int z5 = (z3 + z4) * Fix1_175875602;

        tmp0 *= Fix0_298631336;
        tmp1 *= Fix2_053119869;
        tmp2 *= Fix3_072711026;
        tmp3 *= Fix1_501321110;
        z1 *= -Fix0_899976223;
        z2 *= -Fix2_562915447;
        z3 *= -Fix1_961570560;
        z4 *= -Fix0_390180644;

        z3 += z5;
        z4 += z5;

        tmp0 += z1 + z3;
        tmp1 += z2 + z4;
        tmp2 += z2 + z3;
        tmp3 += z1 + z4;
    }

    private static void OddPart(ref long tmp0, ref long tmp1, ref long tmp2, ref long tmp3)
    {
        long z1 = tmp0 + tmp3;
        long z2 = tmp1 + tmp2;
        long z3 = tmp0 + tmp2;
        long z4 = tmp1 + tmp3;
        long z5 = (z3 + z4) * Fix1_175875602;

        tmp0 *= Fix0_298631336;
        tmp1 *= Fix2_053119869;
        tmp2 *= Fix3_072711026;
        tmp3 *= Fix1_501321110;
        z1 *= -Fix0_899976223;
        z2 *= -Fix2_562915447;
        z3 *= -Fix1_961570560;
        z4 *= -Fix0_390180644;

        z3 += z5;
        z4 += z5;

        tmp0 += z1 + z3;
        tmp1 += z2 + z4;
        tmp2 += z2 + z3;
        tmp3 += z1 + z4;
    }

    private static int Descale(int x, int n) => (x + (1 << (n - 1))) >> n;

    private static long Descale(long x, int n) => (x + (1L << (n - 1))) >> n;

    private static void CheckArguments(int coefficients, int multipliers, int output, int stride)
    {
        if (coefficients < 64)
            throw new ArgumentException("A block holds 64 coefficients.", nameof(coefficients));
        if (multipliers < 64)
            throw new ArgumentException("A quantization table holds 64 multipliers.", nameof(multipliers));
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, 8);
        if (output < (7 * stride) + 8)
            throw new ArgumentException("The output must hold 8 rows of 8 samples at the stride.", nameof(output));
    }

    private static byte[] BuildRangeLimit8()
    {
        var table = new byte[RangeMask8 + 1];
        for (int i = 0; i < table.Length; i++)
            table[i] = (byte)RangeLimit(i, 256);
        return table;
    }

    private static short[] BuildRangeLimit12()
    {
        var table = new short[RangeMask12 + 1];
        for (int i = 0; i < table.Length; i++)
            table[i] = (short)RangeLimit(i, 4096);
        return table;
    }

    // The post-IDCT table indexed by (descaled value & RANGE_MASK), level shift included: x + CENTER for x in
    // [-CENTER, CENTER), MAX above and 0 below, within [-2 * levels, 2 * levels).
    private static int RangeLimit(int index, int levels)
    {
        int center = levels / 2;
        if (index < center)
            return center + index;
        if (index < 2 * levels)
            return levels - 1;
        if (index < (4 * levels) - center)
            return 0;
        return index - ((4 * levels) - center);
    }
}
