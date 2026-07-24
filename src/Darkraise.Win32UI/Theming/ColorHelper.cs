namespace Darkraise.Win32UI.Theming;

using Darkraise.Win32UI.Graphics;

public static class ColorHelper
{
    /// <summary>Convert RGB to HSL (H: 0-360, S: 0-1, L: 0-1)</summary>
    public static (float H, float S, float L) ToHsl(Color color)
    {
        float r = color.R / 255f;
        float g = color.G / 255f;
        float b = color.B / 255f;

        float max = Math.Max(r, Math.Max(g, b));
        float min = Math.Min(r, Math.Min(g, b));
        float delta = max - min;

        float l = (max + min) / 2f;
        float h = 0f;
        float s = 0f;

        if (delta > 0f)
        {
            s = l > 0.5f ? delta / (2f - max - min) : delta / (max + min);

            if (max == r)
                h = ((g - b) / delta) + (g < b ? 6f : 0f);
            else if (max == g)
                h = ((b - r) / delta) + 2f;
            else
                h = ((r - g) / delta) + 4f;

            h *= 60f;
        }

        return (h, s, l);
    }

    /// <summary>Convert HSL back to RGB</summary>
    public static Color FromHsl(float h, float s, float l, byte alpha = 255)
    {
        if (s == 0f)
        {
            byte v = (byte)Math.Clamp(l * 255f + 0.5f, 0f, 255f);
            return new Color(v, v, v, alpha);
        }

        float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
        float p = 2f * l - q;
        float hNorm = h / 360f;

        byte r = ToByte(HueToRgb(p, q, hNorm + 1f / 3f));
        byte g = ToByte(HueToRgb(p, q, hNorm));
        byte b = ToByte(HueToRgb(p, q, hNorm - 1f / 3f));

        return new Color(r, g, b, alpha);
    }

    /// <summary>Shift lightness by delta (positive = lighter, negative = darker)</summary>
    public static Color ShiftLightness(Color color, float delta)
    {
        var (h, s, l) = ToHsl(color);
        l = Math.Clamp(l + delta, 0f, 1f);
        return FromHsl(h, s, l, color.A);
    }

    /// <summary>WCAG 2.1 relative luminance (0-1)</summary>
    public static double GetLuminance(Color color)
    {
        double r = LinearizeChannel(color.R / 255.0);
        double g = LinearizeChannel(color.G / 255.0);
        double b = LinearizeChannel(color.B / 255.0);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    // Above this background luminance, white barely clears the 2:1 floor yet still reads as
    // washed-out near-white text (Amber-500 at 0.442 scores only 2.04:1). Deny white here and
    // fall through to the max-contrast pick so such bright fills take dark text instead.
    private const double LightForegroundLuminanceCeiling = 0.42;

    /// <summary>
    /// Auto-compute foreground for readability on the given background: white whenever it
    /// clears WCAG's 2:1 floor AND the background isn't so luminous that white reads as washed
    /// out, otherwise whichever candidate contrasts more. Pure ratio maximization is
    /// deliberately avoided — at mid luminance (Blue/Red/Violet 500) dark text edges out white
    /// numerically while every design convention uses white.
    /// </summary>
    public static Color GetContrastForeground(Color background)
    {
        var dark = new Color(10, 10, 10);
        var light = new Color(250, 250, 250);
        var backgroundLuminance = GetLuminance(background);
        var lightRatio = GetContrastRatio(backgroundLuminance, GetLuminance(light));
        if (lightRatio >= 2.0 && backgroundLuminance < LightForegroundLuminanceCeiling)
            return light;
        var darkRatio = GetContrastRatio(backgroundLuminance, GetLuminance(dark));
        return darkRatio >= lightRatio ? dark : light;
    }

    /// <summary>WCAG 2.1 contrast ratio (1..21) between two relative luminances. Promoted to
    /// <c>internal</c> (design-system.md §10) so tests can verify the palette clears the documented
    /// contrast floors directly, rather than re-deriving the formula.</summary>
    internal static double GetContrastRatio(double luminance1, double luminance2)
    {
        var lighter = Math.Max(luminance1, luminance2);
        var darker = Math.Min(luminance1, luminance2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>
    /// Walks <paramref name="color"/>'s HSL lightness toward whichever pole (black or white) raises
    /// contrast against <paramref name="background"/>, in fixed steps, until the pair clears
    /// <paramref name="minRatio"/> — or the walk bottoms/tops out at the pole, which is returned as the
    /// best achievable answer. Returns <paramref name="color"/> unchanged when it already clears the
    /// floor. Keeps the caller's hue/saturation (unlike <see cref="GetContrastForeground"/>, which
    /// picks flat black or white outright) — for a semantic accent that must stay legible against a
    /// surface its own <c>ColorSet</c> (Base/Hover/Pressed/Foreground) was never tuned against, e.g. an
    /// accent stroke/glyph painted on a neutral surface rather than on the accent's own solid fill.
    /// </summary>
    public static Color EnsureContrast(Color color, Color background, double minRatio)
    {
        double backgroundLuminance = GetLuminance(background);
        if (GetContrastRatio(GetLuminance(color), backgroundLuminance) >= minRatio)
            return color;

        var (h, s, l) = ToHsl(color);
        // Picking the walk direction by "background lighter/darker than mid-grey" is wrong: the
        // crossover between the two poles' ACHIEVABLE ceilings sits at luminance ~0.179, not 0.5 —
        // e.g. a background at luminance 0.34 has a white-pole ceiling of only ~2.69:1 but a
        // black-pole ceiling of ~7.8:1, so walking toward white there can never clear a 3:1 floor even
        // though 0.34 < 0.5. Compare the two poles' actual best-case ratios instead and walk toward
        // whichever is higher (ties keep the previous darken-first behaviour).
        double blackCeiling = (backgroundLuminance + 0.05) / 0.05; // contrast at candidate luminance 0
        double whiteCeiling = 1.05 / (backgroundLuminance + 0.05); // contrast at candidate luminance 1
        float direction = blackCeiling >= whiteCeiling ? -1f : 1f;
        const float step = 0.01f;

        float candidateL = l;
        for (candidateL += direction * step; candidateL is >= 0f and <= 1f; candidateL += direction * step)
        {
            var candidate = FromHsl(h, s, candidateL, color.A);
            if (GetContrastRatio(GetLuminance(candidate), backgroundLuminance) >= minRatio)
                return candidate;
        }

        // The floor was never cleared before the walk ran off the [0,1] range — return the pole itself
        // (black or white at this hue/saturation), the best any lightness of this color can achieve.
        return FromHsl(h, s, direction < 0f ? 0f : 1f, color.A);
    }

    private static float HueToRgb(float p, float q, float t)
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

    private static double LinearizeChannel(double channel) =>
        channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4);

    private static byte ToByte(float value) => (byte)Math.Clamp(value * 255f + 0.5f, 0f, 255f);
}
