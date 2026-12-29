// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/strategies/generic/dct-generic.c, src/strategies/generic/quant-generic.c, src/transform.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Filters;
using Darkraise.Imaging.Codecs.Heic.Hevc.Simd;
using Darkraise.Imaging.Codecs.Heic.Hevc.Transform;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// One TU's transform and quantisation. Every buffer holds size * size entries row by row, size being 1 << log2Size, and
// stays the caller's.
internal static partial class HevcResidualCoder
{
    private const int DynamicRange = 15;
    private const int SignHidingDistance = 4;

    // MAX_TR_DYNAMIC_RANGE - bitdepth - log2 size is how far the forward transform scales up; a level is
    // |c| * scale >> (QuantShift + qp / 6 + that).
    private const int QuantShift = 14;

    private static ReadOnlySpan<int> QuantScales => [26214, 23302, 20560, 18396, 16384, 14564];

    private static ReadOnlySpan<int> InverseQuantScales => [40, 45, 51, 57, 64, 72];

    // The forward transform of a residual whose magnitude is below 1 << bitDepth: DST-VII for isDst, else DCT-II, with
    // each pass's rounding and its truncation to 16 bits.
    internal static void Forward(
        ReadOnlySpan<short> residual,
        Span<short> coefficients,
        int log2Size,
        bool isDst,
        int bitDepth
    ) => HevcEncoderSimd.Forward(residual, coefficients, 1 << log2Size, isDst, log2Size - 1 + (bitDepth - 8), log2Size + 6);

    // Levels with sign data hiding: plain rounding (171/512) for a 4x4 TU, rate-distortion optimised otherwise. contexts
    // are the committed states. transformDepth counts from the CU and selects the coded block flag's context.
    internal static void Quantize(
        ReadOnlySpan<short> coefficients,
        Span<short> levels,
        in HevcTuParameters tu,
        ReadOnlySpan<byte> contexts
    )
    {
        if (tu.Log2Size == 2)
            QuantizePlain(coefficients, levels, tu);
        else
            QuantizeOptimised(coefficients, levels, tu, contexts);
    }

    // Codes one TU: residual, transform, quantisation and, when a level is non-zero, the inverse of both added to the
    // prediction; otherwise reconstruction becomes the prediction. Returns whether a level is non-zero. reconstruction
    // may be the same samples as prediction.
    internal static bool Code(
        ReadOnlySpan<ushort> source,
        int sourceStride,
        ReadOnlySpan<ushort> prediction,
        int predictionStride,
        Span<ushort> reconstruction,
        int reconstructionStride,
        Span<short> levels,
        in HevcTuParameters tu,
        ReadOnlySpan<byte> contexts
    )
    {
        int size = 1 << tu.Log2Size;
        int count = size * size;
        bool isDst = tu.Component == 0 && size == 4 && !tu.IsInter;
        levels = levels[..count];
        Span<short> residual = stackalloc short[count];
        Span<short> coefficients = stackalloc short[count];
        HevcEncoderSimd.Subtract(source, sourceStride, prediction, predictionStride, residual, size);
        Forward(residual, coefficients, tu.Log2Size, isDst, tu.BitDepth);
        Quantize(coefficients, levels, tu, contexts);
        if (!levels.ContainsAnyExcept((short)0))
        {
            for (int y = 0; y < size; y++)
                prediction.Slice(y * predictionStride, size).CopyTo(reconstruction[(y * reconstructionStride)..]);
            return false;
        }

        int qp = ScaledQp(tu);
        Span<int> scaled = stackalloc int[count];
        Span<int> difference = stackalloc int[count];
        HevcEncoderSimd.Dequantize(levels, scaled, InverseQuantScales[qp % 6] << (qp / 6), 20 - QuantShift - TransformShift(tu));
        if (isDst)
            HevcTransformSimd.InverseSine(scaled, difference, tu.BitDepth);
        else
            HevcInverseTransform.Inverse(scaled, difference, tu.Log2Size, dst: false, tu.BitDepth);
        HevcEncoderSimd.Add(
            prediction,
            predictionStride,
            difference,
            reconstruction,
            reconstructionStride,
            size,
            (1 << tu.BitDepth) - 1
        );
        return true;
    }

    // Qp'Y or Qp'C of 8.6.1 with both chroma offsets 0.
    private static int ScaledQp(in HevcTuParameters tu) =>
        (tu.Component == 0 ? tu.Qp : HevcDeblocking.ChromaQp(tu.Qp)) + (6 * (tu.BitDepth - 8));

    private static int TransformShift(in HevcTuParameters tu) => DynamicRange - tu.BitDepth - tu.Log2Size;

    // kvz_quant for the one coefficient group of a 4x4 block. A level is below 2^15 * 26214 >> 19, so the clips to 16 bits
    // have no effect and are left out here and in the optimised quantiser, where a level is below 2^15 * 26214 >> 16.
    private static void QuantizePlain(ReadOnlySpan<short> coefficients, Span<short> levels, in HevcTuParameters tu)
    {
        int qp = ScaledQp(tu);
        int shift = QuantShift + (qp / 6) + TransformShift(tu);
        Span<int> remainders = stackalloc int[16];
        int sum = HevcEncoderSimd.Quantize4x4(coefficients, levels, remainders, QuantScales[qp % 6], 171 << (shift - 9), shift);
        if (sum < 2)
            return;

        ReadOnlySpan<byte> scan = HevcScan.Order(tu.Scan, 4);
        int first = 0;
        while (levels[scan[first]] == 0)
            first++;
        int last = 15;
        while (levels[scan[last]] == 0)
            last--;
        int signBit = levels[scan[first]] > 0 ? 0 : 1;
        if (last - first < SignHidingDistance || signBit == (sum & 1))
            return;

        // The level whose change by one costs the least distortion; the first one may not become zero.
        int best = int.MaxValue;
        int position = 0;
        int change = 0;
        for (int n = last; n >= 0; n--)
        {
            int at = scan[n];
            int cost = -remainders[at];
            int step = 1;
            if (levels[at] != 0 && remainders[at] <= 0)
            {
                if (n == first && Math.Abs((int)levels[at]) == 1)
                    continue;
                cost = remainders[at];
                step = -1;
            }
            else if (n < first && (coefficients[at] < 0 ? 1 : 0) != signBit)
            {
                continue;
            }

            if (cost < best)
            {
                best = cost;
                position = at;
                change = step;
            }
        }

        levels[position] += (short)(coefficients[position] < 0 ? -change : change);
    }
}

// Component is 0 to 2; Qp the picture's luma QP, from which the chroma QP follows; Scan an index of HevcScan; Lambda
// HevcLambda.For(Qp); IsInter is for blocks from other pictures, which video alone has.
internal readonly record struct HevcTuParameters(
    int Component,
    int Log2Size,
    int Scan,
    int TransformDepth,
    int Qp,
    int BitDepth,
    double Lambda,
    bool IsInter = false
);
