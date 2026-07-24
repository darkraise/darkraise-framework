namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// HSV / RGB / hex colour conversions for <see cref="ColorPicker"/>. Ports the web template's
/// <c>colorMath.ts</c> so the picker's saturation/value square and hue strip behave identically.
/// Hue is in degrees [0, 360); saturation and value are percentages [0, 100].
/// </summary>
public readonly record struct Hsv(double H, double S, double V);

/// <summary>HSV / hex helpers. <see cref="Graphics.Color"/> already carries RGBA bytes.</summary>
public static class ColorMath
{
    /// <summary>
    /// Parse and canonicalise a hex string to lowercase <c>#rrggbb</c>. Accepts an optional leading
    /// <c>#</c> and 3/4/6/8-digit forms (4/8 carry alpha, which is dropped — the picker is opaque).
    /// Returns <c>null</c> for anything else.
    /// </summary>
    public static string? NormalizeHex(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var span = input.Trim().AsSpan();
        if (span.Length > 0 && span[0] == '#')
            span = span[1..];

        if (span.Length is not (3 or 4 or 6 or 8))
            return null;
        foreach (var c in span)
            if (!Uri.IsHexDigit(c))
                return null;

        // Expand shorthand (#rgb / #rgba → #rrggbb(aa)); keep only the rgb portion.
        Span<char> rgb = stackalloc char[6];
        if (span.Length is 3 or 4)
            for (int i = 0; i < 3; i++)
            {
                rgb[i * 2] = char.ToLowerInvariant(span[i]);
                rgb[i * 2 + 1] = char.ToLowerInvariant(span[i]);
            }
        else
            for (int i = 0; i < 6; i++)
                rgb[i] = char.ToLowerInvariant(span[i]);

        return $"#{new string(rgb)}";
    }

    /// <summary>Parse a hex string to a <see cref="Color"/> (opaque), or <c>null</c> if invalid.</summary>
    public static Color? HexToColor(string? input)
    {
        var hex = NormalizeHex(input);
        if (hex is null)
            return null;
        int r = int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        int g = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        int b = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Color((byte)r, (byte)g, (byte)b);
    }

    /// <summary>
    /// Parse and canonicalise a hex string to lowercase <c>#rrggbbaa</c>, PRESERVING the alpha channel.
    /// Accepts an optional leading <c>#</c> and 3/4/6/8-digit forms; 3/6-digit inputs are treated as fully
    /// opaque (<c>aa</c> = <c>ff</c>), 4/8-digit inputs carry their alpha. Returns <c>null</c> for anything
    /// else. This is the alpha-aware sibling of <see cref="NormalizeHex"/>, used when the picker's
    /// <c>ShowAlpha</c> is on and hex is the 8-digit CSS <c>#RRGGBBAA</c> form.
    /// </summary>
    public static string? NormalizeHexRgba(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var span = input.Trim().AsSpan();
        if (span.Length > 0 && span[0] == '#')
            span = span[1..];

        if (span.Length is not (3 or 4 or 6 or 8))
            return null;
        foreach (var c in span)
            if (!Uri.IsHexDigit(c))
                return null;

        // Default alpha to opaque; 3/6-digit inputs leave the trailing 'ff' untouched.
        Span<char> rgba = stackalloc char[8];
        rgba.Fill('f');
        if (span.Length is 3 or 4)
            for (int i = 0; i < span.Length; i++)
            {
                rgba[i * 2] = char.ToLowerInvariant(span[i]);
                rgba[i * 2 + 1] = char.ToLowerInvariant(span[i]);
            }
        else
            for (int i = 0; i < span.Length; i++)
                rgba[i] = char.ToLowerInvariant(span[i]);

        return $"#{new string(rgba)}";
    }

    /// <summary>Parse a hex string to a <see cref="Color"/> PRESERVING alpha (3/6-digit → opaque), or <c>null</c>.</summary>
    public static Color? HexToColorRgba(string? input)
    {
        var hex = NormalizeHexRgba(input);
        if (hex is null)
            return null;
        int r = int.Parse(hex.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        int g = int.Parse(hex.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        int b = int.Parse(hex.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        int a = int.Parse(hex.AsSpan(7, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new Color((byte)r, (byte)g, (byte)b, (byte)a);
    }

    /// <summary>Format a colour as lowercase <c>#rrggbb</c> (alpha dropped).</summary>
    public static string ToHex(Color color) => $"#{color.R:x2}{color.G:x2}{color.B:x2}";

    /// <summary>Format a colour as lowercase 8-digit CSS <c>#rrggbbaa</c> (alpha last).</summary>
    public static string ToHexRgba(Color color) => $"#{color.R:x2}{color.G:x2}{color.B:x2}{color.A:x2}";

    /// <summary>Convert RGB to HSV (H 0-360, S/V 0-100).</summary>
    public static Hsv RgbToHsv(Color color)
    {
        double r = color.R / 255.0;
        double g = color.G / 255.0;
        double b = color.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;

        double h = 0;
        if (delta != 0)
        {
            if (max == r)
                h = ((g - b) / delta) % 6;
            else if (max == g)
                h = (b - r) / delta + 2;
            else
                h = (r - g) / delta + 4;
            h *= 60;
            if (h < 0)
                h += 360;
        }
        double s = max == 0 ? 0 : (delta / max) * 100;
        double v = max * 100;
        return new Hsv(h, s, v);
    }

    /// <summary>Convert HSV to an opaque <see cref="Color"/>.</summary>
    public static Color HsvToRgb(Hsv hsv)
    {
        double h = ((hsv.H % 360) + 360) % 360;
        double s = Math.Clamp(hsv.S, 0, 100) / 100.0;
        double v = Math.Clamp(hsv.V, 0, 100) / 100.0;
        double c = v * s;
        double x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        double m = v - c;
        double rp = 0,
            gp = 0,
            bp = 0;
        if (h < 60)
        {
            rp = c;
            gp = x;
        }
        else if (h < 120)
        {
            rp = x;
            gp = c;
        }
        else if (h < 180)
        {
            gp = c;
            bp = x;
        }
        else if (h < 240)
        {
            gp = x;
            bp = c;
        }
        else if (h < 300)
        {
            rp = x;
            bp = c;
        }
        else
        {
            rp = c;
            bp = x;
        }
        return new Color(ToByte((rp + m) * 255), ToByte((gp + m) * 255), ToByte((bp + m) * 255));
    }

    /// <summary>Colour at full saturation/value for a hue — the SV-square background and hue-pointer fill.</summary>
    public static Color HueColor(double hue) => HsvToRgb(new Hsv(hue, 100, 100));

    // Round half-up to match JavaScript's Math.round (the web colorMath.ts), not .NET's
    // default banker's rounding. Channel inputs are always >= 0, so AwayFromZero == round-half-up.
    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);
}
