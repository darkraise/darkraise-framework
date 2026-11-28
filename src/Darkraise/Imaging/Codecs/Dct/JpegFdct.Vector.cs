// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jfdctint.c and src/jcdctmgr.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Codecs.Dct;

// Islow8x8Scalar in 32-bit lanes: pass 1 with one lane per row, pass 2 with one lane per column. QuantizeScalar in
// 32-bit lanes, the product widened to 64 bits and shifted per lane one bit of the count at a time, the count taken
// modulo 64 as C#'s scalar shift takes it.
internal static partial class JpegFdct
{
    public static void Islow8x8V256(Span<int> block)
    {
        CheckBlock(block.Length);
        Span<Vector256<int>> v = stackalloc Vector256<int>[8];
        Span<int> transposed = stackalloc int[64];

        Transpose(block, transposed);
        for (int k = 0; k < 8; k++)
            v[k] = Vector256.Create<int>(transposed.Slice(k * 8, 8));
        Butterfly(v, rows: true);
        for (int k = 0; k < 8; k++)
            v[k].CopyTo(transposed.Slice(k * 8, 8));

        Transpose(transposed, block);
        for (int k = 0; k < 8; k++)
            v[k] = Vector256.Create<int>(block.Slice(k * 8, 8));
        Butterfly(v, rows: false);
        for (int k = 0; k < 8; k++)
            v[k].CopyTo(block.Slice(k * 8, 8));
    }

    public static void Islow8x8V128(Span<int> block)
    {
        CheckBlock(block.Length);
        Span<Vector128<int>> v = stackalloc Vector128<int>[8];
        Span<int> transposed = stackalloc int[64];

        Transpose(block, transposed);
        for (int half = 0; half < 8; half += 4)
        {
            for (int k = 0; k < 8; k++)
                v[k] = Vector128.Create<int>(transposed.Slice((k * 8) + half, 4));
            Butterfly(v, rows: true);
            for (int k = 0; k < 8; k++)
                v[k].CopyTo(transposed.Slice((k * 8) + half, 4));
        }

        Transpose(transposed, block);
        for (int half = 0; half < 8; half += 4)
        {
            for (int k = 0; k < 8; k++)
                v[k] = Vector128.Create<int>(block.Slice((k * 8) + half, 4));
            Butterfly(v, rows: false);
            for (int k = 0; k < 8; k++)
                v[k].CopyTo(block.Slice((k * 8) + half, 4));
        }
    }

    public static void QuantizeV256(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, Span<short> output)
    {
        CheckQuantize(block.Length, divisors.Length, output.Length);
        for (int i = 0; i < 64; i += 16)
            Vector256.Narrow(Quantize256(block, divisors, i), Quantize256(block, divisors, i + 8)).CopyTo(output.Slice(i, 16));
    }

    public static void QuantizeV128(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, Span<short> output)
    {
        CheckQuantize(block.Length, divisors.Length, output.Length);
        for (int i = 0; i < 64; i += 8)
            Vector128.Narrow(Quantize128(block, divisors, i), Quantize128(block, divisors, i + 4)).CopyTo(output.Slice(i, 8));
    }

    private static Vector256<int> Quantize256(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, int i)
    {
        Vector256<int> temp = Vector256.Create<int>(block.Slice(i, 8));
        Vector256<uint> reciprocal = Vector256.Create<int>(divisors.Slice(i, 8)).AsUInt32();
        Vector256<uint> correction = Vector256.Create<int>(divisors.Slice(64 + i, 8)).AsUInt32();
        Vector256<uint> shift = (Vector256.Create<int>(divisors.Slice(192 + i, 8)) + Vector256.Create(32)).AsUInt32();
        Vector256<int> negative = Vector256.LessThan(temp, Vector256<int>.Zero);

        Vector256<uint> sum = Vector256.ConditionalSelect(negative, -temp, temp).AsUInt32() + correction;
        (Vector256<ulong> sumLower, Vector256<ulong> sumUpper) = Vector256.Widen(sum);
        (Vector256<ulong> reciprocalLower, Vector256<ulong> reciprocalUpper) = Vector256.Widen(reciprocal);
        (Vector256<ulong> shiftLower, Vector256<ulong> shiftUpper) = Vector256.Widen(shift);
        Vector256<int> quotient = Vector256
            .Narrow(ShiftRight(sumLower * reciprocalLower, shiftLower), ShiftRight(sumUpper * reciprocalUpper, shiftUpper))
            .AsInt32();
        return Vector256.ConditionalSelect(negative, -quotient, quotient);
    }

