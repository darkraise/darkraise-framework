using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Compositing;

// Wide forms of the three per-pixel loops the tile composite spends its time in: unpacking a source
// tile to float, the Normal-mode Over, and quantizing the accumulator back to the document depth.
//
// EVERY KERNEL HERE IS BIT-IDENTICAL TO ITS SCALAR FORM, and that is a hard constraint rather than an
// aspiration (docs/superpowers/specs 2026-08-18 §Global constraints): float arithmetic is not
// associative, so each expression below reproduces BlendMath's operand grouping and operation ORDER
// term for term rather than the algebraically equal form a reader might expect. Two consequences that
// look like missed optimisations and are not:
//   * the unpack divides by 255f/65535f instead of multiplying by the reciprocal — measured, the two
//     differ for 187 of the 256 byte values;
//   * the Normal-mode numerator keeps `k1*cs + k2*cs` as two multiplies instead of `(k1+k2)*cs`.
// SIMD itself is safe here: lanes never reassociate, .NET emits no automatic FMA contraction, and
// Vector256.ConvertToInt32 was measured to agree with the C# (int) cast on NaN and both infinities.
internal static class CompositeKernels
{
    internal static bool IsAccelerated => Vector256.IsHardwareAccelerated;

    private static readonly Vector256<int> AlphaOfPixel = Vector256.Create(3, 3, 3, 3, 7, 7, 7, 7);
    private static readonly Vector256<int> AlphaLane = Vector256.Create(0, 0, 0, -1, 0, 0, 0, -1);
    private static readonly Vector256<int> SwapRedBlue = Vector256.Create(2, 1, 0, 3, 6, 5, 4, 7);

    /// <summary>
    /// Over(acc, src) for <paramref name="count"/> pixels under <see cref="BlendMode.Normal"/>, reading
    /// the source straight out of a tile's BGRA bytes. <paramref name="cover"/> carries each pixel's
    /// mask·opacity replicated across its four lanes. The unpack is fused into the blend so a source
    /// row is never materialized as floats.
    /// </summary>
    internal static void OverNormal8(
        Span<float> acc,
        ReadOnlySpan<byte> src,
        ReadOnlySpan<float> cover,
        int count
    )
    {
        ref float a = ref MemoryMarshal.GetReference(acc);
        ref readonly byte s = ref MemoryMarshal.GetReference(src);
        ref readonly float c = ref MemoryMarshal.GetReference(cover);
        int i = 0;
        if (Vector256.IsHardwareAccelerated)
        {
            var scale = Vector256.Create(255f);
            for (; i + 8 <= count; i += 8)
            {
                var (low, high) = Vector256.Widen(Vector256.LoadUnsafe(in s, (nuint)(i * 4)));
                var (q0, q1) = Vector256.Widen(low);
                var (q2, q3) = Vector256.Widen(high);
                Blend4(ref a, in c, i * 4, q0, q1, q2, q3, scale);
            }
        }
        for (; i < count; i++)
        {
            int o = i * 4;
            OverOnePixel(
                acc,
                o,
                src[o + 2] / 255f,
                src[o + 1] / 255f,
                src[o] / 255f,
                src[o + 3] / 255f,
                cover[o]
            );
        }
    }

