namespace Darkraise.Imaging.Develop;

/// <summary>
/// À-trous wavelet shrinkage (Starck and Murtagh) on sRGB-encoded luma and opponent chroma (spec §3.4).
/// Thresholds are absolute, so every tile agrees without a global noise estimate. At pyramid level L,
/// level-L scale j stands for full-resolution scale j + L and uses that scale's threshold.
/// </summary>
internal static class NoiseReduction
{
    // Full-resolution scales 0, 1, 2 (and 3 for colour), in encoded units at slider 100. Starting
    // values for the owner review (spec §5.5).
    internal static readonly float[] LuminanceThresholds = [0.030f, 0.015f, 0.008f];
    internal static readonly float[] ColorThresholds = [0.040f, 0.030f, 0.020f, 0.010f];

    internal static int ScalesAt(float[] thresholds, int level) =>
        Math.Max(0, thresholds.Length - level);

    /// <summary>Scale j reads 2·2^j pixels either side, so n scales need 2·(2^n − 1).</summary>
    internal static int MarginFor(int scales) => 2 * ((1 << scales) - 1);

    internal static int MarginAt(SpatialSettings s, int level)
    {
        int luminance = s.Luminance > 0 ? MarginFor(ScalesAt(LuminanceThresholds, level)) : 0;
        int color = s.Color > 0 ? MarginFor(ScalesAt(ColorThresholds, level)) : 0;
        return Math.Max(luminance, color);
    }

    /// <summary>Denoises the planes in place. They hold linear working RGB on entry and on return; the
    /// result is valid in the region inset by <see cref="MarginAt"/>.</summary>
    internal static void Apply(
        FloatPlane r,
        FloatPlane g,
        FloatPlane b,
        SpatialSettings s,
        int level,
        PlanePool pool
    )
    {
        if (!s.HasNoiseReduction)
            return;
        int count = r.Width * r.Height;
        SpatialKernels.ToLumaChroma(r.Data, g.Data, b.Data, count);
        if (s.Luminance > 0)
            Shrink(r, LuminanceThresholds, s.Luminance / 100f, level, pool);
        if (s.Color > 0)
        {
            Shrink(g, ColorThresholds, s.Color / 100f, level, pool);
            Shrink(b, ColorThresholds, s.Color / 100f, level, pool);
        }
        SpatialKernels.FromLumaChroma(r.Data, g.Data, b.Data, count);
    }

    private static void Shrink(
        FloatPlane plane,
        float[] thresholds,
        float strength,
        int level,
        PlanePool pool
    )
    {
        int scales = ScalesAt(thresholds, level);
        if (scales == 0)
            return;
        int w = plane.Width,
            h = plane.Height,
            n = w * h;
        using var first = pool.Rent(w, h);
        using var second = pool.Rent(w, h);
        using var scratch = pool.Rent(w, h);
        using var sum = pool.Rent(w, h);
        var current = first.Data;
        var next = second.Data;
        var total = sum.Data;
        Array.Copy(plane.Data, current, n);
        Array.Clear(total, 0, n);

        for (int j = 0; j < scales; j++)
        {
            SpatialKernels.B3Smooth(current, next, scratch.Data, w, h, 1 << j);
            float t = strength * thresholds[j + level];
            for (int i = 0; i < n; i++)
            {
                float d = current[i] - next[i];
                float m = MathF.Abs(d) - t;
                total[i] += m > 0f ? MathF.CopySign(m, d) : 0f;
            }
            (current, next) = (next, current);
        }

        var result = plane.Data;
        for (int i = 0; i < n; i++)
            result[i] = total[i] + current[i];
    }
}
