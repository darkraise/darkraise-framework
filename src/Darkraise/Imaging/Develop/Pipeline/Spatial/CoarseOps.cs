using System.Runtime.Intrinsics;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Develop;

/// <summary>Dehaze per pixel (spec §3.5): the dark-channel prior's transmission, rebuilt from the coarse
/// coefficients with this pixel's own guide, in linear light.</summary>
internal static class DehazeOp
{
    internal const float MinTransmission = 0.1f;

    internal static float Guide(float r, float g, float b) => SrgbTransfer.Encode(WorkingLuma.Of(r, g, b));

    internal static float Omega(float dehaze) => 0.95f * MathF.Abs(dehaze) / 100f;

    internal static void Apply(
        ref float r,
        ref float g,
        ref float b,
        float a,
        float b0,
        (float R, float G, float B) haze,
        bool positive
    )
    {
        float t = Math.Clamp(a * Guide(r, g, b) + b0, 0f, 1f);
        if (positive)
        {
            float d = 1f / ColorRows.MaxScalar(t, MinTransmission);
            r = (r - haze.R) * d + haze.R;
            g = (g - haze.G) * d + haze.G;
            b = (b - haze.B) * d + haze.B;
        }
        else
        {
            r = r * t + haze.R * (1f - t);
            g = g * t + haze.G * (1f - t);
            b = b * t + haze.B * (1f - t);
        }
        r = ColorRows.MaxScalar(0f, r);
        g = ColorRows.MaxScalar(0f, g);
        b = ColorRows.MaxScalar(0f, b);
    }

    /// <summary><see cref="Apply"/> for <paramref name="count"/> pixels from <paramref name="start"/>, with
    /// <c>a[k]</c> and <c>b0[k]</c> belonging to pixel <c>start + k</c>.</summary>
    internal static void ApplyRow(
        float[] r,
        float[] g,
        float[] b,
        int start,
        int count,
        float[] a,
        float[] b0,
        (float R, float G, float B) haze,
        bool positive,
        SimdWidth width
    )
    {
        int k = 0;
        if (width == SimdWidth.V256)
        {
            var wr = Vector256.Create(WorkingLuma.R);
            var wg = Vector256.Create(WorkingLuma.G);
            var wb = Vector256.Create(WorkingLuma.B);
            var zero = Vector256<float>.Zero;
            var one = Vector256.Create(1f);
            var floor = Vector256.Create(MinTransmission);
            var hr = Vector256.Create(haze.R);
            var hg = Vector256.Create(haze.G);
            var hb = Vector256.Create(haze.B);
            for (; k + ColorRows.Lanes <= count; k += ColorRows.Lanes)
            {
                int i = start + k;
                var pr = ColorRows.Load(r, i);
                var pg = ColorRows.Load(g, i);
                var pb = ColorRows.Load(b, i);
                var guide = ColorRows.Encode(wr * pr + wg * pg + wb * pb);
                var t = ColorRows.Clamp(ColorRows.Load(a, k) * guide + ColorRows.Load(b0, k), zero, one);
                if (positive)
                {
                    var d = one / ColorRows.Max(t, floor);
                    pr = (pr - hr) * d + hr;
                    pg = (pg - hg) * d + hg;
                    pb = (pb - hb) * d + hb;
                }
                else
                {
                    var inverse = one - t;
                    pr = pr * t + hr * inverse;
                    pg = pg * t + hg * inverse;
                    pb = pb * t + hb * inverse;
                }
                ColorRows.Store(ColorRows.Max(zero, pr), r, i);
                ColorRows.Store(ColorRows.Max(zero, pg), g, i);
                ColorRows.Store(ColorRows.Max(zero, pb), b, i);
            }
        }
        else if (width == SimdWidth.V128)
        {
            var wr = Vector128.Create(WorkingLuma.R);
            var wg = Vector128.Create(WorkingLuma.G);
            var wb = Vector128.Create(WorkingLuma.B);
            var zero = Vector128<float>.Zero;
            var one = Vector128.Create(1f);
            var floor = Vector128.Create(MinTransmission);
            var hr = Vector128.Create(haze.R);
            var hg = Vector128.Create(haze.G);
            var hb = Vector128.Create(haze.B);
            for (; k + ColorRows.Lanes128 <= count; k += ColorRows.Lanes128)
            {
                int i = start + k;
                var pr = ColorRows.Load128(r, i);
                var pg = ColorRows.Load128(g, i);
                var pb = ColorRows.Load128(b, i);
                var guide = ColorRows.Encode(wr * pr + wg * pg + wb * pb);
                var t = ColorRows.Clamp(ColorRows.Load128(a, k) * guide + ColorRows.Load128(b0, k), zero, one);
                if (positive)
                {
                    var d = one / ColorRows.Max(t, floor);
                    pr = (pr - hr) * d + hr;
                    pg = (pg - hg) * d + hg;
                    pb = (pb - hb) * d + hb;
                }
                else
                {
                    var inverse = one - t;
                    pr = pr * t + hr * inverse;
                    pg = pg * t + hg * inverse;
                    pb = pb * t + hb * inverse;
                }
                ColorRows.Store(ColorRows.Max(zero, pr), r, i);
                ColorRows.Store(ColorRows.Max(zero, pg), g, i);
                ColorRows.Store(ColorRows.Max(zero, pb), b, i);
            }
        }
        for (; k < count; k++)
            Apply(ref r[start + k], ref g[start + k], ref b[start + k], a[k], b0[k], haze, positive);
    }
}

/// <summary>Clarity per pixel (spec §3.6): local contrast on log₂ luminance against the coarse
/// self-guided base, weighted toward the midtones, applied as a ratio so hue is kept.</summary>
internal static class ClarityOp
{
    private const float LogFloor = 1f / 65536f;

    internal static float Log(float r, float g, float b) =>
        MathF.Log2(ColorRows.MaxScalar(0f, WorkingLuma.Of(r, g, b)) + LogFloor);

    internal static float Gain(float clarity) => clarity >= 0f ? 0.6f * clarity / 100f : 0.9f * clarity / 100f;

    internal static void Apply(ref float r, ref float g, ref float b, float a, float b0, float gain)
    {
        float luminance = ColorRows.MaxScalar(0f, WorkingLuma.Of(r, g, b));
        float l = MathF.Log2(luminance + LogFloor);
        float detail = l - (a * l + b0);
        float e = Math.Clamp(SrgbTransfer.Encode(luminance), 0f, 1f);
        float m = 2f * e - 1f;
        float weight = 0.25f + 0.75f * (1f - m * m);
        float ratio = Math.Clamp(MathF.Pow(2f, gain * weight * detail), 1f / 16f, 16f);
        r *= ratio;
        g *= ratio;
        b *= ratio;
    }
}
