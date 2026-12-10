namespace Darkraise.Imaging.Color;

/// <summary>Conversions between RGB and HSL, and Rec. 601 luma, on values in 0..1.</summary>
public static class HslMath
{
    /// <summary>Converts RGB to hue in degrees (0 up to 360), saturation and lightness in 0..1.</summary>
    /// <param name="r">Red.</param>
    /// <param name="g">Green.</param>
    /// <param name="b">Blue.</param>
    /// <param name="h">The hue in degrees; 0 for a gray.</param>
    /// <param name="s">The saturation; 0 for a gray.</param>
    /// <param name="l">The lightness.</param>
    public static void RgbToHsl(float r, float g, float b, out float h, out float s, out float l)
    {
        float mx = System.Math.Max(r, System.Math.Max(g, b)),
            mn = System.Math.Min(r, System.Math.Min(g, b));
        l = (mx + mn) * 0.5f;
        float d = mx - mn;
        if (d < 1e-6f)
        {
            h = 0f;
            s = 0f;
            return;
        }
        s = l > 0.5f ? d / (2f - mx - mn) : d / (mx + mn);
        h =
            mx == r ? (g - b) / d + (g < b ? 6f : 0f)
            : mx == g ? (b - r) / d + 2f
            : (r - g) / d + 4f;
        h *= 60f;
    }

    /// <summary>Converts hue in degrees, saturation and lightness in 0..1 to RGB.</summary>
    /// <param name="h">The hue in degrees.</param>
    /// <param name="s">The saturation.</param>
    /// <param name="l">The lightness.</param>
    /// <param name="r">Red.</param>
    /// <param name="g">Green.</param>
    /// <param name="b">Blue.</param>
    public static void HslToRgb(float h, float s, float l, out float r, out float g, out float b)
    {
        if (s < 1e-6f)
        {
            r = g = b = l;
            return;
        }
        float q = l < 0.5f ? l * (1f + s) : l + s - l * s,
            p = 2f * l - q;
        float H = h / 360f;
        r = Hue(p, q, H + 1f / 3f);
        g = Hue(p, q, H);
        b = Hue(p, q, H - 1f / 3f);
    }

    private static float Hue(float p, float q, float t)
    {
        if (t < 0f)
            t += 1f;
        if (t > 1f)
            t -= 1f;
        if (t < 1f / 6f)
            return p + (q - p) * 6f * t;
        if (t < 1f / 2f)
            return q;
        if (t < 2f / 3f)
            return p + (q - p) * (2f / 3f - t) * 6f;
        return p;
    }

    /// <summary>The Rec. 601 luma of an RGB value: 0.299 R + 0.587 G + 0.114 B.</summary>
    /// <param name="r">Red.</param>
    /// <param name="g">Green.</param>
    /// <param name="b">Blue.</param>
    public static float Luma601(float r, float g, float b) => 0.299f * r + 0.587f * g + 0.114f * b;
}
