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
}
