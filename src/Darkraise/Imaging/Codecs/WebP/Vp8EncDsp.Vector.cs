// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// The encoder's hottest functions in 128-bit lanes, each equal to its scalar twin.
internal static partial class Vp8EncDsp
{
    internal static void ITransformOneV128(ReadOnlySpan<byte> reference, ReadOnlySpan<short> input, Span<byte> dst)
    {
        Vector128<short> lower = Vector128.Create(input[..8]),
            upper = Vector128.Create(input.Slice(8, 8));
        (Vector128<int> x0, Vector128<int> x1, Vector128<int> x2, Vector128<int> x3) = Inverse(
            Vector128.WidenLower(lower),
            Vector128.WidenUpper(lower),
            Vector128.WidenLower(upper),
            Vector128.WidenUpper(upper)
        );
        (x0, x1, x2, x3) = Inverse(x0 + Vector128.Create(4), x1, x2, x3);
        Vp8Dsp.StoreRow(dst, Vp8Dsp.LoadRow(reference) + (x0 >> 3));
        Vp8Dsp.StoreRow(dst[Bps..], Vp8Dsp.LoadRow(reference[Bps..]) + (x1 >> 3));
        Vp8Dsp.StoreRow(dst[(2 * Bps)..], Vp8Dsp.LoadRow(reference[(2 * Bps)..]) + (x2 >> 3));
        Vp8Dsp.StoreRow(dst[(3 * Bps)..], Vp8Dsp.LoadRow(reference[(3 * Bps)..]) + (x3 >> 3));
    }

