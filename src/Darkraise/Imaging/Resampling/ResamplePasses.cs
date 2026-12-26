using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Resampling;

// The two convolution passes over rows of 32-bit floats. The horizontal pass adds every fourth tap into one of four
// sums, from zero and in tap order, and then the first and third to the second and fourth; the vertical pass adds one
// tap at a time. Each tap is a separate multiply and add, so every implementation of a pass gives the same bits.
internal static partial class ResamplePasses
{
    [ThreadStatic]
    private static SimdWidth? t_forcedWidth;

    // For tests: the width this thread's passes run at, or null for the processor's.
    internal static SimdWidth? ForcedWidth
    {
        get => t_forcedWidth;
        set => t_forcedWidth = value;
    }

    // Filters one row of interleaved pixels along its length: target pixel x is the weighted sum of the source pixels
    // the table names for x.
    internal static void Horizontal(ReadOnlySpan<float> source, Span<float> target, int channels, ResampleWeights weights)
    {
        switch (t_forcedWidth ?? SimdSupport.Detected)
        {
            case SimdWidth.V256:
                HorizontalV256(source, target, channels, weights);
                break;
            case SimdWidth.V128:
                HorizontalV128(source, target, channels, weights);
                break;
            default:
                HorizontalScalar(source, target, channels, weights);
                break;
        }
    }

    // Adds one filtered row, times its weight, into a row of sums: one tap of the vertical pass.
    internal static void Vertical(ReadOnlySpan<float> source, Span<float> sums, float weight)
    {
        switch (t_forcedWidth ?? SimdSupport.Detected)
        {
            case SimdWidth.V256:
                VerticalV256(source, sums, weight);
                break;
            case SimdWidth.V128:
                VerticalV128(source, sums, weight);
                break;
            default:
                VerticalScalar(source, sums, weight);
                break;
        }
    }

    // Four taps of the vertical pass at once: what four calls of Vertical, first to fourth, give.
    internal static void VerticalFour(
        ReadOnlySpan<float> first,
        ReadOnlySpan<float> second,
        ReadOnlySpan<float> third,
        ReadOnlySpan<float> fourth,
        Span<float> sums,
        ReadOnlySpan<float> taps
    )
    {
        int done = (t_forcedWidth ?? SimdSupport.Detected) switch
        {
            SimdWidth.V256 => VerticalFourV256(first, second, third, fourth, sums, taps),
            SimdWidth.V128 => VerticalFourV128(first, second, third, fourth, sums, taps),
            _ => 0,
        };
        for (int i = done; i < sums.Length; i++)
            sums[i] = sums[i] + (taps[0] * first[i]) + (taps[1] * second[i]) + (taps[2] * third[i]) + (taps[3] * fourth[i]);
    }

    internal static void HorizontalScalar(ReadOnlySpan<float> source, Span<float> target, int channels, ResampleWeights weights)
    {
        ReadOnlySpan<int> firsts = weights.Firsts;
        ReadOnlySpan<int> counts = weights.Counts;
        ReadOnlySpan<float> table = weights.Weights;
        int stride = weights.Stride;
        for (int x = 0; x < firsts.Length; x++)
        {
            ReadOnlySpan<float> taps = table.Slice(x * stride, counts[x]);
            ReadOnlySpan<float> pixels = source.Slice(firsts[x] * channels, taps.Length * channels);
            for (int c = 0; c < channels; c++)
            {
                target[(x * channels) + c] = Channel(pixels, taps, channels, c);
            }
        }
    }

    private static float Channel(ReadOnlySpan<float> pixels, ReadOnlySpan<float> taps, int channels, int channel)
    {
        float s0 = 0f,
            s1 = 0f,
            s2 = 0f,
            s3 = 0f;
        for (int k = 0; k < taps.Length; k++)
        {
            float product = taps[k] * pixels[(k * channels) + channel];
            switch (k & 3)
            {
                case 0:
                    s0 += product;
                    break;
                case 1:
                    s1 += product;
                    break;
                case 2:
                    s2 += product;
                    break;
                default:
                    s3 += product;
                    break;
            }
        }

        return (s0 + s2) + (s1 + s3);
    }

    internal static void VerticalScalar(ReadOnlySpan<float> source, Span<float> sums, float weight)
    {
        source = source[..sums.Length];
        for (int i = 0; i < sums.Length; i++)
        {
            sums[i] += weight * source[i];
        }
    }
}
