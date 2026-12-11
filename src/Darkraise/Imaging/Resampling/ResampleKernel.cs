namespace Darkraise.Imaging.Resampling;

// The one table of separable reconstruction kernels. A distance is in kernel units: a caller that widens a kernel for
// minification divides the pixel distance by its scale first.
internal static class ResampleKernel
{
    // Half the width of the unscaled kernel, in source pixels.
    internal static double Radius(ResampleFilter filter) =>
        filter switch
        {
            ResampleFilter.Nearest => 0.0,
            ResampleFilter.Box => 0.5,
            ResampleFilter.Bilinear => 1.0,
            ResampleFilter.Bicubic => 2.0,
            ResampleFilter.Mitchell => 2.0,
            ResampleFilter.Lanczos3 => 3.0,
            _ => 1.0,
        };

    // Nearest has no kernel of its own. It answers with the triangle at radius 0, which is what the engine's tile
    // resampler has always been given for it, so its output cannot change.
    internal static double Evaluate(ResampleFilter filter, double t) =>
        filter switch
        {
            ResampleFilter.Box => Box(t),
            ResampleFilter.Bicubic => CatmullRom(t),
            ResampleFilter.Mitchell => Mitchell(t),
            ResampleFilter.Lanczos3 => Lanczos3(t),
            _ => Triangle(t),
        };

    // The value at exactly half a pixel is one half, so a pixel edge that falls on a tap's centre is shared evenly.
    private static double Box(double t)
    {
        t = Math.Abs(t);
        return t < 0.5 ? 1.0
            : t == 0.5 ? 0.5
            : 0.0;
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

    private static double Mitchell(double t)
    {
        const double b = 1.0 / 3.0;
        const double c = 1.0 / 3.0;
        t = Math.Abs(t);
        if (t < 1.0)
            return ((12.0 - 9.0 * b - 6.0 * c) * t * t * t + (-18.0 + 12.0 * b + 6.0 * c) * t * t + (6.0 - 2.0 * b)) / 6.0;
        if (t < 2.0)
            return ((-b - 6.0 * c) * t * t * t + (6.0 * b + 30.0 * c) * t * t + (-12.0 * b - 48.0 * c) * t + (8.0 * b + 24.0 * c))
                / 6.0;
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