    /// <summary><see cref="OverNormal8"/> for a 16-bit-per-channel document.</summary>
    internal static void OverNormal16(
        Span<float> acc,
        ReadOnlySpan<ushort> src,
        ReadOnlySpan<float> cover,
        int count
    )
    {
        ref float a = ref MemoryMarshal.GetReference(acc);
        ref readonly ushort s = ref MemoryMarshal.GetReference(src);
        ref readonly float c = ref MemoryMarshal.GetReference(cover);
        int i = 0;
        if (Vector256.IsHardwareAccelerated)
        {
            var scale = Vector256.Create(65535f);
            for (; i + 8 <= count; i += 8)
            {
                var (q0, q1) = Vector256.Widen(Vector256.LoadUnsafe(in s, (nuint)(i * 4)));
                var (q2, q3) = Vector256.Widen(Vector256.LoadUnsafe(in s, (nuint)((i * 4) + 16)));
                Blend4(ref a, in c, i * 4, q0, q1, q2, q3, scale);
            }
        }
        for (; i < count; i++)
        {
            int o = i * 4;
            OverOnePixel(
                acc,
                o,
                src[o + 2] / 65535f,
                src[o + 1] / 65535f,
                src[o] / 65535f,
                src[o + 3] / 65535f,
                cover[o]
            );
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Blend4(
        ref float acc,
        ref readonly float cover,
        int offset,
        Vector256<uint> q0,
        Vector256<uint> q1,
        Vector256<uint> q2,
        Vector256<uint> q3,
        Vector256<float> scale
    )
    {
        BlendOne(ref acc, in cover, offset, Scale(q0, scale));
        BlendOne(ref acc, in cover, offset + 8, Scale(q1, scale));
        BlendOne(ref acc, in cover, offset + 16, Scale(q2, scale));
        BlendOne(ref acc, in cover, offset + 24, Scale(q3, scale));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void BlendOne(
        ref float acc,
        ref readonly float cover,
        int offset,
        Vector256<float> source
    )
    {
        var backdrop = Vector256.LoadUnsafe(in acc, (nuint)offset);
        Over(backdrop, source, source, Vector256.LoadUnsafe(in cover, (nuint)offset))
            .StoreUnsafe(ref acc, (nuint)offset);
    }

    private static void OverOnePixel(
        Span<float> acc,
        int o,
        float sr,
        float sg,
        float sb,
        float sa,
        float cover
    ) =>
        BlendMath.OverPixel(
            BlendMode.Normal,
            acc[o],
            acc[o + 1],
            acc[o + 2],
            acc[o + 3],
            sr,
            sg,
            sb,
            sa,
            cover,
            out acc[o],
            out acc[o + 1],
            out acc[o + 2],
            out acc[o + 3]
        );

    /// <summary>
    /// <see cref="OverNormal"/> for a source that is one repeated colour, so no source buffer has to be
    /// materialized — the inline-uniform tile case.
    /// </summary>
    internal static void OverNormalUniform(
        Span<float> acc,
        float sr,
        float sg,
        float sb,
        float sa,
        ReadOnlySpan<float> cover,
        int count
    )
    {
        int n = count * 4;
        ref float a = ref MemoryMarshal.GetReference(acc);
        ref readonly float c = ref MemoryMarshal.GetReference(cover);
        int i = 0;
        if (Vector256.IsHardwareAccelerated)
        {
            var sv = Vector256.Create(sr, sg, sb, sa, sr, sg, sb, sa);
            for (; i + Vector256<float>.Count <= n; i += Vector256<float>.Count)
            {
                var bv = Vector256.LoadUnsafe(in a, (nuint)i);
                Over(bv, sv, sv, Vector256.LoadUnsafe(in c, (nuint)i)).StoreUnsafe(ref a, (nuint)i);
            }
        }
        for (; i < n; i += 4)
        {
            BlendMath.OverPixel(
                BlendMode.Normal,
                acc[i],
                acc[i + 1],
                acc[i + 2],
                acc[i + 3],
                sr,
                sg,
                sb,
                sa,
                cover[i],
                out acc[i],
                out acc[i + 1],
                out acc[i + 2],
                out acc[i + 3]
            );
        }
    }

    // Two pixels per vector, each pixel's four lanes carrying R,G,B,A. The colour composite runs in
    // every lane and the alpha lane's answer is then discarded for the alpha the porter-duff term
    // produces, which is why `blended` may hold anything in lane 3.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Over(
        Vector256<float> backdrop,
        Vector256<float> source,
        Vector256<float> blended,
        Vector256<float> coverage
    )
    {
        var alphaLane = AlphaLane.AsSingle();
        var one = Vector256<float>.One;
        var sA = Vector256.Shuffle(source, AlphaOfPixel);
        var aS = sA * coverage;
        Vector256<float> oA,
            term;
        if (backdrop == Vector256<float>.Zero)
        {
            // Nothing has been composited here yet — the bottom of any stack, and after the root
            // accumulator's clear that is every pixel. Every backdrop term is then multiplied by a
            // backdrop alpha of zero, so the expression collapses to aS·cs / aS EXACTLY: 0·x is 0
            // for the finite values the accumulator can hold, x+0 leaves a non-negative x alone, and
            // aS + 0·(1−aS) is aS. This is an algebraic identity of the scalar formula, not an
            // approximation of it.
            oA = aS;
            term = aS * source;
        }
        else
        {
            var bA = Vector256.Shuffle(backdrop, AlphaOfPixel);
            var notAS = one - aS;
            oA = aS + (bA * notAS);
            term =
                (((aS * (one - bA)) * source) + ((aS * bA) * blended)) + ((notAS * bA) * backdrop);
        }
        var result = term / oA;
        // A vanished pixel keeps the alpha the scalar path writes and zeroes the colour it leaves
        // undefined; the divide above has already produced a NaN there and this discards it.
        var vanished = Vector256.LessThanOrEqual(oA, Vector256<float>.Zero);
        return Vector256.ConditionalSelect(
            alphaLane,
            oA,
            Vector256.ConditionalSelect(vanished, Vector256<float>.Zero, result)
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<float> Scale(Vector256<uint> raw, Vector256<float> scale) =>
        Vector256.Shuffle(Vector256.ConvertToSingle(raw) / scale, SwapRedBlue);

    /// <summary>
    /// Quantizes straight-RGBA floats back to the document's BGRA depth, returning whether any pixel
    /// carried alpha — the "did this tile contribute anything" answer <c>CompositeRootTile</c> reports.
    /// </summary>
    internal static bool Quantize(ReadOnlySpan<float> acc, Span<byte> dst, int count, bool is16)
    {
        if (is16)
            return Quantize16(acc, MemoryMarshal.Cast<byte, ushort>(dst), count);
        return Quantize8(acc, dst, count);
    }

    private static bool Quantize8(ReadOnlySpan<float> acc, Span<byte> dst, int count)
    {
        ref readonly float a = ref MemoryMarshal.GetReference(acc);
        ref byte d = ref MemoryMarshal.GetReference(dst);
        int i = 0;
        var seen = Vector256<int>.Zero;
        if (Vector256.IsHardwareAccelerated)
        {
            var ceiling = Vector256.Create(255u);
            for (; i + 8 <= count; i += 8)
            {
                var q0 = Round(in a, (i * 4) + 0, 255f, ceiling, ref seen);
                var q1 = Round(in a, (i * 4) + 8, 255f, ceiling, ref seen);
                var q2 = Round(in a, (i * 4) + 16, 255f, ceiling, ref seen);
                var q3 = Round(in a, (i * 4) + 24, 255f, ceiling, ref seen);
                Vector256
                    .Narrow(Vector256.Narrow(q0, q1), Vector256.Narrow(q2, q3))
                    .StoreUnsafe(ref d, (nuint)(i * 4));
            }
        }
        bool any = seen != Vector256<int>.Zero;
        for (; i < count; i++)
        {
            int o = i * 4;
            if (acc[o + 3] > 0f)
                any = true;
            dst[o] = Depth8.FromUnit(acc[o + 2]);
            dst[o + 1] = Depth8.FromUnit(acc[o + 1]);
            dst[o + 2] = Depth8.FromUnit(acc[o]);
            dst[o + 3] = Depth8.FromUnit(acc[o + 3]);
        }
        return any;
    }

    private static bool Quantize16(ReadOnlySpan<float> acc, Span<ushort> dst, int count)
    {
        ref readonly float a = ref MemoryMarshal.GetReference(acc);
        ref ushort d = ref MemoryMarshal.GetReference(dst);
        int i = 0;
        var seen = Vector256<int>.Zero;
        if (Vector256.IsHardwareAccelerated)
        {
            var ceiling = Vector256.Create(65535u);
            for (; i + 8 <= count; i += 8)
            {
                var q0 = Round(in a, (i * 4) + 0, 65535f, ceiling, ref seen);
                var q1 = Round(in a, (i * 4) + 8, 65535f, ceiling, ref seen);
                var q2 = Round(in a, (i * 4) + 16, 65535f, ceiling, ref seen);
                var q3 = Round(in a, (i * 4) + 24, 65535f, ceiling, ref seen);
                Vector256.Narrow(q0, q1).StoreUnsafe(ref d, (nuint)(i * 4));
                Vector256.Narrow(q2, q3).StoreUnsafe(ref d, (nuint)((i * 4) + 16));
            }
        }
        bool any = seen != Vector256<int>.Zero;
        for (; i < count; i++)
        {
            int o = i * 4;
            if (acc[o + 3] > 0f)
                any = true;
            dst[o] = Depth16.FromUnit(acc[o + 2]);
            dst[o + 1] = Depth16.FromUnit(acc[o + 1]);
            dst[o + 2] = Depth16.FromUnit(acc[o]);
            dst[o + 3] = Depth16.FromUnit(acc[o + 3]);
        }
        return any;
    }

    // Depth8/Depth16.FromUnit widened: (T)Clamp((int)(unit * max + 0.5f), 0, max), with the channel
    // order swapped to BGRA on the way out and the alpha lanes folded into `seen`.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector256<uint> Round(
        ref readonly float acc,
        int offset,
        float max,
        Vector256<uint> ceiling,
        ref Vector256<int> seen
    )
    {
        var v = Vector256.LoadUnsafe(in acc, (nuint)offset);
        seen |= Vector256.GreaterThan(v, Vector256<float>.Zero).AsInt32() & AlphaLane;
        var scaled =
            (Vector256.Shuffle(v, SwapRedBlue) * Vector256.Create(max)) + Vector256.Create(0.5f);
        var whole = Vector256.ConvertToInt32(scaled);
        return Vector256.Min(Vector256.Max(whole, Vector256<int>.Zero).AsUInt32(), ceiling);
    }
}
