namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// Lightweight color type for GDI/GDI+ rendering. No System.Drawing dependency.
/// </summary>
public readonly record struct Color(byte R, byte G, byte B, byte A = 255)
{
    public static Color FromArgb(int a, int r, int g, int b) => new((byte)r, (byte)g, (byte)b, (byte)a);
    public static Color FromArgb(int r, int g, int b) => new((byte)r, (byte)g, (byte)b);
    public static Color FromArgb(int argb) => new(
        (byte)((argb >> 16) & 0xFF),
        (byte)((argb >> 8) & 0xFF),
        (byte)(argb & 0xFF),
        (byte)((argb >> 24) & 0xFF));

    public static Color Transparent => new(0, 0, 0, 0);
    public static Color White => new(255, 255, 255);
    public static Color Black => new(0, 0, 0);

    /// <summary>Win32 COLORREF format (0x00BBGGRR)</summary>
    public int ToColorRef() => R | (G << 8) | (B << 16);

    /// <summary>GDI+ ARGB format (0xAARRGGBB)</summary>
    public int ToArgb() => (A << 24) | (R << 16) | (G << 8) | B;

    /// <summary>Return a copy with the specified alpha value.</summary>
    public Color WithAlpha(byte alpha) => new(R, G, B, alpha);

    /// <summary>Linearly interpolate between two colors. t is clamped to [0, 1].</summary>
    public static Color Lerp(Color from, Color to, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new(
            (byte)(from.R + (to.R - from.R) * t),
            (byte)(from.G + (to.G - from.G) * t),
            (byte)(from.B + (to.B - from.B) * t),
            (byte)(from.A + (to.A - from.A) * t));
    }
}
