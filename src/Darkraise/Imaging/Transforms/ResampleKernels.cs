using Darkraise.Imaging.Resampling;

namespace Darkraise.Imaging.Transforms;

// Separable resampling kernels shared by every geometric transform (doc 08 §Resampling kernels).
// Weights are generated for one axis at a time; the sampler multiplies per-axis weights for the
// 2D tap and accumulates in premultiplied space.
internal static class ResampleKernels
{
    // Half-width of the unscaled filter footprint in source pixels. Both come from the one kernel table, which
    // answers Nearest with radius 0 and the triangle's value, as this class always has.
    internal static double Radius(ResampleFilter filter) => ResampleKernel.Radius(filter);

    internal static double Evaluate(ResampleFilter filter, double t) => ResampleKernel.Evaluate(filter, t);

    // Builds normalized weights for the taps covering a center-aligned coordinate. `scale` (>= 1)
    // widens the kernel for minification; weights sum to one over the full (unclipped) tap range so
    // that out-of-source taps drop coverage instead of biasing color.
    internal static (int Start, int Count) BuildWeights(ResampleFilter filter, double center, double scale, Span<double> weights)
    {
        double radius = Radius(filter) * scale;
        int start = (int)Math.Ceiling(center - radius);
        int end = (int)Math.Floor(center + radius);
        int count = end - start + 1;
        if (count > weights.Length)
            count = weights.Length;
        double sum = 0;
        for (int i = 0; i < count; i++)
        {
            double w = Evaluate(filter, (center - (start + i)) / scale);
            weights[i] = w;
            sum += w;
        }
        if (sum != 0)
            for (int i = 0; i < count; i++)
                weights[i] /= sum;
        return (start, count);
    }

    // A picture's pixels are not surrounded by transparent ones: the weights that fall outside it are dropped and the
    // others share their part, or an opaque picture would get a see-through border.
    internal static void KeepInside(Span<double> weights, int start, int length)
    {
        double kept = 0;
        bool dropped = false;
        for (int i = 0; i < weights.Length; i++)
        {
            if ((uint)(start + i) < (uint)length)
                kept += weights[i];
            else
            {
                weights[i] = 0;
                dropped = true;
            }
        }
        if (!dropped || kept <= 0)
            return;
        for (int i = 0; i < weights.Length; i++)
            weights[i] /= kept;
    }
}
