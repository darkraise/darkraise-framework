using System.Runtime.Intrinsics;
using Darkraise.Imaging.Pixels;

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

    // How much of what thresholding removed Luminance Contrast gives back, per full-resolution scale.
    internal static readonly float[] ContrastWeights = [0f, 0.5f, 1.0f];

    // Texture's weight per full-resolution scale (spec §3.1). ω₀ = 0 leaves noise-sized detail to noise
    // reduction; the knee keeps strong edges from being haloed or softened.
    internal static readonly float[] TextureWeights = [0f, 0.6f, 1.0f, 0.7f];
    internal const float TextureKnee = 0.04f;

    internal static int ScalesAt(float[] thresholds, int level) => Math.Max(0, thresholds.Length - level);

    /// <summary>Scale j reads 2·2^j pixels either side, so n scales need 2·(2^n − 1).</summary>
    internal static int MarginFor(int scales) => 2 * ((1 << scales) - 1);

    /// <summary>Luminance Detail and Color Detail: 2 at 0 (smoother), 1 at 50, 0.5 at 100.</summary>
    internal static float DetailFactor(float detail) => MathF.Pow(2f, (50f - detail) / 50f);

    /// <summary>Color Smoothness: 0.5 at 0, 1 at 50, 2 at 100 (removes more low-frequency mottling).</summary>
    internal static float SmoothnessFactor(float smoothness) => MathF.Pow(2f, (smoothness - 50f) / 50f);

    internal static int LumaScalesAt(SpatialSettings s, int level) =>
        Math.Max(
            s.Luminance > 0 ? ScalesAt(LuminanceThresholds, level) : 0,
            s.Texture != 0 ? ScalesAt(TextureWeights, level) : 0
        );

    internal static int MarginAt(SpatialSettings s, int level)
    {
        int luminance = MarginFor(LumaScalesAt(s, level));
        int color = s.Color > 0 ? MarginFor(ScalesAt(ColorThresholds, level)) : 0;
        return Math.Max(luminance, color);
    }

    /// <summary>Denoises the planes in place. They hold linear working RGB on entry and on return; the
    /// result is valid in the region inset by <see cref="MarginAt"/>.</summary>
    internal static void Apply(FloatPlane r, FloatPlane g, FloatPlane b, SpatialSettings s, int level, PlanePool pool) =>
        Apply(r, g, b, s, level, pool, SimdSupport.Detected);

    // The vector loops evaluate each pixel with the scalar loops' operations in the scalar order, as
    // SpatialKernels.B3Smooth does, so the three agree bit for bit; `width` exists only so the checks can
    // compare them. Per-scale decisions (denoise, a non-zero gain) stay per scale on both paths.
    internal static void Apply(
        FloatPlane r,
        FloatPlane g,
        FloatPlane b,
        SpatialSettings s,
        int level,
        PlanePool pool,
        SimdWidth width
    )
    {
        if (!s.HasWavelet)
            return;
        int count = r.Width * r.Height;
        SpatialKernels.ToLumaChroma(r.Data, g.Data, b.Data, count);
        if (s.IsV036Wavelet)
        {
            if (s.Luminance > 0)
                Shrink(r, LuminanceThresholds, s.Luminance / 100f, level, pool, width);
            if (s.Color > 0)
            {
                Shrink(g, ColorThresholds, s.Color / 100f, level, pool, width);
                Shrink(b, ColorThresholds, s.Color / 100f, level, pool, width);
            }
        }
        else
        {
            if (LumaScalesAt(s, level) > 0)
                Luma(r, s, level, pool, width);
            if (s.Color > 0)
            {
                Chroma(g, s, level, pool, width);
                Chroma(b, s, level, pool, width);
            }
        }
        SpatialKernels.FromLumaChroma(r.Data, g.Data, b.Data, count);
    }

    private static void Shrink(FloatPlane plane, float[] thresholds, float strength, int level, PlanePool pool, SimdWidth width)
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
            SpatialKernels.B3Smooth(current, next, scratch.Data, w, h, 1 << j, width);
            float t = strength * thresholds[j + level];
            AccumulateShrunk(current, next, total, n, t, width);
            (current, next) = (next, current);
        }

        AddInto(plane.Data, total, current, n, width);
    }

    /// <summary>The luma channel with Luminance Detail scaling every threshold and Luminance Contrast
    /// giving back part of what thresholding removed (spec §3.2).</summary>
    private static void Luma(FloatPlane plane, SpatialSettings s, int level, PlanePool pool, SimdWidth width)
    {
        int scales = LumaScalesAt(s, level);
        float strength = s.Luminance / 100f;
        float lambda = DetailFactor(s.LuminanceDetail);
        float contrast = s.LuminanceContrast / 100f;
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

        float k = s.Texture / 100f;
        for (int j = 0; j < scales; j++)
        {
            SpatialKernels.B3Smooth(current, next, scratch.Data, w, h, 1 << j, width);
            int f = j + level;
            bool denoise = s.Luminance > 0 && f < LuminanceThresholds.Length;
            float t = denoise ? strength * LuminanceThresholds[f] * lambda : 0f;
            float addBack = denoise ? contrast * ContrastWeights[f] : 0f;
            float gain = k * TextureWeights[f];
            AccumulateLuma(current, next, total, n, denoise, t, addBack, gain, width);
            (current, next) = (next, current);
        }

        AddInto(plane.Data, total, current, n, width);
    }

    /// <summary>A chroma channel with Color Detail scaling the fine scales' thresholds and Color
    /// Smoothness the coarse ones'. Smoothness adds no fifth scale, which would raise the level-0 margin
    /// to 62 px (spec §3.2).</summary>
    private static void Chroma(FloatPlane plane, SpatialSettings s, int level, PlanePool pool, SimdWidth width)
    {
        int scales = ScalesAt(ColorThresholds, level);
        if (scales == 0)
            return;
        float strength = s.Color / 100f;
        float detail = DetailFactor(s.ColorDetail);
        float smoothness = SmoothnessFactor(s.ColorSmoothness);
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
            SpatialKernels.B3Smooth(current, next, scratch.Data, w, h, 1 << j, width);
            int f = j + level;
            float t = strength * ColorThresholds[f] * (f < 2 ? detail : smoothness);
            AccumulateShrunk(current, next, total, n, t, width);
            (current, next) = (next, current);
        }

        AddInto(plane.Data, total, current, n, width);
    }

    private static void AccumulateShrunk(float[] current, float[] next, float[] total, int n, float t, SimdWidth width)
    {
        int i = 0;
        if (width == SimdWidth.V256)
        {
            var tv = Vector256.Create(t);
            for (; i + Lanes <= n; i += Lanes)
                Store(Load(total, i) + SoftThreshold(Load(current, i) - Load(next, i), tv), total, i);
        }
        else if (width == SimdWidth.V128)
        {
            var tv = Vector128.Create(t);
            for (; i + Lanes128 <= n; i += Lanes128)
                Store(Load128(total, i) + SoftThreshold(Load128(current, i) - Load128(next, i), tv), total, i);
        }
        for (; i < n; i++)
        {
            float d = current[i] - next[i];
            float m = MathF.Abs(d) - t;
            total[i] += m > 0f ? MathF.CopySign(m, d) : 0f;
        }
    }

    private static void AccumulateLuma(
        float[] current,
        float[] next,
        float[] total,
        int n,
        bool denoise,
        float t,
        float addBack,
        float gain,
        SimdWidth width
    )
    {
        int i = 0;
        if (width == SimdWidth.V256)
        {
            var tv = Vector256.Create(t);
            var addBackV = Vector256.Create(addBack);
            var gainV = Vector256.Create(gain);
            var one = Vector256.Create(1f);
            var knee = Vector256.Create(TextureKnee);
            for (; i + Lanes <= n; i += Lanes)
            {
                var d = Load(current, i) - Load(next, i);
                var d1 = d;
                if (denoise)
                {
                    var shrunk = SoftThreshold(d, tv);
                    d1 = shrunk + addBackV * (d - shrunk);
                }
                if (gain != 0f)
                {
                    var x = d1 / knee;
                    d1 *= one + gainV / (one + x * x);
                }
                Store(Load(total, i) + d1, total, i);
            }
        }
        else if (width == SimdWidth.V128)
        {
            var tv = Vector128.Create(t);
            var addBackV = Vector128.Create(addBack);
            var gainV = Vector128.Create(gain);
            var one = Vector128.Create(1f);
            var knee = Vector128.Create(TextureKnee);
            for (; i + Lanes128 <= n; i += Lanes128)
            {
                var d = Load128(current, i) - Load128(next, i);
                var d1 = d;
                if (denoise)
                {
                    var shrunk = SoftThreshold(d, tv);
                    d1 = shrunk + addBackV * (d - shrunk);
                }
                if (gain != 0f)
                {
                    var x = d1 / knee;
                    d1 *= one + gainV / (one + x * x);
                }
                Store(Load128(total, i) + d1, total, i);
            }
        }
        for (; i < n; i++)
        {
            float d = current[i] - next[i];
            float d1 = d;
            if (denoise)
            {
                float m = MathF.Abs(d) - t;
                float shrunk = m > 0f ? MathF.CopySign(m, d) : 0f;
                d1 = shrunk + addBack * (d - shrunk);
            }
            if (gain != 0f)
            {
                float x = d1 / TextureKnee;
                d1 *= 1f + gain / (1f + x * x);
            }
            total[i] += d1;
        }
    }

    private static void AddInto(float[] result, float[] total, float[] current, int n, SimdWidth width)
    {
        int i = 0;
        if (width == SimdWidth.V256)
        {
            for (; i + Lanes <= n; i += Lanes)
                Store(Load(total, i) + Load(current, i), result, i);
        }
        else if (width == SimdWidth.V128)
        {
            for (; i + Lanes128 <= n; i += Lanes128)
                Store(Load128(total, i) + Load128(current, i), result, i);
        }
        for (; i < n; i++)
            result[i] = total[i] + current[i];
    }

    // MathF.CopySign(m, d) where |d| - t > 0, and +0 elsewhere. Abs and CopySign are sign-bit operations,
    // so the vector form clears and copies that bit rather than comparing.
    private static Vector256<float> SoftThreshold(Vector256<float> d, Vector256<float> t)
    {
        var sign = Vector256.Create(-0f);
        var m = Vector256.AndNot(d, sign) - t;
        return Vector256.ConditionalSelect(
            Vector256.GreaterThan(m, Vector256<float>.Zero),
            Vector256.AndNot(m, sign) | (d & sign),
            Vector256<float>.Zero
        );
    }

    private static Vector128<float> SoftThreshold(Vector128<float> d, Vector128<float> t)
    {
        var sign = Vector128.Create(-0f);
        var m = Vector128.AndNot(d, sign) - t;
        return Vector128.ConditionalSelect(
            Vector128.GreaterThan(m, Vector128<float>.Zero),
            Vector128.AndNot(m, sign) | (d & sign),
            Vector128<float>.Zero
        );
    }

    private const int Lanes = 8;
    private const int Lanes128 = 4;

    private static Vector256<float> Load(float[] a, int index) => Vector256.Create(new ReadOnlySpan<float>(a, index, Lanes));

    private static void Store(Vector256<float> v, float[] a, int index) => v.CopyTo(new Span<float>(a, index, Lanes));

    private static Vector128<float> Load128(float[] a, int index) =>
        Vector128.Create(new ReadOnlySpan<float>(a, index, Lanes128));

    private static void Store(Vector128<float> v, float[] a, int index) => v.CopyTo(new Span<float>(a, index, Lanes128));
}
