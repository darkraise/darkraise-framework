// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jidctred.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

// jpeg_idct_4x4 on four columns or rows at once, in 32 bits. False, with nothing written, for a block whose numbers are too
// large for them, which no encoder makes of samples.
internal static partial class JpegIdct
{
    // No sum leaves 32 bits below these: its weights are 2 for the first term and at most 7.2 for the others together, all
    // times 2^13.
    private const int MostFirst = 1 << 16;
    private const int MostOther = 16_000;

    internal static bool TryIslow4x4V128(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        Span<byte> output,
        int stride
    )
    {
        (Vector128<int> a0, Vector128<int> b0) = Dequantize(coefficients, multipliers, 0);
        (Vector128<int> a1, Vector128<int> b1) = Dequantize(coefficients, multipliers, 8);
        (Vector128<int> a2, Vector128<int> b2) = Dequantize(coefficients, multipliers, 16);
        (Vector128<int> a3, Vector128<int> b3) = Dequantize(coefficients, multipliers, 24);
        (Vector128<int> a5, Vector128<int> b5) = Dequantize(coefficients, multipliers, 40);
        (Vector128<int> a6, Vector128<int> b6) = Dequantize(coefficients, multipliers, 48);
        (Vector128<int> a7, Vector128<int> b7) = Dequantize(coefficients, multipliers, 56);
        if (!Fits(a0, a1, a2, a3, a5, a6, a7) || !Fits(b0, b1, b2, b3, b5, b6, b7))
            return false;

        const int Pass1Shift = ConstBits - Pass1Bits8 + 1,
            Pass2Shift = ConstBits + Pass1Bits8 + 3 + 1;
        Reduce(ref a0, ref a1, ref a2, ref a3, a5, a6, a7, Pass1Shift);
        Reduce(ref b0, ref b1, ref b2, ref b3, b5, b6, b7, Pass1Shift);
        (a0, a1, a2, a3) = LaneBlocks.Turn(a0, a1, a2, a3);
        (b0, b1, b2, b3) = LaneBlocks.Turn(b0, b1, b2, b3);
        // b0 holds column 4, which the second pass never reads.
        if (!Fits(a0, a1, a2, a3, b1, b2, b3))
            return false;
        Reduce(ref a0, ref a1, ref a2, ref a3, b1, b2, b3, Pass2Shift);
        (a0, a1, a2, a3) = LaneBlocks.Turn(a0, a1, a2, a3);

        // Within these the table of RangeLimit is a clamp.
        Vector128<int> most = Vector128.Create(511);
        Vector128<int> largest = Vector128.Max(
            Vector128.Max(Vector128.Abs(a0), Vector128.Abs(a1)),
            Vector128.Max(Vector128.Abs(a2), Vector128.Abs(a3))
        );
        if (Vector128.GreaterThanAny(largest, most))
            return false;
        Vector128<short> center = Vector128.Create((short)128);
        Vector128<uint> rows = Vector128
            .NarrowWithSaturation(Clamp(Vector128.Narrow(a0, a1) + center), Clamp(Vector128.Narrow(a2, a3) + center))
            .AsUInt32();
        for (int y = 0; y < 4; y++)
            BinaryPrimitives.WriteUInt32LittleEndian(output[(y * stride)..], rows[y]);
        return true;
    }

    private static Vector128<ushort> Clamp(Vector128<short> samples) =>
        Vector128.Min(Vector128.Max(samples, Vector128<short>.Zero), Vector128.Create((short)255)).AsUInt16();

    private static (Vector128<int> Low, Vector128<int> High) Dequantize(
        ReadOnlySpan<short> coefficients,
        ReadOnlySpan<short> multipliers,
        int at
    )
    {
        (Vector128<int> c0, Vector128<int> c1) = Vector128.Widen(Vector128.Create(coefficients.Slice(at, 8)));
        (Vector128<int> m0, Vector128<int> m1) = Vector128.Widen(Vector128.Create(multipliers.Slice(at, 8)));
        return (c0 * m0, c1 * m1);
    }

    private static bool Fits(
        Vector128<int> d0,
        Vector128<int> d1,
        Vector128<int> d2,
        Vector128<int> d3,
        Vector128<int> d5,
        Vector128<int> d6,
        Vector128<int> d7
    )
    {
        Vector128<int> others = Vector128.Max(
            Vector128.Max(
                Vector128.Max(Vector128.Abs(d1), Vector128.Abs(d2)),
                Vector128.Max(Vector128.Abs(d3), Vector128.Abs(d5))
            ),
            Vector128.Max(Vector128.Abs(d6), Vector128.Abs(d7))
        );
        return Vector128.LessThanOrEqualAll(Vector128.Abs(d0), Vector128.Create(MostFirst))
            && Vector128.LessThanOrEqualAll(others, Vector128.Create(MostOther));
    }

    private static void Reduce(
        ref Vector128<int> d0,
        ref Vector128<int> d1,
        ref Vector128<int> d2,
        ref Vector128<int> d3,
        Vector128<int> d5,
        Vector128<int> d6,
        Vector128<int> d7,
        int shift
    )
    {
        Vector128<int> round = Vector128.Create(1 << (shift - 1));
        Vector128<int> first = (d0 << (ConstBits + 1)) + round;
        Vector128<int> even = (d2 * Fix1_847759065) - (d6 * Fix0_765366865);
        Vector128<int> tmp10 = first + even;
        Vector128<int> tmp12 = first - even;
        Vector128<int> tmp0 = (d5 * Fix1_451774981) - (d7 * Fix0_211164243) - (d3 * Fix2_172734803) + (d1 * Fix1_061594337);
        Vector128<int> tmp2 = (d3 * Fix0_899976223) - (d7 * Fix0_509795579) - (d5 * Fix0_601344887) + (d1 * Fix2_562915447);
        d0 = (tmp10 + tmp2) >> shift;
        d3 = (tmp10 - tmp2) >> shift;
        d1 = (tmp12 + tmp0) >> shift;
        d2 = (tmp12 - tmp0) >> shift;
    }
}
