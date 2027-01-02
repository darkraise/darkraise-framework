// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jfdctint.c and src/jcdctmgr.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

// Islow8x8Scalar in 32-bit lanes: pass 1 with one lane per row, pass 2 with one lane per column. QuantizeScalar in
// 32-bit lanes, the product widened to 64 bits and shifted per lane one bit of the count at a time, the count taken
// modulo 64 as C#'s scalar shift takes it.
internal static partial class JpegFdct
{
    public static void Islow8x8V256(Span<int> block)
    {
        CheckBlock(block.Length);
        LaneBlock256 v = default;
        for (int k = 0; k < 8; k++)
            v[k] = Vector256.Create<int>(block.Slice(k * 8, 8));
        Islow8x8(ref v);
        for (int k = 0; k < 8; k++)
            v[k].CopyTo(block.Slice(k * 8, 8));
    }

    public static void TransformV256(ReadOnlySpan<byte> samples, int stride, ReadOnlySpan<int> divisors, Span<short> output)
    {
        CheckQuantize(64, divisors.Length, output.Length);
        LaneBlock256 v = default;
        for (int k = 0; k < 8; k++)
        {
            Vector128<byte> line = Vector128
                .Create(BinaryPrimitives.ReadUInt64LittleEndian(samples.Slice(k * stride, 8)), 0)
                .AsByte();
            v[k] = Vector256.WidenLower(Vector128.WidenLower(line).ToVector256Unsafe()).AsInt32() - Vector256.Create(128);
        }
        Islow8x8(ref v);
        for (int k = 0; k < 8; k += 2)
            Vector256
                .Narrow(Quantize256(v[k], divisors, k * 8), Quantize256(v[k + 1], divisors, (k + 1) * 8))
                .CopyTo(output.Slice(k * 8, 16));
    }

    private static void Islow8x8(ref LaneBlock256 v)
    {
        LaneBlocks.Transpose(ref v);
        Butterfly(ref v, rows: true);
        LaneBlocks.Transpose(ref v);
        Butterfly(ref v, rows: false);
    }

    public static void Islow8x8V128(Span<int> block)
    {
        CheckBlock(block.Length);
        LaneBlock128 left = default,
            right = default;
        for (int k = 0; k < 8; k++)
        {
            left[k] = Vector128.Create<int>(block.Slice(k * 8, 4));
            right[k] = Vector128.Create<int>(block.Slice((k * 8) + 4, 4));
        }
        Islow8x8(ref left, ref right);
        for (int k = 0; k < 8; k++)
        {
            left[k].CopyTo(block.Slice(k * 8, 4));
            right[k].CopyTo(block.Slice((k * 8) + 4, 4));
        }
    }

    public static void TransformV128(ReadOnlySpan<byte> samples, int stride, ReadOnlySpan<int> divisors, Span<short> output)
    {
        CheckQuantize(64, divisors.Length, output.Length);
        LaneBlock128 left = default,
            right = default;
        for (int k = 0; k < 8; k++)
        {
            ulong line = BinaryPrimitives.ReadUInt64LittleEndian(samples.Slice(k * stride, 8));
            Vector128<ushort> row = Vector128.WidenLower(Vector128.CreateScalarUnsafe(line).AsByte());
            left[k] = Vector128.WidenLower(row).AsInt32() - Vector128.Create(128);
            right[k] = Vector128.WidenUpper(row).AsInt32() - Vector128.Create(128);
        }
        Islow8x8(ref left, ref right);
        for (int k = 0; k < 8; k++)
            Vector128
                .Narrow(Quantize128(left[k], divisors, k * 8), Quantize128(right[k], divisors, (k * 8) + 4))
                .CopyTo(output.Slice(k * 8, 8));
    }

    private static void Islow8x8(ref LaneBlock128 left, ref LaneBlock128 right)
    {
        LaneBlocks.Transpose(ref left, ref right);
        Butterfly(ref left, rows: true);
        Butterfly(ref right, rows: true);
        LaneBlocks.Transpose(ref left, ref right);
        Butterfly(ref left, rows: false);
        Butterfly(ref right, rows: false);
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

    private static Vector256<int> Quantize256(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, int i) =>
        Quantize256(Vector256.Create<int>(block.Slice(i, 8)), divisors, i);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<int> Quantize256(Vector256<int> temp, ReadOnlySpan<int> divisors, int i)
    {
        Vector256<uint> reciprocal = Vector256.Create<int>(divisors.Slice(i, 8)).AsUInt32();
        Vector256<uint> correction = Vector256.Create<int>(divisors.Slice(64 + i, 8)).AsUInt32();
        Vector256<uint> shift =
            (Vector256.Create<int>(divisors.Slice(192 + i, 8)) + Vector256.Create(32)).AsUInt32() & Vector256.Create(63u);
        Vector256<int> sign = temp >> 31;

        Vector256<uint> sum = ((temp ^ sign) - sign).AsUInt32() + correction;
        Vector256<ulong> even = SimdOps.MultiplyEvenShift(
            sum,
            reciprocal,
            shift.AsUInt64() & Vector256.Create((ulong)uint.MaxValue)
        );
        Vector256<ulong> odd = SimdOps.MultiplyEvenShift(
            (sum.AsUInt64() >> 32).AsUInt32(),
            (reciprocal.AsUInt64() >> 32).AsUInt32(),
            shift.AsUInt64() >> 32
        );
        Vector256<int> quotient = ((even & Vector256.Create((ulong)uint.MaxValue)) | (odd << 32)).AsInt32();
        return (quotient ^ sign) - sign;
    }

    private static Vector128<int> Quantize128(ReadOnlySpan<int> block, ReadOnlySpan<int> divisors, int i) =>
        Quantize128(Vector128.Create<int>(block.Slice(i, 4)), divisors, i);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Quantize128(Vector128<int> temp, ReadOnlySpan<int> divisors, int i)
    {
        Vector128<uint> reciprocal = Vector128.Create<int>(divisors.Slice(i, 4)).AsUInt32();
        Vector128<uint> correction = Vector128.Create<int>(divisors.Slice(64 + i, 4)).AsUInt32();
        Vector128<uint> shift =
            (Vector128.Create<int>(divisors.Slice(192 + i, 4)) + Vector128.Create(32)).AsUInt32() & Vector128.Create(63u);
        Vector128<int> sign = temp >> 31;

        Vector128<uint> sum = ((temp ^ sign) - sign).AsUInt32() + correction;
        Vector128<ulong> even = SimdOps.MultiplyEvenShift(
            sum,
            reciprocal,
            shift.AsUInt64() & Vector128.Create((ulong)uint.MaxValue)
        );
        Vector128<ulong> odd = SimdOps.MultiplyEvenShift(
            (sum.AsUInt64() >> 32).AsUInt32(),
            (reciprocal.AsUInt64() >> 32).AsUInt32(),
            shift.AsUInt64() >> 32
        );
        Vector128<int> quotient = ((even & Vector128.Create((ulong)uint.MaxValue)) | (odd << 32)).AsInt32();
        return (quotient ^ sign) - sign;
    }

    // One islow pass in 32-bit lanes, the scalar arithmetic exactly; x holds inputs 0-7 and receives outputs 0-7.
    private static void Butterfly(ref LaneBlock256 x, bool rows)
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
    private static void Butterfly(ref LaneBlock128 x, bool rows)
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
