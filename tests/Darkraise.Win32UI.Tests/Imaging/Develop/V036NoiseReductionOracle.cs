using Darkraise.Imaging.Develop;

namespace Darkraise.Imaging.Tests.Develop;

/// <summary>
/// v0.36's noise reduction, frozen: the oracle the identity tests compare the live wavelet step against,
/// so they cannot compare the new code with itself. Never edit it.
/// </summary>
internal static class V036NoiseReductionOracle
{
    internal static void Apply(FloatPlane r, FloatPlane g, FloatPlane b, SpatialSettings s, int level, PlanePool pool)
    {
        if (!s.HasNoiseReduction)
            return;
        int count = r.Width * r.Height;
        SpatialKernels.ToLumaChroma(r.Data, g.Data, b.Data, count);
        if (s.Luminance > 0)
            Shrink(r, NoiseReduction.LuminanceThresholds, s.Luminance / 100f, level, pool);
        if (s.Color > 0)
        {
            Shrink(g, NoiseReduction.ColorThresholds, s.Color / 100f, level, pool);
            Shrink(b, NoiseReduction.ColorThresholds, s.Color / 100f, level, pool);
        }
        SpatialKernels.FromLumaChroma(r.Data, g.Data, b.Data, count);
    }

    private static void Shrink(FloatPlane plane, float[] thresholds, float strength, int level, PlanePool pool)
    {
        int scales = NoiseReduction.ScalesAt(thresholds, level);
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
