namespace Darkraise.Imaging.Resampling;

// The two convolution passes over rows of 32-bit floats. Each tap costs one multiply and one add, in tap order and
// starting from zero, so every implementation of a pass gives the same bits.
internal static class ResamplePasses
{
    // Filters one row of interleaved pixels along its length: target pixel x is the weighted sum of the source pixels
    // the table names for x.
    internal static void Horizontal(ReadOnlySpan<float> source, Span<float> target, int channels, ResampleWeights weights) =>
        HorizontalScalar(source, target, channels, weights);

    // Adds one filtered row, times its weight, into a row of sums: one tap of the vertical pass.
    internal static void Vertical(ReadOnlySpan<float> source, Span<float> sums, float weight) =>
        VerticalScalar(source, sums, weight);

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
