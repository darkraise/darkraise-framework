// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/dsp/enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.WebP;

// The encoder's transforms and measures on two 4x4 blocks at once, one in the lower four 16-bit lanes and one in the upper
// four. Nothing passes 16 bits on what an encoder makes of 8-bit samples.
internal static partial class Vp8EncDsp
{
    // Rows to columns of both blocks.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Turn(ref Vector128<short> r0, ref Vector128<short> r1, ref Vector128<short> r2, ref Vector128<short> r3)
    {
        Vector128<int> a01 = SimdOps.ZipLower(r0, r1).AsInt32(),
            b01 = SimdOps.ZipUpper(r0, r1).AsInt32(),
            a23 = SimdOps.ZipLower(r2, r3).AsInt32(),
            b23 = SimdOps.ZipUpper(r2, r3).AsInt32();
        Vector128<long> a0 = SimdOps.ZipLower(a01, a23).AsInt64(),
            a1 = SimdOps.ZipUpper(a01, a23).AsInt64(),
            b0 = SimdOps.ZipLower(b01, b23).AsInt64(),
            b1 = SimdOps.ZipUpper(b01, b23).AsInt64();
        r0 = Lowers(a0, b0);
        r1 = Uppers(a0, b0);
        r2 = Lowers(a1, b1);
        r3 = Uppers(a1, b1);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Lowers(Vector128<long> a, Vector128<long> b) => SimdOps.ZipLower(a, b).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Uppers(Vector128<long> a, Vector128<long> b) => SimdOps.ZipUpper(a, b).AsInt16();

    // Four samples of each of two rows.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> TwoRows(ref byte a, ref byte b, int row) =>
        Vector128
            .WidenLower(
                SimdOps
                    .ZipLower(
                        Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref a, row * Bps))),
                        Vector128.CreateScalarUnsafe(Unsafe.ReadUnaligned<int>(ref Unsafe.Add(ref b, row * Bps)))
                    )
                    .AsByte()
            )
            .AsInt16();

    // FTransform of two blocks from their differences; the result has the coefficients in order, four of each block.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Forward(
        ref Vector128<short> r0,
        ref Vector128<short> r1,
        ref Vector128<short> r2,
        ref Vector128<short> r3
    )
    {
        Turn(ref r0, ref r1, ref r2, ref r3);
        Vector128<short> a0 = r0 + r3,
            a1 = r1 + r2,
            a2 = r1 - r2,
            a3 = r0 - r3;
        r0 = (a0 + a1) << 3;
        r1 = Rotated(a2, a3, Rotation, 1812, 9);
        r2 = (a0 - a1) << 3;
        r3 = Rotated(a2, a3, Counter, 937, 9);
        Turn(ref r0, ref r1, ref r2, ref r3);
        a0 = r0 + r3;
        a1 = r1 + r2;
        a2 = r1 - r2;
        a3 = r0 - r3;
        Vector128<short> seven = Vector128.Create((short)7);
        r0 = (a0 + a1 + seven) >> 4;
        r1 = Rotated(a2, a3, Rotation, 12000, 16) + Vector128<short>.One + Vector128.Equals(a3, Vector128<short>.Zero);
        r2 = (a0 - a1 + seven) >> 4;
        r3 = Rotated(a2, a3, Counter, 51000, 16);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Rotated(
        Vector128<short> a2,
        Vector128<short> a3,
        Vector128<short> by,
        int round,
        int shift
    ) =>
        Vector128.Narrow(
            (SimdOps.MultiplyAddAdjacent(SimdOps.ZipLower(a2, a3), by) + Vector128.Create(round)) >> shift,
            (SimdOps.MultiplyAddAdjacent(SimdOps.ZipUpper(a2, a3), by) + Vector128.Create(round)) >> shift
        );

    // Block after block from four coefficients of each.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Store(
        Vector128<short> r0,
        Vector128<short> r1,
        Vector128<short> r2,
        Vector128<short> r3,
        ref short output
    )
    {
        Lowers(r0.AsInt64(), r1.AsInt64()).StoreUnsafe(ref output);
        Lowers(r2.AsInt64(), r3.AsInt64()).StoreUnsafe(ref output, 8);
        Uppers(r0.AsInt64(), r1.AsInt64()).StoreUnsafe(ref output, 16);
        Uppers(r2.AsInt64(), r3.AsInt64()).StoreUnsafe(ref output, 24);
    }

    // The residuals of two blocks of coefficients: ITransform before the reference is added.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Backward(
        ref short input,
        out Vector128<short> r0,
        out Vector128<short> r1,
        out Vector128<short> r2,
        out Vector128<short> r3
    )
    {
        Vector128<long> a0 = Vector128.LoadUnsafe(ref input).AsInt64(),
            a1 = Vector128.LoadUnsafe(ref input, 8).AsInt64(),
            b0 = Vector128.LoadUnsafe(ref input, 16).AsInt64(),
            b1 = Vector128.LoadUnsafe(ref input, 24).AsInt64();
        r0 = Lowers(a0, b0);
        r1 = Uppers(a0, b0);
        r2 = Lowers(a1, b1);
        r3 = Uppers(a1, b1);
        BackwardPass(ref r0, ref r1, ref r2, ref r3);
        r0 += Vector128.Create((short)4);
        BackwardPass(ref r0, ref r1, ref r2, ref r3);
        r0 >>= 3;
        r1 >>= 3;
        r2 >>= 3;
        r3 >>= 3;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void BackwardPass(
        ref Vector128<short> r0,
        ref Vector128<short> r1,
        ref Vector128<short> r2,
        ref Vector128<short> r3
    )
    {
        // 20091 / 65536 + 1 and 35468 / 65536, which is 1 less what 16 signed bits hold.
        Vector128<short> c1 = Vector128.Create((short)20091),
            c2 = Vector128.Create((short)(35468 - 65536));
        Vector128<short> a = r0 + r2,
            b = r0 - r2,
            c = SimdOps.MultiplyHigh(r1, c2) + r1 - SimdOps.MultiplyHigh(r3, c1) - r3,
            d = SimdOps.MultiplyHigh(r1, c1) + r1 + SimdOps.MultiplyHigh(r3, c2) + r3;
        r0 = a + d;
        r1 = b + c;
        r2 = b - c;
        r3 = a - d;
        Turn(ref r0, ref r1, ref r2, ref r3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Clipped(Vector128<short> samples) =>
        Vector128.Min(Vector128.Max(samples, Vector128<short>.Zero), Vector128.Create((short)255));

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void FTransform2V128(ReadOnlySpan<byte> src, ReadOnlySpan<byte> reference, Span<short> output)
    {
        ref byte from = ref MemoryMarshal.GetReference(src[..(3 * Bps + 8)]);
        ref byte other = ref MemoryMarshal.GetReference(reference[..(3 * Bps + 8)]);
        Vector128<short> r0 = EightOf(ref from, 0) - EightOf(ref other, 0),
            r1 = EightOf(ref from, 1) - EightOf(ref other, 1),
            r2 = EightOf(ref from, 2) - EightOf(ref other, 2),
            r3 = EightOf(ref from, 3) - EightOf(ref other, 3);
        Forward(ref r0, ref r1, ref r2, ref r3);
        Store(r0, r1, r2, r3, ref MemoryMarshal.GetReference(output[..32]));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void ITransform2V128(ReadOnlySpan<byte> reference, ReadOnlySpan<short> input, Span<byte> dst)
    {
        ref byte other = ref MemoryMarshal.GetReference(reference[..(3 * Bps + 8)]);
        ref byte to = ref MemoryMarshal.GetReference(dst[..(3 * Bps + 8)]);
        Backward(
            ref MemoryMarshal.GetReference(input[..32]),
            out Vector128<short> r0,
            out Vector128<short> r1,
            out Vector128<short> r2,
            out Vector128<short> r3
        );
        PutEight(ref to, 0, Clipped(EightOf(ref other, 0) + r0));
        PutEight(ref to, 1, Clipped(EightOf(ref other, 1) + r1));
        PutEight(ref to, 2, Clipped(EightOf(ref other, 2) + r2));
        PutEight(ref to, 3, Clipped(EightOf(ref other, 3) + r3));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> EightOf(ref byte block, int row) =>
        Vector128
            .WidenLower(Vector128.CreateScalar(Unsafe.ReadUnaligned<ulong>(ref Unsafe.Add(ref block, row * Bps))).AsByte())
            .AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void PutEight(ref byte block, int row, Vector128<short> samples) =>
        Unsafe.WriteUnaligned(
            ref Unsafe.Add(ref block, row * Bps),
            Vector128.Narrow(samples.AsUInt16(), samples.AsUInt16()).AsUInt64().ToScalar()
        );

    // What two predictions of a block come to: whether any level is not 0, the squared error and the weighted texture.
    internal readonly record struct Trial(int NonZero, int Error, int Texture);

    // The weighted sum of a block's Hadamard coefficients, which TryPair takes for the source.
    internal static int Texture(ReadOnlySpan<byte> block, ReadOnlySpan<ushort> weights)
    {
        ref byte first = ref MemoryMarshal.GetReference(block[..(3 * Bps + 4)]);
        return Textures(
                TwoRows(ref first, ref first, 0),
                TwoRows(ref first, ref first, 1),
                TwoRows(ref first, ref first, 2),
                TwoRows(ref first, ref first, 3),
                weights
            )
            .ToScalar();
    }

    // Transforms, quantizes and rebuilds a block from two predictions, one 4x4 block beside the other in rebuilt.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static void TryPair(
        ReadOnlySpan<byte> src,
        ReadOnlySpan<byte> referenceA,
        ReadOnlySpan<byte> referenceB,
        Vp8Matrix matrix,
        int sourceTexture,
        ReadOnlySpan<ushort> weights,
        Span<short> levels,
        Span<byte> rebuilt,
        out Trial first,
        out Trial second
    )
    {
        const int BlockSize = 3 * Bps + 4;
        ref byte source = ref MemoryMarshal.GetReference(src[..BlockSize]);
        ref byte to = ref MemoryMarshal.GetReference(rebuilt[..(3 * Bps + 8)]);
        ref byte a = ref MemoryMarshal.GetReference(referenceA[..BlockSize]);
        ref byte b = ref MemoryMarshal.GetReference(referenceB[..BlockSize]);
        Vector128<short> s0 = TwoRows(ref source, ref source, 0),
            s1 = TwoRows(ref source, ref source, 1),
            s2 = TwoRows(ref source, ref source, 2),
            s3 = TwoRows(ref source, ref source, 3),
            p0 = TwoRows(ref a, ref b, 0),
            p1 = TwoRows(ref a, ref b, 1),
            p2 = TwoRows(ref a, ref b, 2),
            p3 = TwoRows(ref a, ref b, 3);
        Vector128<short> r0 = s0 - p0,
            r1 = s1 - p1,
            r2 = s2 - p2,
            r3 = s3 - p3;
        Forward(ref r0, ref r1, ref r2, ref r3);
        Span<short> coefficients = stackalloc short[32];
        ref short c = ref MemoryMarshal.GetReference(coefficients);
        Store(r0, r1, r2, r3, ref c);
        int nonZeroA = QuantizeBlockV128(coefficients[..16], levels[..16], matrix),
            nonZeroB = QuantizeBlockV128(coefficients.Slice(16, 16), levels.Slice(16, 16), matrix);
        Backward(ref c, out r0, out r1, out r2, out r3);
        r0 = Clipped(p0 + r0);
        r1 = Clipped(p1 + r1);
        r2 = Clipped(p2 + r2);
        r3 = Clipped(p3 + r3);
        PutEight(ref to, 0, r0);
        PutEight(ref to, 1, r1);
        PutEight(ref to, 2, r2);
        PutEight(ref to, 3, r3);

        Vector128<int> errors = Square(s0 - r0) + Square(s1 - r1) + Square(s2 - r2) + Square(s3 - r3);
        Vector128<int> textures = weights.IsEmpty ? default : Textures(r0, r1, r2, r3, weights);
        first = new Trial(nonZeroA, errors[0] + errors[1], Math.Abs(textures[0] - sourceTexture) >> 5);
        second = new Trial(nonZeroB, errors[2] + errors[3], Math.Abs(textures[2] - sourceTexture) >> 5);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Square(Vector128<short> values) => SimdOps.MultiplyAddAdjacent(values, values);

    // TTransform of both blocks, in lanes 0 and 2. The columns come first here: the transform has no rounding, and the
    // weights are symmetric.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Textures(
        Vector128<short> v0,
        Vector128<short> v1,
        Vector128<short> v2,
        Vector128<short> v3,
        ReadOnlySpan<ushort> weights
    )
    {
        Hadamard(ref v0, ref v1, ref v2, ref v3);
        Turn(ref v0, ref v1, ref v2, ref v3);
        Hadamard(ref v0, ref v1, ref v2, ref v3);
        ref ushort w = ref MemoryMarshal.GetReference(weights[..16]);
        Vector128<int> sum = Weighted(v0, ref w, 0) + Weighted(v1, ref w, 4) + Weighted(v2, ref w, 8) + Weighted(v3, ref w, 12);
        return sum + (sum.AsInt64() >>> 32).AsInt32();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Hadamard(
        ref Vector128<short> v0,
        ref Vector128<short> v1,
        ref Vector128<short> v2,
        ref Vector128<short> v3
    )
    {
        Vector128<short> a0 = v0 + v2,
            a1 = v1 + v3,
            a2 = v1 - v3,
            a3 = v0 - v2;
        v0 = a0 + a1;
        v1 = a3 + a2;
        v2 = a3 - a2;
        v3 = a0 - a1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Weighted(Vector128<short> values, ref ushort weights, int at) =>
        SimdOps.MultiplyAddAdjacent(
            Vector128.Abs(values),
            Vector128.Create(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref weights, at)))).AsInt16()
        );
}
