// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/decoder/grain_synthesis.c
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Simd;

// Film grain's blending of one row (add_noise_to_block_hbd, which the 8-bit path equals at depth 8): each sample plus
// its noise scaled by the scaling function at the sample (luma) or at the luma and chroma combined (chroma), rounded by
// the scaling shift and clamped to the frame's range. Scaling is a table over every sample value of the depth. The
// vector paths take 8 or 16 samples a step in 32-bit lanes, look the table up lane by lane (there is no portable
// gather) and finish each row with the scalar sample.
internal static class FilmGrainSimd
{
    // A chroma plane's combination: ((luma * LumaMult + chroma * Mult) >> 6) + Offset, clamped to 0 to SampleMax, is
    // the scaling function's input; the result is clamped to Min to Max.
    internal readonly record struct ChromaBlend(
        int LumaMult,
        int Mult,
        int Offset,
        int ScalingShift,
        int Min,
        int Max,
        int SampleMax
    );

    // target[x] = clamp(source[x] + round(scaling[source[x]] * noise[x] >> scalingShift), min, max).
    internal static void BlendLuma(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        ReadOnlySpan<int> scaling,
        int scalingShift,
        int min,
        int max
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                BlendLumaV256(source, noise, target, scaling, scalingShift, min, max);
                break;
            case SimdWidth.V128:
                BlendLumaV128(source, noise, target, scaling, scalingShift, min, max);
                break;
            default:
                BlendLumaScalar(source, noise, target, scaling, scalingShift, min, max);
                break;
        }
    }

    internal static void BlendLumaScalar(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        ReadOnlySpan<int> scaling,
        int scalingShift,
        int min,
        int max
    )
    {
        for (int x = 0; x < target.Length; x++)
            target[x] = Add(source[x], scaling[source[x]], noise[x], scalingShift, min, max);
    }

    internal static void BlendLumaV128(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        ReadOnlySpan<int> scaling,
        int scalingShift,
        int min,
        int max
    )
    {
        int width = target.Length;
        Vector128<int> rounding = Vector128.Create(1 << (scalingShift - 1));
        Vector128<int> low = Vector128.Create(min);
        Vector128<int> high = Vector128.Create(max);
        Span<int> scale = stackalloc int[8];
        int x = 0;
        for (; x + 8 <= width; x += 8)
        {
            (Vector128<uint> lo, Vector128<uint> hi) = Vector128.Widen(Vector128.Create(source.Slice(x, 8)));
            for (int k = 0; k < 8; k++)
                scale[k] = scaling[source[x + k]];
            Vector128<int> sumLo =
                lo.AsInt32()
                + Vector128.ShiftRightArithmetic(
                    Vector128.Create((ReadOnlySpan<int>)scale[..4]) * Vector128.Create(noise.Slice(x, 4)) + rounding,
                    scalingShift
                );
            Vector128<int> sumHi =
                hi.AsInt32()
                + Vector128.ShiftRightArithmetic(
                    Vector128.Create((ReadOnlySpan<int>)scale[4..]) * Vector128.Create(noise.Slice(x + 4, 4)) + rounding,
                    scalingShift
                );
            Vector128
                .Narrow(
                    Vector128.Min(Vector128.Max(sumLo, low), high).AsUInt32(),
                    Vector128.Min(Vector128.Max(sumHi, low), high).AsUInt32()
                )
                .CopyTo(target.Slice(x));
        }

        for (; x < width; x++)
            target[x] = Add(source[x], scaling[source[x]], noise[x], scalingShift, min, max);
    }

    internal static void BlendLumaV256(
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        ReadOnlySpan<int> scaling,
        int scalingShift,
        int min,
        int max
    )
    {
        int width = target.Length;
        Vector256<int> rounding = Vector256.Create(1 << (scalingShift - 1));
        Vector256<int> low = Vector256.Create(min);
        Vector256<int> high = Vector256.Create(max);
        Span<int> scale = stackalloc int[16];
        int x = 0;
        for (; x + 16 <= width; x += 16)
        {
            (Vector256<uint> lo, Vector256<uint> hi) = Vector256.Widen(Vector256.Create(source.Slice(x, 16)));
            for (int k = 0; k < 16; k++)
                scale[k] = scaling[source[x + k]];
            Vector256<int> sumLo =
                lo.AsInt32()
                + Vector256.ShiftRightArithmetic(
                    Vector256.Create((ReadOnlySpan<int>)scale[..8]) * Vector256.Create(noise.Slice(x, 8)) + rounding,
                    scalingShift
                );
            Vector256<int> sumHi =
                hi.AsInt32()
                + Vector256.ShiftRightArithmetic(
                    Vector256.Create((ReadOnlySpan<int>)scale[8..]) * Vector256.Create(noise.Slice(x + 8, 8)) + rounding,
                    scalingShift
                );
            Vector256
                .Narrow(
                    Vector256.Min(Vector256.Max(sumLo, low), high).AsUInt32(),
                    Vector256.Min(Vector256.Max(sumHi, low), high).AsUInt32()
                )
                .CopyTo(target.Slice(x));
        }

        for (; x < width; x++)
            target[x] = Add(source[x], scaling[source[x]], noise[x], scalingShift, min, max);
    }

    // A chroma row: each sample's luma is the co-located one, or with subX the average of the two over it, the second
    // the row's last when the row has an odd width.
    internal static void BlendChroma(
        ReadOnlySpan<ushort> luma,
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        int subX,
        ReadOnlySpan<int> scaling,
        ChromaBlend blend
    )
    {
        switch (Av1Simd.Width)
        {
            case SimdWidth.V256:
                BlendChromaV256(luma, source, noise, target, subX, scaling, blend);
                break;
            case SimdWidth.V128:
                BlendChromaV128(luma, source, noise, target, subX, scaling, blend);
                break;
            default:
                BlendChromaScalar(luma, source, noise, target, subX, scaling, blend);
                break;
        }
    }

    internal static void BlendChromaScalar(
        ReadOnlySpan<ushort> luma,
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        int subX,
        ReadOnlySpan<int> scaling,
        ChromaBlend blend
    )
    {
        for (int x = 0; x < target.Length; x++)
            target[x] = ChromaAt(luma, source, noise, x, subX, scaling, blend);
    }

    // With subX, 8 chroma samples read 16 luma ones, each pair one 32-bit lane (even sample low, odd high), so the
    // vector loop stops where a pair would pass the row's end.
    internal static void BlendChromaV128(
        ReadOnlySpan<ushort> luma,
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        int subX,
        ReadOnlySpan<int> scaling,
        ChromaBlend blend
    )
    {
        int width = target.Length;
        int vectorEnd = Math.Min(width, luma.Length >> subX);
        Vector128<int> lumaMult = Vector128.Create(blend.LumaMult);
        Vector128<int> mult = Vector128.Create(blend.Mult);
        Vector128<int> offset = Vector128.Create(blend.Offset);
        Vector128<int> sampleMax = Vector128.Create(blend.SampleMax);
        Vector128<int> rounding = Vector128.Create(1 << (blend.ScalingShift - 1));
        Vector128<int> low = Vector128.Create(blend.Min);
        Vector128<int> high = Vector128.Create(blend.Max);
        Vector128<uint> lowHalf = Vector128.Create(0xFFFFu);
        Span<int> merged = stackalloc int[8];
        Span<int> scale = stackalloc int[8];
        int x = 0;
        for (; x + 8 <= vectorEnd; x += 8)
        {
            Vector128<int> lumaLo;
            Vector128<int> lumaHi;
            if (subX != 0)
            {
                Vector128<uint> pairsLo = Vector128.Create(luma.Slice(2 * x, 8)).AsUInt32();
                Vector128<uint> pairsHi = Vector128.Create(luma.Slice(2 * x + 8, 8)).AsUInt32();
                lumaLo = Vector128
                    .ShiftRightLogical((pairsLo & lowHalf) + Vector128.ShiftRightLogical(pairsLo, 16) + Vector128<uint>.One, 1)
                    .AsInt32();
                lumaHi = Vector128
                    .ShiftRightLogical((pairsHi & lowHalf) + Vector128.ShiftRightLogical(pairsHi, 16) + Vector128<uint>.One, 1)
                    .AsInt32();
            }
            else
            {
                (Vector128<uint> lo, Vector128<uint> hi) = Vector128.Widen(Vector128.Create(luma.Slice(x, 8)));
                (lumaLo, lumaHi) = (lo.AsInt32(), hi.AsInt32());
            }

            (Vector128<uint> origLo, Vector128<uint> origHi) = Vector128.Widen(Vector128.Create(source.Slice(x, 8)));
            Vector128
                .Min(
                    Vector128.Max(
                        Vector128.ShiftRightArithmetic(lumaLo * lumaMult + origLo.AsInt32() * mult, 6) + offset,
                        Vector128<int>.Zero
                    ),
                    sampleMax
                )
                .CopyTo(merged);
            Vector128
                .Min(
                    Vector128.Max(
                        Vector128.ShiftRightArithmetic(lumaHi * lumaMult + origHi.AsInt32() * mult, 6) + offset,
                        Vector128<int>.Zero
                    ),
                    sampleMax
                )
                .CopyTo(merged[4..]);
            for (int k = 0; k < 8; k++)
                scale[k] = scaling[merged[k]];
            Vector128<int> sumLo =
                origLo.AsInt32()
                + Vector128.ShiftRightArithmetic(
                    Vector128.Create((ReadOnlySpan<int>)scale[..4]) * Vector128.Create(noise.Slice(x, 4)) + rounding,
                    blend.ScalingShift
                );
            Vector128<int> sumHi =
                origHi.AsInt32()
                + Vector128.ShiftRightArithmetic(
                    Vector128.Create((ReadOnlySpan<int>)scale[4..]) * Vector128.Create(noise.Slice(x + 4, 4)) + rounding,
                    blend.ScalingShift
                );
            Vector128
                .Narrow(
                    Vector128.Min(Vector128.Max(sumLo, low), high).AsUInt32(),
                    Vector128.Min(Vector128.Max(sumHi, low), high).AsUInt32()
                )
                .CopyTo(target.Slice(x));
        }

        for (; x < width; x++)
            target[x] = ChromaAt(luma, source, noise, x, subX, scaling, blend);
    }

    internal static void BlendChromaV256(
        ReadOnlySpan<ushort> luma,
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        Span<ushort> target,
        int subX,
        ReadOnlySpan<int> scaling,
        ChromaBlend blend
    )
    {
        int width = target.Length;
        int vectorEnd = Math.Min(width, luma.Length >> subX);
        Vector256<int> lumaMult = Vector256.Create(blend.LumaMult);
        Vector256<int> mult = Vector256.Create(blend.Mult);
        Vector256<int> offset = Vector256.Create(blend.Offset);
        Vector256<int> sampleMax = Vector256.Create(blend.SampleMax);
        Vector256<int> rounding = Vector256.Create(1 << (blend.ScalingShift - 1));
        Vector256<int> low = Vector256.Create(blend.Min);
        Vector256<int> high = Vector256.Create(blend.Max);
        Vector256<uint> lowHalf = Vector256.Create(0xFFFFu);
        Span<int> merged = stackalloc int[16];
        Span<int> scale = stackalloc int[16];
        int x = 0;
        for (; x + 16 <= vectorEnd; x += 16)
        {
            Vector256<int> lumaLo;
            Vector256<int> lumaHi;
            if (subX != 0)
            {
                Vector256<uint> pairsLo = Vector256.Create(luma.Slice(2 * x, 16)).AsUInt32();
                Vector256<uint> pairsHi = Vector256.Create(luma.Slice(2 * x + 16, 16)).AsUInt32();
                lumaLo = Vector256
                    .ShiftRightLogical((pairsLo & lowHalf) + Vector256.ShiftRightLogical(pairsLo, 16) + Vector256<uint>.One, 1)
                    .AsInt32();
                lumaHi = Vector256
                    .ShiftRightLogical((pairsHi & lowHalf) + Vector256.ShiftRightLogical(pairsHi, 16) + Vector256<uint>.One, 1)
                    .AsInt32();
            }
            else
            {
                (Vector256<uint> lo, Vector256<uint> hi) = Vector256.Widen(Vector256.Create(luma.Slice(x, 16)));
                (lumaLo, lumaHi) = (lo.AsInt32(), hi.AsInt32());
            }

            (Vector256<uint> origLo, Vector256<uint> origHi) = Vector256.Widen(Vector256.Create(source.Slice(x, 16)));
            Vector256
                .Min(
                    Vector256.Max(
                        Vector256.ShiftRightArithmetic(lumaLo * lumaMult + origLo.AsInt32() * mult, 6) + offset,
                        Vector256<int>.Zero
                    ),
                    sampleMax
                )
                .CopyTo(merged);
            Vector256
                .Min(
                    Vector256.Max(
                        Vector256.ShiftRightArithmetic(lumaHi * lumaMult + origHi.AsInt32() * mult, 6) + offset,
                        Vector256<int>.Zero
                    ),
                    sampleMax
                )
                .CopyTo(merged[8..]);
            for (int k = 0; k < 16; k++)
                scale[k] = scaling[merged[k]];
            Vector256<int> sumLo =
                origLo.AsInt32()
                + Vector256.ShiftRightArithmetic(
                    Vector256.Create((ReadOnlySpan<int>)scale[..8]) * Vector256.Create(noise.Slice(x, 8)) + rounding,
                    blend.ScalingShift
                );
            Vector256<int> sumHi =
                origHi.AsInt32()
                + Vector256.ShiftRightArithmetic(
                    Vector256.Create((ReadOnlySpan<int>)scale[8..]) * Vector256.Create(noise.Slice(x + 8, 8)) + rounding,
                    blend.ScalingShift
                );
            Vector256
                .Narrow(
                    Vector256.Min(Vector256.Max(sumLo, low), high).AsUInt32(),
                    Vector256.Min(Vector256.Max(sumHi, low), high).AsUInt32()
                )
                .CopyTo(target.Slice(x));
        }

        for (; x < width; x++)
            target[x] = ChromaAt(luma, source, noise, x, subX, scaling, blend);
    }

    private static ushort ChromaAt(
        ReadOnlySpan<ushort> luma,
        ReadOnlySpan<ushort> source,
        ReadOnlySpan<int> noise,
        int x,
        int subX,
        ReadOnlySpan<int> scaling,
        ChromaBlend blend
    )
    {
        int lumaX = x << subX;
        int average = subX != 0 ? (luma[lumaX] + luma[Math.Min(lumaX + 1, luma.Length - 1)] + 1) >> 1 : luma[lumaX];
        int orig = source[x];
        int merged = Math.Clamp(((average * blend.LumaMult + blend.Mult * orig) >> 6) + blend.Offset, 0, blend.SampleMax);
        return Add(orig, scaling[merged], noise[x], blend.ScalingShift, blend.Min, blend.Max);
    }

    private static ushort Add(int sample, int scale, int noise, int scalingShift, int min, int max) =>
        (ushort)Math.Clamp(sample + ((scale * noise + (1 << (scalingShift - 1))) >> scalingShift), min, max);
}
