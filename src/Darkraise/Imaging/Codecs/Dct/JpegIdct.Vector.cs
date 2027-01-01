// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jidctint.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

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
        if (IsFlat(coefficients))
        {
            Fill(coefficients[0] * multipliers[0], output, stride);
            return;
        }

        LaneBlock256 v = default;
        Vector256<int> acZero = Vector256<int>.AllBitsSet;
        for (int k = 0; k < 8; k++)
        {
            Vector256<int> c = Widen256(coefficients.Slice(k * 8, 8));
            v[k] = c * Widen256(multipliers.Slice(k * 8, 8));
            if (k > 0)
                acZero &= Vector256.Equals(c, Vector256<int>.Zero);
        }
        Vector256<int> dc = v[0] << Pass1Bits8;
        Butterfly(ref v, ConstBits - Pass1Bits8);
        for (int k = 0; k < 8; k++)
            v[k] = Vector256.ConditionalSelect(acZero, dc, v[k]);

        LaneBlocks.Transpose(ref v);
        acZero = Vector256<int>.AllBitsSet;
        for (int k = 1; k < 8; k++)
            acZero &= Vector256.Equals(v[k], Vector256<int>.Zero);
        dc = (v[0] + Vector256.Create(1 << (Pass1Bits8 + 2))) >> (Pass1Bits8 + 3);
        Butterfly(ref v, ConstBits + Pass1Bits8 + 3);
        for (int k = 0; k < 8; k++)
            v[k] = Vector256.ConditionalSelect(acZero, dc, v[k]);

        // Each vector is a column: rows 0-3 in its lower half, rows 4-7 in its upper one.
        Vector256<short> c04 = Trim(v[0], v[4]),
            c15 = Trim(v[1], v[5]),
            c26 = Trim(v[2], v[6]),
            c37 = Trim(v[3], v[7]);
        Vector256<int> c01 = SimdOps.ZipLower(c04, c15).AsInt32(),
            c23 = SimdOps.ZipLower(c26, c37).AsInt32(),
            c45 = SimdOps.ZipUpper(c04, c15).AsInt32(),
            c67 = SimdOps.ZipUpper(c26, c37).AsInt32();
        Vector256<short> rows01Left = SimdOps.ZipLower(c01, c23).AsInt16(),
            rows23Left = SimdOps.ZipUpper(c01, c23).AsInt16(),
            rows01Right = SimdOps.ZipLower(c45, c67).AsInt16(),
            rows23Right = SimdOps.ZipUpper(c45, c67).AsInt16();
        StoreRows(rows01Left.GetLower(), rows01Right.GetLower(), output, stride);
        StoreRows(rows23Left.GetLower(), rows23Right.GetLower(), output[(2 * stride)..], stride);
        StoreRows(rows01Left.GetUpper(), rows01Right.GetUpper(), output[(4 * stride)..], stride);
        StoreRows(rows23Left.GetUpper(), rows23Right.GetUpper(), output[(6 * stride)..], stride);
    }

    // The low ten bits with their sign, as the range limit table reads them.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<short> Trim(Vector256<int> a, Vector256<int> b) =>
        SimdOps.NarrowHalves((a << 22) >> 22, (b << 22) >> 22);

    // Two rows, the first four samples of each in left and the others in right, kept within -128 to 127 and then raised.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreRows(Vector128<short> left, Vector128<short> right, Span<byte> output, int stride)
    {
        Vector128<byte> samples = Vector128.NarrowWithSaturation(left, right).AsByte() ^ Vector128.Create((byte)0x80);
        Vector128<ulong> rows = Vector128.Shuffle(samples.AsInt32(), Vector128.Create(0, 2, 1, 3)).AsUInt64();
        BinaryPrimitives.WriteUInt64LittleEndian(output, rows[0]);
        BinaryPrimitives.WriteUInt64LittleEndian(output[stride..], rows[1]);
    }

    public static void Islow8x8V128(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        Span<byte> output,
        int stride
    )
    {
        CheckArguments(coefficients.Length, multipliers.Length, output.Length, stride);
        if (IsFlat(coefficients))
        {
            Fill(coefficients[0] * multipliers[0], output, stride);
            return;
        }

        LaneBlock128 left = default,
            right = default;
        Rows(ref left, coefficients, multipliers, 0);
        Rows(ref right, coefficients, multipliers, 1);
        LaneBlocks.Transpose(ref left, ref right);
        Columns(ref left);
        Columns(ref right);
        LaneBlocks.Transpose(ref left, ref right);
        for (int k = 0; k < 8; k++)
        {
            Vector128<ushort> row = Vector128.Narrow(left[k], right[k]).AsUInt16();
            Vector128.Narrow(row, row).GetLower().CopyTo(output.Slice(k * stride, 8));
        }
    }

    private static void Rows(ref LaneBlock128 v, ReadOnlySpan<short> coefficients, ReadOnlySpan<short> multipliers, int half)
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
        Butterfly(ref v, ConstBits - Pass1Bits8);
        for (int k = 0; k < 8; k++)
            v[k] = Vector128.ConditionalSelect(acZero, dc, v[k]);
    }

    private static void Columns(ref LaneBlock128 v)
    {
        Vector128<int> acZero = Vector128<int>.AllBitsSet;
        for (int k = 1; k < 8; k++)
            acZero &= Vector128.Equals(v[k], Vector128<int>.Zero);
        Vector128<int> dc = (v[0] + Vector128.Create(1 << (Pass1Bits8 + 2))) >> (Pass1Bits8 + 3);
        Butterfly(ref v, ConstBits + Pass1Bits8 + 3);
        for (int k = 0; k < 8; k++)
            v[k] = Limit(Vector128.ConditionalSelect(acZero, dc, v[k]));
    }

    // Whether the block is its first coefficient alone, as many of a smooth picture are.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsFlat(ReadOnlySpan<short> coefficients)
    {
        Vector128<short> any = Vector128.Create<short>(coefficients[..8]).WithElement(0, (short)0);
        for (int k = 8; k < 64; k += 8)
            any |= Vector128.Create<short>(coefficients.Slice(k, 8));
        return any == Vector128<short>.Zero;
    }

    // The two shortcuts one behind the other.
    private static void Fill(int dc, Span<byte> output, int stride)
    {
        int value = ((dc << Pass1Bits8) + (1 << (Pass1Bits8 + 2))) >> (Pass1Bits8 + 3);
        byte sample = (byte)Math.Clamp(((value << 22) >> 22) + 128, 0, 255);
        for (int k = 0; k < 8; k++)
            output.Slice(k * stride, 8).Fill(sample);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Widen256(ReadOnlySpan<short> eight) =>
        Vector256.WidenLower(Vector128.Create<short>(eight).ToVector256Unsafe());

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Widen128(ReadOnlySpan<short> eight, int half)
    {
        Vector128<short> row = Vector128.Create<short>(eight);
        return half == 0 ? Vector128.WidenLower(row) : Vector128.WidenUpper(row);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Limit(Vector128<int> x) =>
        Vector128.Clamp(((x << 22) >> 22) + Vector128.Create(128), Vector128<int>.Zero, Vector128.Create(255));

    // One islow pass in 32-bit lanes, the scalar arithmetic exactly; x holds inputs 0-7 and receives outputs 0-7.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Butterfly(ref LaneBlock256 x, int shift)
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Butterfly(ref LaneBlock128 x, int shift)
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
