using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Models.Comparing;

/// <summary>Whole numbers and plain areas, drawn into a <see cref="PixelFormat.Rgba8"/> picture; what lies beside it is left out.</summary>
[Experimental("DRMODEL001")]
internal static class PictureDigits
{
    /// <summary>The height of a digit at a scale of 1.</summary>
    public const int Height = 5;
    private const int Width = 3;

    /// <summary>The colour the numbers are drawn in.</summary>
    public static readonly (byte R, byte G, byte B) Ink = (0, 0, 0);

    // Three pixels a line from the top, the leftmost the highest bit: the digits 0 to 9, then the minus sign.
    private static readonly byte[] Glyphs =
    [
        .. (ReadOnlySpan<byte>)[7, 5, 5, 5, 7, 2, 6, 2, 2, 7, 7, 1, 7, 4, 7, 7, 1, 7, 1, 7, 5, 5, 7, 1, 1],
        .. (ReadOnlySpan<byte>)[7, 4, 7, 1, 7, 7, 4, 7, 5, 7, 7, 1, 2, 2, 2, 7, 5, 7, 5, 7, 7, 5, 7, 1, 7],
        .. (ReadOnlySpan<byte>)[0, 0, 7, 0, 0],
    ];

    /// <summary>How wide a number is.</summary>
    public static int LengthOf(int number, int scale) =>
        ((number.ToString(CultureInfo.InvariantCulture).Length * (Width + 1)) - 1) * scale;

    /// <summary>Draws a number, each dot of a digit as a square of <paramref name="scale"/> pixels.</summary>
    public static void Write(PixelBuffer drawing, int number, int left, int top, int scale)
    {
        foreach (char sign in number.ToString(CultureInfo.InvariantCulture))
        {
            int glyph = (sign == '-' ? 10 : sign - '0') * Height;
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if ((Glyphs[glyph + y] >> (Width - 1 - x) & 1) != 0)
                    Fill(drawing, left + (x * scale), top + (y * scale), scale, scale, Ink);
            left += (Width + 1) * scale;
        }
    }

    /// <summary>Fills an area with one colour.</summary>
    public static void Fill(PixelBuffer drawing, int left, int top, int width, int height, (byte R, byte G, byte B) colour)
    {
        for (int y = Math.Max(0, top); y < Math.Min(drawing.Height, top + height); y++)
        {
            Span<byte> row = drawing.GetRow(0, y);
            for (int x = Math.Max(0, left); x < Math.Min(drawing.Width, left + width); x++)
                Set(row[(x * 4)..], colour);
        }
    }

    /// <summary>Gives one pixel a colour.</summary>
    public static void Set(Span<byte> pixel, (byte R, byte G, byte B) colour)
    {
        pixel[0] = colour.R;
        pixel[1] = colour.G;
        pixel[2] = colour.B;
        pixel[3] = 255;
    }
}
