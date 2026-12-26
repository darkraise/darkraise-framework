using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Models.Comparing;

/// <summary>
/// An enlarged piece of a reference picture to read measures off: above it the picture's columns, at its sides the rows,
/// as polygons of a view want them, and below it the dots from the figure's middle, as in <see cref="PictureSpan"/>.
/// </summary>
/// <remarks>What does not belong to the figure is tinted pink, what a comparison leaves out yellow.</remarks>
[Experimental("DRMODEL001")]
public static class PictureZoom
{
    private const int UsualSide = 1200;
    private const long MostPixels = 100_000_000;
    private const int FontScale = 2;
    private const int GlyphWidth = 3;
    private const int GlyphHeight = 5;
    private const int Advance = (GlyphWidth + 1) * FontScale;
    private const int Tick = 6;
    private const int BesideRows = 64;
    private const int BesideColumns = 30;
    private static readonly (byte R, byte G, byte B) Ground = (255, 255, 255);
    private static readonly (byte R, byte G, byte B) Ink = (0, 0, 0);

    // Three pixels a line from the top, the leftmost the highest bit: the digits 0 to 9, then the minus sign.
    private static readonly byte[] Glyphs =
    [
        .. (ReadOnlySpan<byte>)[7, 5, 5, 5, 7, 2, 6, 2, 2, 7, 7, 1, 7, 4, 7, 7, 1, 7, 1, 7, 5, 5, 7, 1, 1],
        .. (ReadOnlySpan<byte>)[7, 4, 7, 1, 7, 7, 4, 7, 5, 7, 7, 1, 2, 2, 2, 7, 5, 7, 5, 7, 7, 5, 7, 1, 7],
        .. (ReadOnlySpan<byte>)[0, 0, 7, 0, 0],
    ];

    /// <summary>Draws a piece of a view's picture, each pixel as a square of whole pixels.</summary>
    /// <param name="view">The view.</param>
    /// <param name="area">The piece, in columns and rows of the picture; what lies outside the picture is dropped.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The drawing as a <see cref="PixelFormat.Rgba8"/> buffer, which the caller disposes.</returns>
    /// <exception cref="ArgumentException"><paramref name="area"/> lies outside the picture.</exception>
    /// <exception cref="ModelLimitExceededException">The drawing would be too large.</exception>
    public static PixelBuffer Draw(ReferenceView view, RectI area, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(view);
        area = RectI.Intersect(area, new RectI(0, 0, view.Width, view.Height));
        if (area.IsEmpty)
            throw new ArgumentException(
                $"The area lies outside the picture of {view.Name}, which has {view.Width} columns and {view.Height} rows.",
                nameof(area)
            );
        int scale = Math.Max(1, UsualSide / Math.Max(area.Width, area.Height));
        int width = (area.Width * scale) + (2 * BesideRows);
        int height = (area.Height * scale) + (2 * BesideColumns);
        if ((long)width * height > MostPixels)
            throw new ModelLimitExceededException(
                $"{view.Name}: the enlarged piece would have {width} by {height} pixels, allowed are {MostPixels} in all"
            );

        PixelBuffer drawing = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        try
        {
            Fill(drawing, 0, 0, width, height, Ground);
            DrawPicture(drawing, view, area, scale, cancellationToken);
            DrawScales(drawing, view, area, scale);
            return drawing;
        }
        catch
        {
            drawing.Dispose();
            throw;
        }
    }

    private static void DrawPicture(
        PixelBuffer drawing,
        ReferenceView view,
        RectI area,
        int scale,
        CancellationToken cancellationToken
    )
    {
        for (int y = 0; y < area.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<byte> first = drawing.GetRow(0, BesideColumns + (y * scale));
            for (int x = 0; x < area.Width; x++)
            {
                (int column, int row) = (area.X + x, area.Y + y);
                ReadOnlySpan<byte> pixel = view.Pixels.Slice(((row * view.Width) + column) * 4, 4);
                (int r, int g, int b) = (pixel[0], pixel[1], pixel[2]);
                if (view.LeftOut?[column, row] == true)
                    (r, g, b) = ((r + 255) / 2, (g + 220) / 2, b / 2);
                if (!view.Figure[column, row])
                    (r, g, b) = ((r + 255) / 2, g / 2, (b + 200) / 2);
                for (int i = 0; i < scale; i++)
                    Set(first[((BesideRows + (x * scale) + i) * 4)..], ((byte)r, (byte)g, (byte)b));
            }

            for (int i = 1; i < scale; i++)
                first.CopyTo(drawing.GetRow(0, BesideColumns + (y * scale) + i));
        }
    }

