namespace Darkraise.Automation.Screen;

/// <summary>
/// Represents an RGB pixel color without System.Drawing dependency.
/// Stored as four byte components: R, G, B, and A (alpha).
/// </summary>
public readonly record struct PixelColor(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>Creates a PixelColor from a packed ARGB integer (0xAARRGGBB).</summary>
    public static PixelColor FromArgb(int argb)
        => new((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));

    /// <summary>Creates an opaque PixelColor from three RGB components.</summary>
    public static PixelColor FromRgb(byte r, byte g, byte b) => new(r, g, b);

    /// <summary>Returns the color packed as 0xAARRGGBB.</summary>
    public int ToArgb() => (A << 24) | (R << 16) | (G << 8) | B;

    /// <summary>Returns the color packed as 0x00RRGGBB (alpha ignored).</summary>
    public int ToRgb() => (R << 16) | (G << 8) | B;

    /// <summary>
    /// Returns true if this color is within the specified per-channel tolerance of <paramref name="other"/>.
    /// A tolerance of 0 requires an exact match.
    /// </summary>
    public bool Matches(PixelColor other, int tolerance = 0)
        => Math.Abs(R - other.R) <= tolerance
        && Math.Abs(G - other.G) <= tolerance
        && Math.Abs(B - other.B) <= tolerance;

    // Named colors (common subset)
    public static readonly PixelColor Black = new(0, 0, 0);
    public static readonly PixelColor White = new(255, 255, 255);
    public static readonly PixelColor Red = new(255, 0, 0);
    public static readonly PixelColor Green = new(0, 255, 0);
    public static readonly PixelColor Blue = new(0, 0, 255);
    public static readonly PixelColor Transparent = new(0, 0, 0, 0);

    /// <summary>
    /// Returns a hex string representation: #RRGGBB for opaque colors,
    /// #AARRGGBB when alpha is not fully opaque.
    /// </summary>
    public override string ToString()
        => A == 255 ? $"#{R:X2}{G:X2}{B:X2}" : $"#{A:X2}{R:X2}{G:X2}{B:X2}";
}