    private static Vector128<int> Quantize128(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, int i)
    {
        Vector128<int> temp = Vector128.Create<int>(block.Slice(i, 4));
        Vector128<uint> reciprocal = Vector128.Create<int>(divisors.Slice(i, 4)).AsUInt32();
        Vector128<uint> correction = Vector128.Create<int>(divisors.Slice(64 + i, 4)).AsUInt32();
        Vector128<uint> shift = (Vector128.Create<int>(divisors.Slice(192 + i, 4)) + Vector128.Create(32)).AsUInt32();
        Vector128<int> negative = Vector128.LessThan(temp, Vector128<int>.Zero);

        Vector128<uint> sum = Vector128.ConditionalSelect(negative, -temp, temp).AsUInt32() + correction;
        (Vector128<ulong> sumLower, Vector128<ulong> sumUpper) = Vector128.Widen(sum);
        (Vector128<ulong> reciprocalLower, Vector128<ulong> reciprocalUpper) = Vector128.Widen(reciprocal);
        (Vector128<ulong> shiftLower, Vector128<ulong> shiftUpper) = Vector128.Widen(shift);
        Vector128<int> quotient = Vector128
            .Narrow(ShiftRight(sumLower * reciprocalLower, shiftLower), ShiftRight(sumUpper * reciprocalUpper, shiftUpper))
            .AsInt32();
        return Vector128.ConditionalSelect(negative, -quotient, quotient);
    }

    private static Vector256<ulong> ShiftRight(Vector256<ulong> x, Vector256<ulong> count)
    {
        for (int bit = 0; bit < 6; bit++)
        {
            Vector256<ulong> mask = Vector256.Create(1UL << bit);
            x = Vector256.ConditionalSelect(Vector256.Equals(count & mask, mask), Vector256.ShiftRightLogical(x, 1 << bit), x);
        }
        return x;
    }

    private static Vector128<ulong> ShiftRight(Vector128<ulong> x, Vector128<ulong> count)
    {
        for (int bit = 0; bit < 6; bit++)
        {
            Vector128<ulong> mask = Vector128.Create(1UL << bit);
            x = Vector128.ConditionalSelect(Vector128.Equals(count & mask, mask), Vector128.ShiftRightLogical(x, 1 << bit), x);
        }
        return x;
    }

    private static void Transpose(ReadOnlySpan<int> source, Span<int> destination)
    {
        for (int r = 0; r < 8; r++)
        for (int c = 0; c < 8; c++)
            destination[(c * 8) + r] = source[(r * 8) + c];
    }

