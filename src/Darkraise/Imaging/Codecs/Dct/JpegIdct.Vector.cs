// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jidctint.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.Dct;

// Islow8x8Scalar in 32-bit lanes: pass 1 with one lane per column, pass 2 with one lane per row, each with the scalar
// zero-column or zero-row shortcut chosen per lane. RANGE_MASK's table maps a value by its low 10 bits to
// clamp(x + 128, 0, 255) with x sign-extended from those bits, which is how the lanes limit.
internal static partial class JpegIdct
{
    public static void Islow8x8V256(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        Span<byte> output,
        int stride
    )
    {
        CheckArguments(coefficients.Length, multipliers.Length, output.Length, stride);
        Span<Vector256<int>> v = stackalloc Vector256<int>[8];
        Span<int> rows = stackalloc int[64];
        Span<int> columns = stackalloc int[64];

        Vector256<int> acZero = Vector256<int>.AllBitsSet;
        for (int k = 0; k < 8; k++)
        {
            Vector256<int> c = Widen256(coefficients.Slice(k * 8, 8));
            v[k] = c * Widen256(multipliers.Slice(k * 8, 8));
            if (k > 0)
                acZero &= Vector256.Equals(c, Vector256<int>.Zero);
        }
        Vector256<int> dc = v[0] << Pass1Bits8;
        Butterfly(v, ConstBits - Pass1Bits8);
        for (int k = 0; k < 8; k++)
            Vector256.ConditionalSelect(acZero, dc, v[k]).CopyTo(rows.Slice(k * 8, 8));

        Transpose(rows, columns);
        acZero = Vector256<int>.AllBitsSet;
        for (int k = 0; k < 8; k++)
        {
            v[k] = Vector256.Create<int>(columns.Slice(k * 8, 8));
            if (k > 0)
                acZero &= Vector256.Equals(v[k], Vector256<int>.Zero);
        }
        dc = (v[0] + Vector256.Create(1 << (Pass1Bits8 + 2))) >> (Pass1Bits8 + 3);
        Butterfly(v, ConstBits + Pass1Bits8 + 3);
        for (int k = 0; k < 8; k++)
            Limit(Vector256.ConditionalSelect(acZero, dc, v[k])).CopyTo(columns.Slice(k * 8, 8));
        WriteTransposed(columns, output, stride);
    }

    public static void Islow8x8V128(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        Span<byte> output,
        int stride
    )
    {
        CheckArguments(coefficients.Length, multipliers.Length, output.Length, stride);
        Span<Vector128<int>> v = stackalloc Vector128<int>[8];
        Span<int> rows = stackalloc int[64];
        Span<int> columns = stackalloc int[64];

        for (int half = 0; half < 2; half++)
        {
            Vector128<int> acZero = Vector128<int>.AllBitsSet;
            for (int k = 0; k < 8; k++)
            {
                Vector128<int> c = Widen128(coefficients.Slice(k * 8, 8), half);
                v[k] = c * Widen128(multipliers.Slice(k * 8, 8), half);
                if (k > 0)
                    acZero &= Vector128.Equals(c, Vector128<int>.Zero);
            }
            Vector128<int> dc = v[0] << Pass1Bits8;
            Butterfly(v, ConstBits - Pass1Bits8);
            for (int k = 0; k < 8; k++)
                Vector128.ConditionalSelect(acZero, dc, v[k]).CopyTo(rows.Slice((k * 8) + (half * 4), 4));
        }

        Transpose(rows, columns);
        Span<int> limited = stackalloc int[64];
        for (int half = 0; half < 2; half++)
        {
            Vector128<int> acZero = Vector128<int>.AllBitsSet;
            for (int k = 0; k < 8; k++)
            {
                v[k] = Vector128.Create<int>(columns.Slice((k * 8) + (half * 4), 4));
                if (k > 0)
                    acZero &= Vector128.Equals(v[k], Vector128<int>.Zero);
            }
            Vector128<int> dc = (v[0] + Vector128.Create(1 << (Pass1Bits8 + 2))) >> (Pass1Bits8 + 3);
            Butterfly(v, ConstBits + Pass1Bits8 + 3);
            for (int k = 0; k < 8; k++)
                Limit(Vector128.ConditionalSelect(acZero, dc, v[k])).CopyTo(limited.Slice((k * 8) + (half * 4), 4));
        }
        WriteTransposed(limited, output, stride);
    }

    private static Vector256<int> Widen256(ReadOnlySpan<short> eight)
    {
        Vector128<short> row = Vector128.Create<short>(eight);
        return Vector256.Create(Vector128.WidenLower(row), Vector128.WidenUpper(row));
    }

    private static Vector128<int> Widen128(ReadOnlySpan<short> eight, int half)
    {
        Vector128<short> row = Vector128.Create<short>(eight);
        return half == 0 ? Vector128.WidenLower(row) : Vector128.WidenUpper(row);
    }

    private static Vector256<int> Limit(Vector256<int> x) =>
        Vector256.Clamp(((x << 22) >> 22) + Vector256.Create(128), Vector256<int>.Zero, Vector256.Create(255));

    private static Vector128<int> Limit(Vector128<int> x) =>
        Vector128.Clamp(((x << 22) >> 22) + Vector128.Create(128), Vector128<int>.Zero, Vector128.Create(255));