    // One pass over four rows, transposed for the next.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<int>, Vector128<int>, Vector128<int>, Vector128<int>) Inverse(
        Vector128<int> in0,
        Vector128<int> in1,
        Vector128<int> in2,
        Vector128<int> in3
    )
    {
        Vector128<int> a = in0 + in2,
            b = in0 - in2,
            c = Vp8Dsp.Mul2Lanes(in1) - Vp8Dsp.Mul1Lanes(in3),
            d = Vp8Dsp.Mul1Lanes(in1) + Vp8Dsp.Mul2Lanes(in3);
        Vp8Dsp.Transpose(
            a + d,
            b + c,
            b - c,
            a - d,
            out Vector128<int> r0,
            out Vector128<int> r1,
            out Vector128<int> r2,
            out Vector128<int> r3
        );
        return (r0, r1, r2, r3);
    }

    internal static void FTransformV128(ReadOnlySpan<byte> src, ReadOnlySpan<byte> reference, Span<short> output)
    {
        // The differences of pixels, then column k of them in the k-th vector.
        Vp8Dsp.Transpose(
            Vp8Dsp.LoadRow(src) - Vp8Dsp.LoadRow(reference),
            Vp8Dsp.LoadRow(src[Bps..]) - Vp8Dsp.LoadRow(reference[Bps..]),
            Vp8Dsp.LoadRow(src[(2 * Bps)..]) - Vp8Dsp.LoadRow(reference[(2 * Bps)..]),
            Vp8Dsp.LoadRow(src[(3 * Bps)..]) - Vp8Dsp.LoadRow(reference[(3 * Bps)..]),
            out Vector128<int> d0,
            out Vector128<int> d1,
            out Vector128<int> d2,
            out Vector128<int> d3
        );
        Vector128<int> a0 = d0 + d3,
            a1 = d1 + d2;
        Vector128<short> odd = InPairs(d1 - d2, d0 - d3);
        Vp8Dsp.Transpose(
            (a0 + a1) << 3,
            (SimdOps.MultiplyAddAdjacent(odd, Rotation) + Vector128.Create(1812)) >> 9,
            (a0 - a1) << 3,
            (SimdOps.MultiplyAddAdjacent(odd, Counter) + Vector128.Create(937)) >> 9,
            out Vector128<int> t0,
            out Vector128<int> t1,
            out Vector128<int> t2,
            out Vector128<int> t3
        );
        a0 = t0 + t3;
        a1 = t1 + t2;
        Vector128<int> a3 = t0 - t3;
        odd = InPairs(t1 - t2, a3);
        Vector128<int> seven = Vector128.Create(7);
        Vector128<int> o0 = (a0 + a1 + seven) >> 4,
            o1 =
                ((SimdOps.MultiplyAddAdjacent(odd, Rotation) + Vector128.Create(12000)) >> 16)
                + Vector128.Create(1)
                + Vector128.Equals(a3, Vector128<int>.Zero),
            o2 = (a0 - a1 + seven) >> 4,
            o3 = (SimdOps.MultiplyAddAdjacent(odd, Counter) + Vector128.Create(51000)) >> 16;
        Vector128.Narrow(o0, o1).CopyTo(output);
        Vector128.Narrow(o2, o3).CopyTo(output[8..]);
    }

    // a2 * 2217 + a3 * 5352 and a3 * 2217 - a2 * 5352 for a pair (a2, a3) of 16 bits, which both passes stay within.
    private static Vector128<short> Rotation => Vector128.Create(2217 | (5352 << 16)).AsInt16();

    private static Vector128<short> Counter => Vector128.Create((-5352 & 0xFFFF) | (2217 << 16)).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> InPairs(Vector128<int> low, Vector128<int> high) =>
        ((low & Vector128.Create(0xFFFF)) | (high << 16)).AsInt16();

    // Both blocks at once, a in the lower halves and b in the upper ones. The columns come first here: the transform
    // has no rounding, and the weights are symmetric.
    internal static int TDisto4x4V128(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, ReadOnlySpan<ushort> w)
    {
        (Vector128<short> v0, Vector128<short> v1, Vector128<short> v2, Vector128<short> v3) = Hadamard(
            LoadBoth(a, b),
            LoadBoth(a[Bps..], b[Bps..]),
            LoadBoth(a[(2 * Bps)..], b[(2 * Bps)..]),
            LoadBoth(a[(3 * Bps)..], b[(3 * Bps)..])
        );
        Vector128<short> x = SimdOps.ZipLower(v0, v2),
            y = SimdOps.ZipLower(v1, v3),
            z = SimdOps.ZipUpper(v0, v2),
            u = SimdOps.ZipUpper(v1, v3);
        Vector128<long> a01 = SimdOps.ZipLower(x, y).AsInt64(),
            a23 = SimdOps.ZipUpper(x, y).AsInt64(),
            b01 = SimdOps.ZipLower(z, u).AsInt64(),
            b23 = SimdOps.ZipUpper(z, u).AsInt64();
        (v0, v1, v2, v3) = Hadamard(
            Vector128.Create(a01.GetLower(), b01.GetLower()).AsInt16(),
            Vector128.Create(a01.GetUpper(), b01.GetUpper()).AsInt16(),
            Vector128.Create(a23.GetLower(), b23.GetLower()).AsInt16(),
            Vector128.Create(a23.GetUpper(), b23.GetUpper()).AsInt16()
        );
        Vector128<int> sum = Weigh(v0, w) + Weigh(v1, w[4..]) + Weigh(v2, w[8..]) + Weigh(v3, w[12..]);
        return Math.Abs(sum[2] + sum[3] - sum[0] - sum[1]) >> 5;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> LoadBoth(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b) =>
        Vector128
            .WidenLower(Vector128.Create(MemoryMarshal.Read<uint>(a), MemoryMarshal.Read<uint>(b), 0u, 0u).AsByte())
            .AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Weigh(Vector128<short> values, ReadOnlySpan<ushort> weights) =>
        SimdOps.MultiplyAddAdjacent(
            Vector128.Abs(values),
            Vector128.Create(MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(weights))).AsInt16()
        );

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static (Vector128<short>, Vector128<short>, Vector128<short>, Vector128<short>) Hadamard(
        Vector128<short> in0,
        Vector128<short> in1,
        Vector128<short> in2,
        Vector128<short> in3
    )
    {
        Vector128<short> a0 = in0 + in2,
            a1 = in1 + in3,
            a2 = in1 - in3,
            a3 = in0 - in2;
        return (a0 + a1, a3 + a2, a3 - a2, a0 - a1);
    }

    internal static int QuantizeBlockV128(Span<short> input, Span<short> output, Vp8Matrix mtx)
    {
        Vector128<short> in0 = Vector128.Create<short>(input[..8]),
            in1 = Vector128.Create<short>(input.Slice(8, 8));
        Vector128<short> low = Vector128.Narrow(
                Level(Vector128.WidenLower(in0), mtx, 0),
                Level(Vector128.WidenUpper(in0), mtx, 4)
            ),
            high = Vector128.Narrow(Level(Vector128.WidenLower(in1), mtx, 8), Level(Vector128.WidenUpper(in1), mtx, 12));
        (low * Vector128.Create<ushort>(mtx.Q.AsSpan(0, 8)).AsInt16()).CopyTo(input);
        (high * Vector128.Create<ushort>(mtx.Q.AsSpan(8, 8)).AsInt16()).CopyTo(input[8..]);

        // The zigzag order takes position 8 into the first half and 7 into the second.
        Vector128<short> first = Vector128.Shuffle(low, Vector128.Create(0, 1, 4, 8, 5, 2, 3, 6)).WithElement(3, high[0]);
        Vector128<short> second = Vector128.Shuffle(high, Vector128.Create(1, 4, 5, 2, 8, 3, 6, 7)).WithElement(4, low[7]);
        first.CopyTo(output);
        second.CopyTo(output[8..]);
        return (first | second) == Vector128<short>.Zero ? 0 : 1;
    }

    // The signed levels of four coefficients, 0 for one that does not pass its threshold.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Level(Vector128<int> coefficients, Vp8Matrix mtx, int at)
    {
        Vector128<int> sign = coefficients >> 31;
        Vector128<uint> magnitude = ((coefficients ^ sign) - sign).AsUInt32() + LoadWords(mtx.Sharpen, at);
        Vector128<uint> passes = Vector128.GreaterThan(magnitude, Vector128.Create<uint>(mtx.ZThresh.AsSpan(at, 4)));
        Vector128<uint> quotient =
            ((magnitude * LoadWords(mtx.IQ, at)) + Vector128.Create<uint>(mtx.Bias.AsSpan(at, 4))) >>> QFix;
        Vector128<int> level = (Vector128.Min(quotient, Vector128.Create((uint)MaxLevel)) & passes).AsInt32();
        return (level ^ sign) - sign;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<uint> LoadWords(ushort[] words, int at) =>
        Vector128.WidenLower(
            Vector128.CreateScalar(MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(words.AsSpan(at, 4)))).AsUInt16()
        );

    internal static int GetSSEV128(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b, int w, int h)
    {
        if (w == 4)
            return Vector128.Sum(Squares(Load4x4(a), Load4x4(b)));
        Vector128<int> sum = Vector128<int>.Zero;
        for (int y = 0; y < h; ++y)
        {
            ReadOnlySpan<byte> left = a.Slice(y * Bps, w),
                right = b.Slice(y * Bps, w);
            sum +=
                w == 16
                    ? Squares(Vector128.Create(left), Vector128.Create(right))
                    : Squares(
                        Vector128.CreateScalar(MemoryMarshal.Read<ulong>(left)).AsByte(),
                        Vector128.CreateScalar(MemoryMarshal.Read<ulong>(right)).AsByte()
                    );
        }
        return Vector128.Sum(sum);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Load4x4(ReadOnlySpan<byte> block) =>
        Vector128
            .Create(
                MemoryMarshal.Read<uint>(block),
                MemoryMarshal.Read<uint>(block[Bps..]),
                MemoryMarshal.Read<uint>(block[(2 * Bps)..]),
                MemoryMarshal.Read<uint>(block[(3 * Bps)..])
            )
            .AsByte();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Squares(Vector128<byte> a, Vector128<byte> b)
    {
        Vector128<short> low = Vector128.WidenLower(a).AsInt16() - Vector128.WidenLower(b).AsInt16(),
            high = Vector128.WidenUpper(a).AsInt16() - Vector128.WidenUpper(b).AsInt16();
        return SimdOps.MultiplyAddAdjacent(low, low) + SimdOps.MultiplyAddAdjacent(high, high);
    }

    // A bit for each of 16 coefficients that is not zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static uint NonZero(ReadOnlySpan<short> levels)
    {
        Vector128<sbyte> narrow = Vector128.NarrowWithSaturation(
            Vector128.Create(levels[..8]),
            Vector128.Create(levels.Slice(8, 8))
        );
        return ~Vector128.Equals(narrow, Vector128<sbyte>.Zero).ExtractMostSignificantBits() & 0xFFFF;
    }
}
