// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jidctint.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

// Islow8x8Scalar in 16-bit lanes with products of 32 bits, as libjpeg-turbo's own vector code computes it: pass 1 with a
// lane for each column, pass 2 with one for each row. A block whose numbers leave 16 bits on the way, which no encoder
// makes, goes to the scalar code.
internal static partial class JpegIdct
{
    // A column's magnitudes may add up to this: an output of pass 1 is then below 2^14, and the sum of two below 2^15.
    private const ushort MostInColumn = 2950;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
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

        ref short c = ref MemoryMarshal.GetReference(coefficients);
        ref short m = ref MemoryMarshal.GetReference(multipliers);
        Vector128<short> lost = Vector128<short>.Zero;
        Vector128<ushort> sum = Vector128<ushort>.Zero;
        Vector128<short> v0 = Dequantize(ref c, ref m, 0, ref lost, ref sum),
            v1 = Dequantize(ref c, ref m, 8, ref lost, ref sum),
            v2 = Dequantize(ref c, ref m, 16, ref lost, ref sum),
            v3 = Dequantize(ref c, ref m, 24, ref lost, ref sum),
            v4 = Dequantize(ref c, ref m, 32, ref lost, ref sum),
            v5 = Dequantize(ref c, ref m, 40, ref lost, ref sum),
            v6 = Dequantize(ref c, ref m, 48, ref lost, ref sum),
            v7 = Dequantize(ref c, ref m, 56, ref lost, ref sum);
        Vector128<short> wide = lost | Vector128.SubtractSaturate(sum, Vector128.Create(MostInColumn)).AsInt16();
        if (wide != Vector128<short>.Zero)
        {
            Islow8x8Scalar(coefficients, multipliers, output, stride);
            return;
        }

        Butterfly(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, ConstBits - Pass1Bits8);
        LaneBlocks.Transpose(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7);
        Butterfly(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, ConstBits + Pass1Bits8 + 3);

