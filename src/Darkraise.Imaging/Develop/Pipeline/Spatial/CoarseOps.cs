using Darkraise.Imaging.Color;

namespace Darkraise.Imaging.Develop;

/// <summary>Dehaze per pixel (spec §3.5): the dark-channel prior's transmission, rebuilt from the coarse
/// coefficients with this pixel's own guide, in linear light.</summary>
internal static class DehazeOp
{
    internal const float MinTransmission = 0.1f;

    internal static float Guide(float r, float g, float b) =>
        SrgbTransfer.Encode(WorkingLuma.Of(r, g, b));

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
            float d = 1f / Math.Max(t, MinTransmission);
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
        r = Math.Max(0f, r);
        g = Math.Max(0f, g);
        b = Math.Max(0f, b);
    }
}

/// <summary>Clarity per pixel (spec §3.6): local contrast on log₂ luminance against the coarse
/// self-guided base, weighted toward the midtones, applied as a ratio so hue is kept.</summary>
internal static class ClarityOp
{
    private const float LogFloor = 1f / 65536f;

    internal static float Log(float r, float g, float b) =>
        MathF.Log2(Math.Max(0f, WorkingLuma.Of(r, g, b)) + LogFloor);

    internal static float Gain(float clarity) =>
        clarity >= 0f ? 0.6f * clarity / 100f : 0.9f * clarity / 100f;

    internal static void Apply(ref float r, ref float g, ref float b, float a, float b0, float gain)
    {
        float luminance = Math.Max(0f, WorkingLuma.Of(r, g, b));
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
