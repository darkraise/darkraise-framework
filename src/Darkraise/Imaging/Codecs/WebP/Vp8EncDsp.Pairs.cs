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
    // Two blocks of differences, a row in each vector, or the same after a pass.
    private readonly ref struct Pair(Vector128<short> r0, Vector128<short> r1, Vector128<short> r2, Vector128<short> r3)
    {
        internal readonly Vector128<short> R0 = r0;
        internal readonly Vector128<short> R1 = r1;
        internal readonly Vector128<short> R2 = r2;
        internal readonly Vector128<short> R3 = r3;

        // Rows to columns of both blocks.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal Pair Turned()
        {
            Vector128<int> a01 = SimdOps.ZipLower(R0, R1).AsInt32(),
                b01 = SimdOps.ZipUpper(R0, R1).AsInt32(),
                a23 = SimdOps.ZipLower(R2, R3).AsInt32(),
                b23 = SimdOps.ZipUpper(R2, R3).AsInt32();
            Vector128<long> a0 = SimdOps.ZipLower(a01, a23).AsInt64(),
                a1 = SimdOps.ZipUpper(a01, a23).AsInt64(),
                b0 = SimdOps.ZipLower(b01, b23).AsInt64(),
                b1 = SimdOps.ZipUpper(b01, b23).AsInt64();
            return new Pair(Lowers(a0, b0), Uppers(a0, b0), Lowers(a1, b1), Uppers(a1, b1));
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Lowers(Vector128<long> a, Vector128<long> b) =>
        Vector128.Create(a.GetLower(), b.GetLower()).AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Uppers(Vector128<long> a, Vector128<long> b) =>
        Vector128.Create(a.GetUpper(), b.GetUpper()).AsInt16();

    // Four samples of each of two rows.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> TwoRows(ref byte a, ref byte b, int row) =>
        Vector128
            .WidenLower(
                Vector128
                    .Create(
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref a, row * Bps)),
                        Unsafe.ReadUnaligned<uint>(ref Unsafe.Add(ref b, row * Bps)),
                        0u,
                        0u
                    )
                    .AsByte()
            )
            .AsInt16();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Pair TwoBlocks(ref byte a, ref byte b) =>
        new(TwoRows(ref a, ref b, 0), TwoRows(ref a, ref b, 1), TwoRows(ref a, ref b, 2), TwoRows(ref a, ref b, 3));

    // FTransform of two blocks from their differences; the result has the coefficients in order, four of each block.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Pair Forward(Pair differences)
    {
        Pair d = differences.Turned();
        Vector128<short> a0 = d.R0 + d.R3,
            a1 = d.R1 + d.R2,
            a2 = d.R1 - d.R2,
            a3 = d.R0 - d.R3;
        Pair t = new Pair(
            (a0 + a1) << 3,
            Rotated(a2, a3, Rotation, 1812, 9),
            (a0 - a1) << 3,
            Rotated(a2, a3, Counter, 937, 9)
        ).Turned();
        a0 = t.R0 + t.R3;
        a1 = t.R1 + t.R2;
        a2 = t.R1 - t.R2;
        a3 = t.R0 - t.R3;
        Vector128<short> seven = Vector128.Create((short)7);
        return new Pair(
            (a0 + a1 + seven) >> 4,
            Rotated(a2, a3, Rotation, 12000, 16) + Vector128<short>.One + Vector128.Equals(a3, Vector128<short>.Zero),
            (a0 - a1 + seven) >> 4,
            Rotated(a2, a3, Counter, 51000, 16)
        );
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
    private static void Store(Pair rows, ref short output)
    {
        Lowers(rows.R0.AsInt64(), rows.R1.AsInt64()).StoreUnsafe(ref output);
        Lowers(rows.R2.AsInt64(), rows.R3.AsInt64()).StoreUnsafe(ref output, 8);
        Uppers(rows.R0.AsInt64(), rows.R1.AsInt64()).StoreUnsafe(ref output, 16);
        Uppers(rows.R2.AsInt64(), rows.R3.AsInt64()).StoreUnsafe(ref output, 24);
    }

    // The residuals of two blocks of coefficients: ITransform before the reference is added.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Pair Backward(ref short input)
    {
        Vector128<long> a0 = Vector128.LoadUnsafe(ref input).AsInt64(),
            a1 = Vector128.LoadUnsafe(ref input, 8).AsInt64(),
            b0 = Vector128.LoadUnsafe(ref input, 16).AsInt64(),
            b1 = Vector128.LoadUnsafe(ref input, 24).AsInt64();
        Pair t = BackwardPass(new Pair(Lowers(a0, b0), Uppers(a0, b0), Lowers(a1, b1), Uppers(a1, b1)));
        t = BackwardPass(new Pair(t.R0 + Vector128.Create((short)4), t.R1, t.R2, t.R3));
        return new Pair(t.R0 >> 3, t.R1 >> 3, t.R2 >> 3, t.R3 >> 3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Pair BackwardPass(Pair x)
    {
        // 20091 / 65536 + 1 and 35468 / 65536, which is 1 less what 16 signed bits hold.
        Vector128<short> c1 = Vector128.Create((short)20091),
            c2 = Vector128.Create((short)(35468 - 65536));
        Vector128<short> a = x.R0 + x.R2,
            b = x.R0 - x.R2,
            c = SimdOps.MultiplyHigh(x.R1, c2) + x.R1 - SimdOps.MultiplyHigh(x.R3, c1) - x.R3,
            d = SimdOps.MultiplyHigh(x.R1, c1) + x.R1 + SimdOps.MultiplyHigh(x.R3, c2) + x.R3;
        return new Pair(a + d, b + c, b - c, a - d).Turned();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<short> Clipped(Vector128<short> samples) =>
        Vector128.Min(Vector128.Max(samples, Vector128<short>.Zero), Vector128.Create((short)255));

    internal static void FTransform2V128(ReadOnlySpan<byte> src, ReadOnlySpan<byte> reference, Span<short> output)
    {
        ref byte from = ref MemoryMarshal.GetReference(src[..(3 * Bps + 8)]);
        ref byte other = ref MemoryMarshal.GetReference(reference[..(3 * Bps + 8)]);
        Store(
            Forward(
                new Pair(
                    EightOf(ref from, 0) - EightOf(ref other, 0),
                    EightOf(ref from, 1) - EightOf(ref other, 1),
                    EightOf(ref from, 2) - EightOf(ref other, 2),
                    EightOf(ref from, 3) - EightOf(ref other, 3)
                )
            ),
            ref MemoryMarshal.GetReference(output[..32])
        );
    }

    internal static void ITransform2V128(ReadOnlySpan<byte> reference, ReadOnlySpan<short> input, Span<byte> dst)
    {
        ref byte other = ref MemoryMarshal.GetReference(reference[..(3 * Bps + 8)]);
        ref byte to = ref MemoryMarshal.GetReference(dst[..(3 * Bps + 8)]);
        Pair residuals = Backward(ref MemoryMarshal.GetReference(input[..32]));
        PutEight(ref to, 0, Clipped(EightOf(ref other, 0) + residuals.R0));
        PutEight(ref to, 1, Clipped(EightOf(ref other, 1) + residuals.R1));
        PutEight(ref to, 2, Clipped(EightOf(ref other, 2) + residuals.R2));
        PutEight(ref to, 3, Clipped(EightOf(ref other, 3) + residuals.R3));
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
        return Textures(TwoBlocks(ref first, ref first), weights).ToScalar();
    }

    // Transforms, quantizes and rebuilds a block from two predictions, one 4x4 block beside the other in rebuilt.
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
        Pair pixels = TwoBlocks(ref source, ref source);
        Pair predicted = TwoBlocks(
            ref MemoryMarshal.GetReference(referenceA[..BlockSize]),
            ref MemoryMarshal.GetReference(referenceB[..BlockSize])
        );
        Span<short> coefficients = stackalloc short[32];
        ref short c = ref MemoryMarshal.GetReference(coefficients);
        Store(
            Forward(
                new Pair(pixels.R0 - predicted.R0, pixels.R1 - predicted.R1, pixels.R2 - predicted.R2, pixels.R3 - predicted.R3)
            ),
            ref c
        );
        int nonZeroA = QuantizeBlockV128(coefficients[..16], levels[..16], matrix),
            nonZeroB = QuantizeBlockV128(coefficients.Slice(16, 16), levels.Slice(16, 16), matrix);
        Pair residuals = Backward(ref c);
        var result = new Pair(
            Clipped(predicted.R0 + residuals.R0),
            Clipped(predicted.R1 + residuals.R1),
            Clipped(predicted.R2 + residuals.R2),
            Clipped(predicted.R3 + residuals.R3)
        );
        PutEight(ref to, 0, result.R0);
        PutEight(ref to, 1, result.R1);
        PutEight(ref to, 2, result.R2);
        PutEight(ref to, 3, result.R3);

        Vector128<int> errors =
            Square(pixels.R0 - result.R0)
            + Square(pixels.R1 - result.R1)
            + Square(pixels.R2 - result.R2)
            + Square(pixels.R3 - result.R3);
        Vector128<int> textures = weights.IsEmpty ? default : Textures(result, weights);
        first = new Trial(nonZeroA, errors[0] + errors[1], Math.Abs(textures[0] - sourceTexture) >> 5);
        second = new Trial(nonZeroB, errors[2] + errors[3], Math.Abs(textures[2] - sourceTexture) >> 5);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Square(Vector128<short> values) => SimdOps.MultiplyAddAdjacent(values, values);

    // TTransform of both blocks, in lanes 0 and 2. The columns come first here: the transform has no rounding, and the
    // weights are symmetric.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Textures(Pair x, ReadOnlySpan<ushort> weights)
    {
        (Vector128<short> v0, Vector128<short> v1, Vector128<short> v2, Vector128<short> v3) = Hadamard(x.R0, x.R1, x.R2, x.R3);
        Pair turned = new Pair(v0, v1, v2, v3).Turned();
        (v0, v1, v2, v3) = Hadamard(turned.R0, turned.R1, turned.R2, turned.R3);
        ref ushort w = ref MemoryMarshal.GetReference(weights[..16]);
        Vector128<int> sum = Weighted(v0, ref w, 0) + Weighted(v1, ref w, 4) + Weighted(v2, ref w, 8) + Weighted(v3, ref w, 12);
        return sum + (sum.AsInt64() >>> 32).AsInt32();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Weighted(Vector128<short> values, ref ushort weights, int at) =>
        SimdOps.MultiplyAddAdjacent(
            Vector128.Abs(values),
            Vector128.Create(Unsafe.ReadUnaligned<ulong>(ref Unsafe.As<ushort, byte>(ref Unsafe.Add(ref weights, at)))).AsInt16()
        );
}
