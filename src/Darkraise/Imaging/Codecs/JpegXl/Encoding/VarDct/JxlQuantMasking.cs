// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_adaptive_quantization.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The visual model of the quantisation analysis: how much a block's own content hides an error in it. Every constant is
// a float the reference declares or a double it rounds to one, and every sum keeps the reference's order.
internal static class JxlQuantMasking
{
    private const int BlockDim = 8;

    // SimpleGamma, butteraugli's logarithmic gamma.
    private const float GammaMul = 226.77216153508914f;
    private const float GammaMul2 = 1.0f / 73.377132366608819f;
    private const float Log2 = 0.693147181f;
    private const float GammaResultMul = GammaMul2 * 18.6580932135f * Log2;
    private const float GammaOffset = 7.7825991679894591f;

    private const float BlueLimit = (float)0.027121074570634722;

    // RatioOfDerivativesOfCubicRootToSimpleGamma, as numerator and denominator: the quotient, or its inverse, moves a
    // difference between the opsin space of the codec and butteraugli's.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static (JxlFloat8 Numerator, JxlFloat8 Denominator) GammaRatio(JxlFloat8 value)
    {
        const float epsilon = (float)1e-2;
        value = JxlFloat8.Max(value, JxlFloat8.Splat(0));
        JxlFloat8 squared = value * value;
        return (
            JxlFloat8.MulAdd(JxlFloat8.Splat(Log2 * GammaMul) * value, squared, JxlFloat8.Splat((GammaOffset * Log2) + epsilon)),
            JxlFloat8.MulAdd(JxlFloat8.Splat(GammaResultMul * 3 * GammaMul), squared, JxlFloat8.Splat(epsilon))
        );
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JxlFloat8 MaskingSqrt(JxlFloat8 value)
    {
        const float logOffset = 27.505837037000106f;
        const float mul = (float)(211.66567973503678f * 1e8);
        return JxlFloat8.Splat(0.25f)
            * JxlFloat8.Sqrt(JxlFloat8.MulAdd(value, JxlFloat8.Sqrt(JxlFloat8.Splat(mul)), JxlFloat8.Splat(logOffset)));
    }

    // One row of FuzzyErosion: for each block, the sum over its 2x2 cells of a weighted mean of the four smallest values
    // around the cell. A smooth cell nearby so lowers the masking of a busy one. Cells past the edges are not looked at:
    // the edge cell stands for them.
    public static void Erode(ReadOnlySpan<float> cells, int width, int height, int blockY, float distance, Span<float> output)
    {
        float mul = distance < 2.0f ? (2.0f - distance) * (1.0f / 2.0f) : 0;
        float mul0 = 0.125f;
        float mul1 = 0.10f + (mul * -0.10f);
        float mul2 = 0.09f + (mul * -0.09f);
        float mul3 = 0.06f + (mul * -0.06f);
        float norm = 0.29959705784054957f / (mul0 + mul1 + mul2 + mul3);
        mul0 *= norm;
        mul1 *= norm;
        mul2 *= norm;
        mul3 *= norm;

        output.Clear();
        for (int y = blockY * 2; y < (blockY * 2) + 2; y++)
        {
            ReadOnlySpan<float> row = cells.Slice(y * width, width);
            ReadOnlySpan<float> above = cells.Slice(Math.Max(y - 1, 0) * width, width);
            ReadOnlySpan<float> below = cells.Slice(Math.Min(y + 1, height - 1) * width, width);
            for (int x = 0; x < row.Length; x++)
            {
                int left = Math.Max(x - 1, 0);
                int right = Math.Min(x + 1, width - 1);
                float min0 = row[x];
                float min1 = row[left];
                float min2 = row[right];
                float min3 = above[left];
                Order(ref min0, ref min1);
                Order(ref min0, ref min2);
                Order(ref min0, ref min3);
                Order(ref min1, ref min2);
                Order(ref min1, ref min3);
                Order(ref min2, ref min3);
                KeepSmallest(above[x], ref min0, ref min1, ref min2, ref min3);
                KeepSmallest(above[right], ref min0, ref min1, ref min2, ref min3);
                KeepSmallest(below[left], ref min0, ref min1, ref min2, ref min3);
                KeepSmallest(below[x], ref min0, ref min1, ref min2, ref min3);
                KeepSmallest(below[right], ref min0, ref min1, ref min2, ref min3);
                output[x / 2] += (mul0 * min0) + (mul1 * min1) + (mul2 * min2) + (mul3 * min3);
            }
        }
    }

    // ComputeMaskForAcStrategyUse.
    public static float StrategyMask(float value) => 1.0f / (value + 0.001f);

    // The exponent of a block's quantisation: ComputeMask of its eroded activity, then what its high frequencies, its
    // brightness and its blue add. The planes are X, Y and B; offset is the block's first sample.
    public static float Exponent(float activity, float[][] planes, int offset, int stride)
    {
        ref float x = ref planes[0][offset];
        ref float y = ref planes[1][offset];
        ref float b = ref planes[2][offset];
        var step = (nuint)stride;
        float exponent = Mask(activity);
        exponent = HighFrequencies(planes[1], offset, stride) + exponent;
        exponent = (0.1005613337192697f * FastLog2(Brightness(ref x, ref y, step))) + exponent;
        return Blue(ref x, ref y, ref b, step) + exponent;
    }

    // FastPow2f, with the rounding of the encoder's lanes.
    public static float FastPow2(float value) => FirstLane(JxlFastMath.FastPow2f(JxlFloat8.Splat(value)));

    private static float FastLog2(float value) => FirstLane(JxlFastMath.FastLog2f(JxlFloat8.Splat(value)));

    private static float FirstLane(JxlFloat8 value)
    {
        Span<float> lanes = stackalloc float[JxlFloat8.Count];
        JxlFloat8.Store(value, lanes);
        return lanes[0];
    }

    private static float Mask(float activity)
    {
        const float offset3 = 3.7179635626140772f;
        float v1 = MathF.Max(activity * 0.80061762862741759f, 1e-3f);
        float v2 = 1.0f / (v1 + 302.59587815579727f);
        float v3 = 1.0f / ((v1 * v1) + offset3);
        float v4 = 1.0f / ((v1 * v1) + (0.25f * offset3));
        return -0.7647f + ((9.4708735624378946f * v4) + ((17.35036561631863f * v2) + (6.7943250517376494f * v3)));
    }

    // HfModulation: the differences between neighbours inside the block, each capped.
    private static float HighFrequencies(ReadOnlySpan<float> plane, int offset, int stride)
    {
        // The last sample of a row has its right neighbour in the next block, or past the end of the plane.
        var inside = JxlFloat8.Load([1, 1, 1, 1, 1, 1, 1, 0]);
        var limit = JxlFloat8.Splat((float)0.0206);
        var sum = JxlFloat8.Splat(0);
        var row = JxlFloat8.Load(plane[offset..]);
        for (int dy = 0; dy < BlockDim; dy++)
        {
            ReadOnlySpan<float> next = plane[(offset + (dy * stride) + 1)..];
            var right = JxlFloat8.Load(next.Length >= JxlFloat8.Count ? next : [.. next, 0]);
            sum += JxlFloat8.Min(limit, JxlFloat8.Abs(row - right)) * inside;
            if (dy < BlockDim - 1)
            {
                var below = JxlFloat8.Load(plane[(offset + ((dy + 1) * stride))..]);
                sum += JxlFloat8.Min(limit, JxlFloat8.Abs(row - below));
                row = below;
            }
        }

        return (JxlFloat8.Sum(sum) * (float)-0.38) + (float)0.42;
    }

    // GammaModulation: the mean of the inverse gamma ratio over the block's red and green.
    private static float Brightness(ref float x, ref float y, nuint stride)
    {
        var bias = JxlFloat8.Splat(0.16f);
        var sum = JxlFloat8.Splat(0);
        for (nuint dy = 0; dy < BlockDim; dy++)
        {
            JxlFloat8 rowY = JxlFloat8.Load(ref y, dy * stride) + bias;
            var rowX = JxlFloat8.Load(ref x, dy * stride);
            var (redNumerator, redDenominator) = GammaRatio(rowY - rowX);
            sum += redDenominator / redNumerator;
            var (greenNumerator, greenDenominator) = GammaRatio(rowY + rowX);
            sum += greenDenominator / greenNumerator;
        }

        return JxlFloat8.Sum(sum) * (0.5f / 64);
    }

    // BlueModulation: more bits where blue exceeds the other channels, as their saturation leaves it visible, but not for
    // a block that is blue all over.
    private static float Blue(ref float x, ref float y, ref float b, nuint stride)
    {
        const float maxLimit = 15.398788439047934f;
        var zero = JxlFloat8.Splat(0);
        var limit = JxlFloat8.Splat(BlueLimit);
        var offset = JxlFloat8.Splat((float)0.084381641171960495);
        JxlFloat8 lanes = zero;
        for (nuint dy = 0; dy < BlockDim; dy++)
        {
            var blue = JxlFloat8.Load(ref b, dy * stride);
            JxlFloat8 others = (JxlFloat8.Load(ref y, dy * stride) + offset) + JxlFloat8.Abs(JxlFloat8.Load(ref x, dy * stride));
            lanes += JxlFloat8.IfLess(others, blue, JxlFloat8.Min(blue - others, limit), zero);
        }

        float sum = JxlFloat8.Sum(lanes);
        if (sum >= 32 * BlueLimit)
        {
            sum = (64 * BlueLimit) - sum;
        }

        return Math.Min(sum, maxLimit * BlueLimit) * (float)0.14207000358439159;
    }

    private static void Order(ref float a, ref float b)
    {
        if (a > b)
        {
            (a, b) = (b, a);
        }
    }

    // StoreMin4.
    private static void KeepSmallest(float value, ref float min0, ref float min1, ref float min2, ref float min3)
    {
        if (value >= min3)
        {
            return;
        }

        if (value < min0)
        {
            (min0, min1, min2, min3) = (value, min0, min1, min2);
        }
        else if (value < min1)
        {
            (min1, min2, min3) = (value, min1, min2);
        }
        else if (value < min2)
        {
            (min2, min3) = (value, min2);
        }
        else
        {
            min3 = value;
        }
    }
}
