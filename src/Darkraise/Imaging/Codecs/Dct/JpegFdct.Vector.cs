// Origin: https://github.com/libjpeg-turbo/libjpeg-turbo/blob/3.1.4.1/src/jfdctint.c and src/jcdctmgr.c
// Version: 3.1.4.1, ported to C#.
// Licence: IJG License and Modified (3-clause) BSD License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dct;

// TransformScalar in 16-bit lanes with products of 32 bits, as libjpeg-turbo's own vector code computes it: samples of 8
// bits never leave 16 on the way. Pass 1 has a lane for each row, pass 2 one for each column.
internal static partial class JpegFdct
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void TransformV128(ReadOnlySpan<byte> samples, int stride, JpegQuantizer quantizer, Span<short> output)
    {
        CheckTransform(samples.Length, stride, output.Length);
        ref byte from = ref MemoryMarshal.GetReference(samples);
        Vector128<short> v0 = Line(ref from, 0),
            v1 = Line(ref from, stride),
            v2 = Line(ref from, 2 * stride),
            v3 = Line(ref from, 3 * stride),
            v4 = Line(ref from, 4 * stride),
            v5 = Line(ref from, 5 * stride),
            v6 = Line(ref from, 6 * stride),
            v7 = Line(ref from, 7 * stride);

        LaneBlocks.Transpose(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7);
        Butterfly(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, rows: true);
        LaneBlocks.Transpose(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7);
        Butterfly(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, rows: false);

        ref ushort lanes = ref MemoryMarshal.GetArrayDataReference(quantizer.Lanes);
        ref short to = ref MemoryMarshal.GetReference(output);
        Quantize(v0, ref lanes, 0).StoreUnsafe(ref to);
        Quantize(v1, ref lanes, 8).StoreUnsafe(ref to, 8);
        Quantize(v2, ref lanes, 16).StoreUnsafe(ref to, 16);
        Quantize(v3, ref lanes, 24).StoreUnsafe(ref to, 24);
        Quantize(v4, ref lanes, 32).StoreUnsafe(ref to, 32);
        Quantize(v5, ref lanes, 40).StoreUnsafe(ref to, 40);
        Quantize(v6, ref lanes, 48).StoreUnsafe(ref to, 48);
        Quantize(v7, ref lanes, 56).StoreUnsafe(ref to, 56);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Line(ref byte samples, int at)
    {
        ulong line = Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref samples, at));
        return Vector128.WidenLower(Vector128.CreateScalarUnsafe(line).AsByte()).AsInt16() - Vector128.Create((short)128);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Quantize(Vector128<short> value, ref ushort lanes, int i)
    {
        Vector128<short> sign = value >> 15;
        Vector128<ushort> sum = ((value ^ sign) - sign).AsUInt16() + Vector128.LoadUnsafe(ref lanes, (nuint)(64 + i));
        Vector128<ushort> quotient = SimdOps.MultiplyHigh(
            SimdOps.MultiplyHigh(sum, Vector128.LoadUnsafe(ref lanes, (nuint)i)),
            Vector128.LoadUnsafe(ref lanes, (nuint)(128 + i))
        );
        return (quotient.AsInt16() ^ sign) - sign;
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
        bool rows
    )
    {
        Vector128<short> tmp0 = v0 + v7,
            tmp7 = v0 - v7,
            tmp1 = v1 + v6,
            tmp6 = v1 - v6,
            tmp2 = v2 + v5,
            tmp5 = v2 - v5,
            tmp3 = v3 + v4,
            tmp4 = v3 - v4;
        Vector128<short> tmp10 = tmp0 + tmp3,
            tmp13 = tmp0 - tmp3,
            tmp11 = tmp1 + tmp2,
            tmp12 = tmp1 - tmp2;
        if (rows)
        {
            v0 = (tmp10 + tmp11) << Pass1Bits;
            v4 = (tmp10 - tmp11) << Pass1Bits;
        }
        else
        {
            Vector128<short> half = Vector128.Create((short)(1 << (Pass1Bits - 1)));
            v0 = (tmp10 + tmp11 + half) >> Pass1Bits;
            v4 = (tmp10 - tmp11 + half) >> Pass1Bits;
        }

        int shift = rows ? ConstBits - Pass1Bits : ConstBits + Pass1Bits;
        Vector128<short> low = SimdOps.ZipLower(tmp12, tmp13),
            high = SimdOps.ZipUpper(tmp12, tmp13);
        v2 = JpegDctLanes.Descale(
            JpegDctLanes.Sum(low, Fix0_541196100, Fix0_541196100 + Fix0_765366865),
            JpegDctLanes.Sum(high, Fix0_541196100, Fix0_541196100 + Fix0_765366865),
            shift
        );
        v6 = JpegDctLanes.Descale(
            JpegDctLanes.Sum(low, Fix0_541196100 - Fix1_847759065, Fix0_541196100),
            JpegDctLanes.Sum(high, Fix0_541196100 - Fix1_847759065, Fix0_541196100),
            shift
        );
        JpegDctLanes.Odd(
            tmp4,
            tmp5,
            tmp6,
            tmp7,
            out JpegDctLanes.Wide out4,
            out JpegDctLanes.Wide out5,
            out JpegDctLanes.Wide out6,
            out JpegDctLanes.Wide out7
        );
        v7 = JpegDctLanes.Descale(out4.Low, out4.High, shift);
        v5 = JpegDctLanes.Descale(out5.Low, out5.High, shift);
        v3 = JpegDctLanes.Descale(out6.Low, out6.High, shift);
        v1 = JpegDctLanes.Descale(out7.Low, out7.High, shift);
    }
}
