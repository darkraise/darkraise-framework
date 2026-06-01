using System.Windows.Media;

namespace Darkraise.WpfEx.Theming;

/// <summary>
/// Color manipulation utilities for theme generation.
/// </summary>
internal static class ColorHelper
{
    /// <summary>
    /// Converts an RGB color to HSL (Hue 0-360, Saturation 0-1, Lightness 0-1).
    /// </summary>
    public static (double H, double S, double L) RgbToHsl(Color color)
    {
        double r = color.R / 255.0;
        double g = color.G / 255.0;
        double b = color.B / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double l = (max + min) / 2.0;
        double h = 0;
        double s = 0;

        if (delta > 0)
        {
            s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);

            if (max == r)
                h = ((g - b) / delta + (g < b ? 6 : 0)) * 60;
            else if (max == g)
                h = ((b - r) / delta + 2) * 60;
            else
                h = ((r - g) / delta + 4) * 60;
        }

        return (h, s, l);
    }

    /// <summary>
    /// Converts HSL values to an RGB Color.
    /// </summary>
    public static Color HslToRgb(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360;

        if (s <= 0)
        {
            var v = (byte)Math.Round(l * 255);
            return Color.FromRgb(v, v, v);
        }

        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = l - c / 2;

        double r,
            g,
            b;
        if (h < 60)
        {
            r = c;
            g = x;
            b = 0;
        }
        else if (h < 120)
        {
            r = x;
            g = c;
            b = 0;
        }
        else if (h < 180)
        {
            r = 0;
            g = c;
            b = x;
        }
        else if (h < 240)
        {
            r = 0;
            g = x;
            b = c;
        }
        else if (h < 300)
        {
            r = x;
            g = 0;
            b = c;
        }
        else
        {
            r = c;
            g = 0;
            b = x;
        }

        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>
    /// Computes the WCAG 2.1 relative luminance of a color.
    /// </summary>
    public static double RelativeLuminance(Color color)
    {
        double r = Linearize(color.R / 255.0);
        double g = Linearize(color.G / 255.0);
        double b = Linearize(color.B / 255.0);
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    /// <summary>
    /// Returns white or a dark color for text on the given background.
    /// Uses a perceptual threshold tuned to match Tailwind CSS conventions:
    /// white text on most saturated accent colors (Red–Purple 500),
    /// dark text only on genuinely bright backgrounds (Yellow, Lime).
    /// </summary>
    public static Color ContrastForeground(Color background)
    {
        // The mathematical equal-contrast crossover (~0.179) is too low —
        // the human eye handles white-on-dark better than dark-on-light at
        // the same contrast ratio. A threshold of 0.40 aligns with Tailwind
        // practice and gives white text on most saturated 500-shade accent
        // colors, switching to dark only for genuinely bright colors like
        // Yellow and Lime.
        const double threshold = 0.40;
        double lum = RelativeLuminance(background);
        return lum < threshold ? Colors.White : Color.FromRgb(0x1B, 0x1B, 0x1F);
    }

    /// <summary>
    /// Increases the lightness of a color by the specified amount (0-1).
    /// </summary>
    public static Color Lighten(Color color, double amount)
    {
        var (h, s, l) = RgbToHsl(color);
        l = Math.Min(1.0, l + amount);
        return HslToRgb(h, s, l);
    }

    /// <summary>
    /// Decreases the lightness of a color by the specified amount (0-1).
    /// </summary>
    public static Color Darken(Color color, double amount)
    {
        var (h, s, l) = RgbToHsl(color);
        l = Math.Max(0.0, l - amount);
        return HslToRgb(h, s, l);
    }

    /// <summary>
    /// Returns the color with the specified alpha value.
    /// </summary>
    public static Color WithAlpha(Color color, byte alpha)
    {
        return Color.FromArgb(alpha, color.R, color.G, color.B);
    }

    private static double Linearize(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
}
