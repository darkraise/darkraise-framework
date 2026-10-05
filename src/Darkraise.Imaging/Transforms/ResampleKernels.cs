namespace Darkraise.Imaging.Transforms;

public enum ResampleFilter : byte
{
    Nearest,
    Bilinear,
    Bicubic,
    Lanczos3,
}

// Separable resampling kernels shared by every geometric transform (doc 08 §Resampling kernels).
// Weights are generated for one axis at a time; the sampler multiplies per-axis weights for the
// 2D tap and accumulates in premultiplied space.
internal static class ResampleKernels
{
    // Half-width of the unscaled filter footprint in source pixels.
    internal static double Radius(ResampleFilter filter) =>
        filter switch
        {
            ResampleFilter.Nearest => 0.0,
            ResampleFilter.Bilinear => 1.0,
            ResampleFilter.Bicubic => 2.0,
            ResampleFilter.Lanczos3 => 3.0,
            _ => 1.0,
        };

    internal static double Evaluate(ResampleFilter filter, double t) =>
        filter switch
        {
            ResampleFilter.Bilinear => Triangle(t),
            ResampleFilter.Bicubic => CatmullRom(t),
            ResampleFilter.Lanczos3 => Lanczos3(t),
            _ => Triangle(t),
        };

    // Builds normalized weights for the taps covering a center-aligned coordinate. `scale` (>= 1)
    // widens the kernel for minification; weights sum to one over the full (unclipped) tap range so
    // that out-of-source taps drop coverage instead of biasing color.
    internal static (int Start, int Count) BuildWeights(
        ResampleFilter filter,
        double center,
        double scale,
        Span<double> weights
    )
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

    private static double Triangle(double t)
    {
        t = Math.Abs(t);
        return t < 1.0 ? 1.0 - t : 0.0;
    }

    private static double CatmullRom(double t)
    {
        const double a = -0.5;
        t = Math.Abs(t);
        if (t < 1.0)
            return (a + 2.0) * t * t * t - (a + 3.0) * t * t + 1.0;
        if (t < 2.0)
            return a * t * t * t - 5.0 * a * t * t + 8.0 * a * t - 4.0 * a;
        return 0.0;
    }

    private static double Lanczos3(double t)
    {
        t = Math.Abs(t);
        if (t < 1e-9)
            return 1.0;
        if (t >= 3.0)
            return 0.0;
        double pt = Math.PI * t;
        return 3.0 * Math.Sin(pt) * Math.Sin(pt / 3.0) / (pt * pt);
    }
}