        // Each vector is a column; the samples are turned into rows once they are bytes.
        Vector128<byte> c04 = Samples(v0, v4),
            c15 = Samples(v1, v5),
            c26 = Samples(v2, v6),
            c37 = Samples(v3, v7);
        Vector128<byte> c02 = SimdOps.ZipLower(c04, c26),
            c46 = SimdOps.ZipUpper(c04, c26),
            c13 = SimdOps.ZipLower(c15, c37),
            c57 = SimdOps.ZipUpper(c15, c37);
        Vector128<int> left = SimdOps.ZipLower(c02, c13).AsInt32(),
            left4 = SimdOps.ZipUpper(c02, c13).AsInt32(),
            right = SimdOps.ZipLower(c46, c57).AsInt32(),
            right4 = SimdOps.ZipUpper(c46, c57).AsInt32();
        ref byte to = ref MemoryMarshal.GetReference(output);
        StoreRows(SimdOps.ZipLower(left, right), ref to, stride);
        StoreRows(SimdOps.ZipUpper(left, right), ref Unsafe.Add(ref to, 2 * stride), stride);
        StoreRows(SimdOps.ZipLower(left4, right4), ref Unsafe.Add(ref to, 4 * stride), stride);
        StoreRows(SimdOps.ZipUpper(left4, right4), ref Unsafe.Add(ref to, 6 * stride), stride);
    }

    // lost takes bits where a product needs more than 16 of them, sum the magnitudes.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Dequantize(
        ref short coefficients,
        ref short multipliers,
        int at,
        ref Vector128<short> lost,
        ref Vector128<ushort> sum
    )
    {
        Vector128<short> coefficient = Vector128.LoadUnsafe(ref coefficients, (nuint)at),
            multiplier = Vector128.LoadUnsafe(ref multipliers, (nuint)at);
        Vector128<short> product = coefficient * multiplier;
        lost |= SimdOps.MultiplyHigh(coefficient, multiplier) ^ (product >> 15);
        sum = Vector128.AddSaturate(sum, Vector128.Abs(product).AsUInt16());
        return product;
    }

    // The low ten bits with their sign, as the range limit table reads them, kept within -128 to 127 and then raised.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Samples(Vector128<short> a, Vector128<short> b) =>
        Vector128.NarrowWithSaturation((a << 6) >> 6, (b << 6) >> 6).AsByte() ^ Vector128.Create((byte)0x80);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void StoreRows(Vector128<int> rows, ref byte output, int stride)
    {
        Unsafe.WriteUnaligned(ref output, rows.AsUInt64().ToScalar());
        Unsafe.WriteUnaligned(ref Unsafe.Add(ref output, stride), rows.AsUInt64().GetElement(1));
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

    // One islow pass; the vectors hold inputs 0-7 and receive outputs 0-7.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Butterfly(
        ref Vector128<short> v0,
        ref Vector128<short> v1,
        ref Vector128<short> v2,
        ref Vector128<short> v3,
        ref Vector128<short> v4,
        ref Vector128<short> v5,
        ref Vector128<short> v6,
        ref Vector128<short> v7,
        [ConstantExpected] int shift
    )
    {
        Vector128<short> low = SimdOps.ZipLower(v2, v6),
            high = SimdOps.ZipUpper(v2, v6);
        Vector128<int> low2 = JpegDctLanes.Sum(low, Fix0_541196100, Fix0_541196100 - Fix1_847759065),
            high2 = JpegDctLanes.Sum(high, Fix0_541196100, Fix0_541196100 - Fix1_847759065),
            low3 = JpegDctLanes.Sum(low, Fix0_541196100 + Fix0_765366865, Fix0_541196100),
            high3 = JpegDctLanes.Sum(high, Fix0_541196100 + Fix0_765366865, Fix0_541196100);
        low = SimdOps.ZipLower(v0, v4);
        high = SimdOps.ZipUpper(v0, v4);
        Vector128<int> low0 = JpegDctLanes.Sum(low, 1 << ConstBits, 1 << ConstBits),
            high0 = JpegDctLanes.Sum(high, 1 << ConstBits, 1 << ConstBits),
            low1 = JpegDctLanes.Sum(low, 1 << ConstBits, -(1 << ConstBits)),
            high1 = JpegDctLanes.Sum(high, 1 << ConstBits, -(1 << ConstBits));
        JpegDctLanes.Odd(
            v7,
            v5,
            v3,
            v1,
            out JpegDctLanes.Wide tmp0,
            out JpegDctLanes.Wide tmp1,
            out JpegDctLanes.Wide tmp2,
            out JpegDctLanes.Wide tmp3
        );

        Vector128<int> lowEven = low0 + low3,
            highEven = high0 + high3;
        v0 = JpegDctLanes.Descale(lowEven + tmp3.Low, highEven + tmp3.High, shift);
        v7 = JpegDctLanes.Descale(lowEven - tmp3.Low, highEven - tmp3.High, shift);
        lowEven = low1 + low2;
        highEven = high1 + high2;
        v1 = JpegDctLanes.Descale(lowEven + tmp2.Low, highEven + tmp2.High, shift);
        v6 = JpegDctLanes.Descale(lowEven - tmp2.Low, highEven - tmp2.High, shift);
        lowEven = low1 - low2;
        highEven = high1 - high2;
        v2 = JpegDctLanes.Descale(lowEven + tmp1.Low, highEven + tmp1.High, shift);
        v5 = JpegDctLanes.Descale(lowEven - tmp1.Low, highEven - tmp1.High, shift);
        lowEven = low0 - low3;
        highEven = high0 - high3;
        v3 = JpegDctLanes.Descale(lowEven + tmp0.Low, highEven + tmp0.High, shift);
        v4 = JpegDctLanes.Descale(lowEven - tmp0.Low, highEven - tmp0.High, shift);
    }
}