    // One islow pass in 32-bit lanes, the scalar arithmetic exactly; x holds inputs 0-7 and receives outputs 0-7.
    private static void Butterfly(Span<Vector256<int>> x, bool rows)
    {
        Vector256<int> tmp0 = x[0] + x[7],
            tmp7 = x[0] - x[7],
            tmp1 = x[1] + x[6],
            tmp6 = x[1] - x[6],
            tmp2 = x[2] + x[5],
            tmp5 = x[2] - x[5],
            tmp3 = x[3] + x[4],
            tmp4 = x[3] - x[4];

        Vector256<int> tmp10 = tmp0 + tmp3,
            tmp13 = tmp0 - tmp3,
            tmp11 = tmp1 + tmp2,
            tmp12 = tmp1 - tmp2;
        int shift = rows ? ConstBits - Pass1Bits : ConstBits + Pass1Bits;
        Vector256<int> round = Vector256.Create(1 << (shift - 1));
        if (rows)
        {
            x[0] = (tmp10 + tmp11) << Pass1Bits;
            x[4] = (tmp10 - tmp11) << Pass1Bits;
        }
        else
        {
            Vector256<int> half = Vector256.Create(1 << (Pass1Bits - 1));
            x[0] = (tmp10 + tmp11 + half) >> Pass1Bits;
            x[4] = (tmp10 - tmp11 + half) >> Pass1Bits;
        }
        Vector256<int> z1 = (tmp12 + tmp13) * Fix0_541196100;
        x[2] = (z1 + (tmp13 * Fix0_765366865) + round) >> shift;
        x[6] = (z1 + (tmp12 * -Fix1_847759065) + round) >> shift;

        z1 = tmp4 + tmp7;
        Vector256<int> z2 = tmp5 + tmp6;
        Vector256<int> z3 = tmp4 + tmp6;
        Vector256<int> z4 = tmp5 + tmp7;
        Vector256<int> z5 = (z3 + z4) * Fix1_175875602;
        tmp4 *= Fix0_298631336;
        tmp5 *= Fix2_053119869;
        tmp6 *= Fix3_072711026;
        tmp7 *= Fix1_501321110;
        z1 *= -Fix0_899976223;
        z2 *= -Fix2_562915447;
        z3 = (z3 * -Fix1_961570560) + z5;
        z4 = (z4 * -Fix0_390180644) + z5;

        x[7] = (tmp4 + z1 + z3 + round) >> shift;
        x[5] = (tmp5 + z2 + z4 + round) >> shift;
        x[3] = (tmp6 + z2 + z3 + round) >> shift;
        x[1] = (tmp7 + z1 + z4 + round) >> shift;
    }

    // One islow pass in 32-bit lanes, the scalar arithmetic exactly; x holds inputs 0-7 and receives outputs 0-7.
    private static void Butterfly(Span<Vector128<int>> x, bool rows)
    {
        Vector128<int> tmp0 = x[0] + x[7],
            tmp7 = x[0] - x[7],
            tmp1 = x[1] + x[6],
            tmp6 = x[1] - x[6],
            tmp2 = x[2] + x[5],
            tmp5 = x[2] - x[5],
            tmp3 = x[3] + x[4],
            tmp4 = x[3] - x[4];

        Vector128<int> tmp10 = tmp0 + tmp3,
            tmp13 = tmp0 - tmp3,
            tmp11 = tmp1 + tmp2,
            tmp12 = tmp1 - tmp2;
        int shift = rows ? ConstBits - Pass1Bits : ConstBits + Pass1Bits;
        Vector128<int> round = Vector128.Create(1 << (shift - 1));
        if (rows)
        {
            x[0] = (tmp10 + tmp11) << Pass1Bits;
            x[4] = (tmp10 - tmp11) << Pass1Bits;
        }
        else
        {
            Vector128<int> half = Vector128.Create(1 << (Pass1Bits - 1));
            x[0] = (tmp10 + tmp11 + half) >> Pass1Bits;
            x[4] = (tmp10 - tmp11 + half) >> Pass1Bits;
        }
        Vector128<int> z1 = (tmp12 + tmp13) * Fix0_541196100;
        x[2] = (z1 + (tmp13 * Fix0_765366865) + round) >> shift;
        x[6] = (z1 + (tmp12 * -Fix1_847759065) + round) >> shift;

        z1 = tmp4 + tmp7;
        Vector128<int> z2 = tmp5 + tmp6;
        Vector128<int> z3 = tmp4 + tmp6;
        Vector128<int> z4 = tmp5 + tmp7;
        Vector128<int> z5 = (z3 + z4) * Fix1_175875602;
        tmp4 *= Fix0_298631336;
        tmp5 *= Fix2_053119869;
        tmp6 *= Fix3_072711026;
        tmp7 *= Fix1_501321110;
        z1 *= -Fix0_899976223;
        z2 *= -Fix2_562915447;
        z3 = (z3 * -Fix1_961570560) + z5;
        z4 = (z4 * -Fix0_390180644) + z5;

        x[7] = (tmp4 + z1 + z3 + round) >> shift;
        x[5] = (tmp5 + z2 + z4 + round) >> shift;
        x[3] = (tmp6 + z2 + z3 + round) >> shift;
        x[1] = (tmp7 + z1 + z4 + round) >> shift;
    }
}
