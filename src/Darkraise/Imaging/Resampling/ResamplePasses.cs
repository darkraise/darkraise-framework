using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Resampling;

// The two convolution passes over rows of 32-bit floats. Each tap costs one multiply and one add, in tap order and
// starting from zero, so every implementation of a pass gives the same bits.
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
                float sum = 0f;
                for (int k = 0; k < taps.Length; k++)
                {
                    sum += taps[k] * pixels[(k * channels) + c];
                }

                target[(x * channels) + c] = sum;
            }
        }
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