    private static void Transpose(ReadOnlySpan<int> source, Span<int> destination)
    {
        for (int r = 0; r < 8; r++)
        for (int c = 0; c < 8; c++)
            destination[(c * 8) + r] = source[(r * 8) + c];
    }

    // samples holds output column k's eight rows at k * 8.
    private static void WriteTransposed(ReadOnlySpan<int> samples, Span<byte> output, int stride)
    {
        for (int r = 0; r < 8; r++)
        for (int c = 0; c < 8; c++)
            output[(r * stride) + c] = (byte)samples[(c * 8) + r];
    }

    // One islow pass in 32-bit lanes, the scalar arithmetic exactly; x holds inputs 0-7 and receives outputs 0-7.
    private static void Butterfly(Span<Vector256<int>> x, int shift)
    {
        Vector256<int> z2 = x[2],
            z3 = x[6];
        Vector256<int> z1 = (z2 + z3) * Fix0_541196100;
        Vector256<int> tmp2 = z1 + (z3 * -Fix1_847759065);
        Vector256<int> tmp3 = z1 + (z2 * Fix0_765366865);
        Vector256<int> tmp0 = (x[0] + x[4]) << ConstBits;
        Vector256<int> tmp1 = (x[0] - x[4]) << ConstBits;
        Vector256<int> tmp10 = tmp0 + tmp3,
            tmp13 = tmp0 - tmp3,
            tmp11 = tmp1 + tmp2,
            tmp12 = tmp1 - tmp2;

        tmp0 = x[7];
        tmp1 = x[5];
        tmp2 = x[3];
        tmp3 = x[1];
        z1 = tmp0 + tmp3;
        z2 = tmp1 + tmp2;
        z3 = tmp0 + tmp2;
        Vector256<int> z4 = tmp1 + tmp3;
        Vector256<int> z5 = (z3 + z4) * Fix1_175875602;
        tmp0 *= Fix0_298631336;
        tmp1 *= Fix2_053119869;
        tmp2 *= Fix3_072711026;
        tmp3 *= Fix1_501321110;
        z1 *= -Fix0_899976223;
        z2 *= -Fix2_562915447;
        z3 = (z3 * -Fix1_961570560) + z5;
        z4 = (z4 * -Fix0_390180644) + z5;
        tmp0 += z1 + z3;
        tmp1 += z2 + z4;
        tmp2 += z2 + z3;
        tmp3 += z1 + z4;

        Vector256<int> round = Vector256.Create(1 << (shift - 1));
        x[0] = (tmp10 + tmp3 + round) >> shift;
        x[7] = (tmp10 - tmp3 + round) >> shift;
        x[1] = (tmp11 + tmp2 + round) >> shift;
        x[6] = (tmp11 - tmp2 + round) >> shift;
        x[2] = (tmp12 + tmp1 + round) >> shift;
        x[5] = (tmp12 - tmp1 + round) >> shift;
        x[3] = (tmp13 + tmp0 + round) >> shift;
        x[4] = (tmp13 - tmp0 + round) >> shift;
    }

    // One islow pass in 32-bit lanes, the scalar arithmetic exactly; x holds inputs 0-7 and receives outputs 0-7.
    private static void Butterfly(Span<Vector128<int>> x, int shift)
    {
        Vector128<int> z2 = x[2],
            z3 = x[6];
        Vector128<int> z1 = (z2 + z3) * Fix0_541196100;
        Vector128<int> tmp2 = z1 + (z3 * -Fix1_847759065);
        Vector128<int> tmp3 = z1 + (z2 * Fix0_765366865);
        Vector128<int> tmp0 = (x[0] + x[4]) << ConstBits;
        Vector128<int> tmp1 = (x[0] - x[4]) << ConstBits;
        Vector128<int> tmp10 = tmp0 + tmp3,
            tmp13 = tmp0 - tmp3,
            tmp11 = tmp1 + tmp2,
            tmp12 = tmp1 - tmp2;

        tmp0 = x[7];
        tmp1 = x[5];
        tmp2 = x[3];
        tmp3 = x[1];
        z1 = tmp0 + tmp3;
        z2 = tmp1 + tmp2;
        z3 = tmp0 + tmp2;
        Vector128<int> z4 = tmp1 + tmp3;
        Vector128<int> z5 = (z3 + z4) * Fix1_175875602;
        tmp0 *= Fix0_298631336;
        tmp1 *= Fix2_053119869;
        tmp2 *= Fix3_072711026;
        tmp3 *= Fix1_501321110;
        z1 *= -Fix0_899976223;
        z2 *= -Fix2_562915447;
        z3 = (z3 * -Fix1_961570560) + z5;
        z4 = (z4 * -Fix0_390180644) + z5;
        tmp0 += z1 + z3;
        tmp1 += z2 + z4;
        tmp2 += z2 + z3;
        tmp3 += z1 + z4;

        Vector128<int> round = Vector128.Create(1 << (shift - 1));
        x[0] = (tmp10 + tmp3 + round) >> shift;
        x[7] = (tmp10 - tmp3 + round) >> shift;
        x[1] = (tmp11 + tmp2 + round) >> shift;
        x[6] = (tmp11 - tmp2 + round) >> shift;
        x[2] = (tmp12 + tmp1 + round) >> shift;
        x[5] = (tmp12 - tmp1 + round) >> shift;
        x[3] = (tmp13 + tmp0 + round) >> shift;
        x[4] = (tmp13 - tmp0 + round) >> shift;
    }
}
