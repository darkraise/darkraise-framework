namespace Darkraise.Imaging.Color;

/// <summary>The sRGB transfer function (IEC 61966-2-1) on values in 0..1.</summary>
public static class Srgb
{
    /// <summary>Converts an sRGB-encoded value to linear light.</summary>
    /// <param name="e">The encoded value.</param>
    public static float Decode(float e) => e <= 0.04045f ? e / 12.92f : System.MathF.Pow((e + 0.055f) / 1.055f, 2.4f);

    /// <summary>Converts a linear-light value to its sRGB encoding.</summary>
    /// <param name="l">The linear value.</param>
    public static float Encode(float l) => l <= 0.0031308f ? l * 12.92f : 1.055f * System.MathF.Pow(l, 1f / 2.4f) - 0.055f;
}