    private static void DrawScales(PixelBuffer drawing, ReferenceView view, RectI area, int scale)
    {
        int right = BesideRows + (area.Width * scale);
        int bottom = BesideColumns + (area.Height * scale);
        int step = StepOf(scale);
        for (int row = NextOf(area.Y, step); row <= area.Bottom; row += step)
        {
            int y = Math.Min(BesideColumns + ((row - area.Y) * scale), bottom - 1);
            Fill(drawing, BesideRows - Tick, y, Tick, 1, Ink);
            Fill(drawing, right, y, Tick, 1, Ink);
            int top = y - (GlyphHeight * FontScale / 2);
            Write(drawing, row, BesideRows - Tick - 3 - LengthOf(row), top);
            Write(drawing, row, right + Tick + 3, top);
        }

        for (int column = NextOf(area.X, step); column <= area.Right; column += step)
        {
            int x = Math.Min(BesideRows + ((column - area.X) * scale), right - 1);
            Fill(drawing, x, BesideColumns - Tick, 1, Tick, Ink);
            Write(drawing, column, x - (LengthOf(column) / 2), BesideColumns - Tick - 3 - (GlyphHeight * FontScale));
        }

        // From the back and from the right the figure's own measures run against the picture's columns.
        int sign = PictureMeasures.DirectionOf(view.Turn).Turned ? -1 : 1;
        double from = Math.Min((area.X - view.Centre) * sign, (area.Right - view.Centre) * sign);
        for (int dots = NextOf((int)Math.Ceiling(from), step); dots <= from + area.Width; dots += step)
        {
            double column = view.Centre + (dots * sign);
            int x = Math.Min(BesideRows + (int)Math.Round((column - area.X) * scale), right - 1);
            Fill(drawing, x, bottom, 1, Tick, Ink);
            Write(drawing, dots, x - (LengthOf(dots) / 2), bottom + Tick + 3);
        }
    }

    /// <summary>The smallest round number of dots whose marks lie far enough apart for their numbers.</summary>
    private static int StepOf(int scale)
    {
        for (int power = 1; ; power *= 10)
            foreach (int step in (ReadOnlySpan<int>)[1, 2, 5])
                if (step * power * scale >= 50)
                    return step * power;
    }

    private static int NextOf(int from, int step) => (int)Math.Ceiling((double)from / step) * step;

    private static int LengthOf(int number) => (number.ToString(CultureInfo.InvariantCulture).Length * Advance) - FontScale;

    private static void Write(PixelBuffer drawing, int number, int left, int top)
    {
        foreach (char sign in number.ToString(CultureInfo.InvariantCulture))
        {
            int glyph = (sign == '-' ? 10 : sign - '0') * GlyphHeight;
            for (int y = 0; y < GlyphHeight; y++)
            for (int x = 0; x < GlyphWidth; x++)
                if ((Glyphs[glyph + y] >> (GlyphWidth - 1 - x) & 1) != 0)
                    Fill(drawing, left + (x * FontScale), top + (y * FontScale), FontScale, FontScale, Ink);
            left += Advance;
        }
    }

    private static void Fill(PixelBuffer drawing, int left, int top, int width, int height, (byte R, byte G, byte B) colour)
    {
        for (int y = Math.Max(0, top); y < Math.Min(drawing.Height, top + height); y++)
        {
            Span<byte> row = drawing.GetRow(0, y);
            for (int x = Math.Max(0, left); x < Math.Min(drawing.Width, left + width); x++)
                Set(row[(x * 4)..], colour);
        }
    }

    private static void Set(Span<byte> pixel, (byte R, byte G, byte B) colour)
    {
        pixel[0] = colour.R;
        pixel[1] = colour.G;
        pixel[2] = colour.B;
        pixel[3] = 255;
    }
}
