using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Models.Rendering;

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

    /// <summary>The side of each of two pieces beside each other.</summary>
    private const int PairSide = 900;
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
        return Draw(view, area, UsualSide, null, cancellationToken);
    }

    /// <summary>Draws a piece of a view's picture and, to its right, the same piece of a model in its colours, in <see cref="FigureColours.Light"/>.</summary>
    /// <param name="model">The model.</param>
    /// <param name="references">The pictures.</param>
    /// <param name="view">One view of <paramref name="references"/>.</param>
    /// <param name="area">The piece, in columns and rows of the picture; what lies outside the picture is dropped.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The drawing as a <see cref="PixelFormat.Rgba8"/> buffer, which the caller disposes.</returns>
    /// <exception cref="ArgumentException"><paramref name="area"/> lies outside the picture.</exception>
    /// <exception cref="ModelLimitExceededException">The model has too many triangles to draw, or the drawing would be too large.</exception>
    public static PixelBuffer DrawBeside(
        Model model,
        ReferenceSet references,
        ReferenceView view,
        RectI area,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(references);
        ArgumentNullException.ThrowIfNull(view);
        using IPreparedModel prepared = new SoftwareRenderer().Prepare(model, cancellationToken);
        var camera = new ReferenceCamera(references, view, prepared.Bounds);
        using PixelBuffer image = camera.Draw(
            prepared,
            new RenderOptions
            {
                Supersampling = 2,
                Lighting = FigureColours.Light,
                Background = new RenderColor(190, 190, 192, 255),
            },
            cancellationToken
        );
        var beside = new byte[view.Width * view.Height * 4];
        for (int y = 0; y < view.Height; y++)
        {
            ReadOnlySpan<byte> from = image.GetRow(0, y + camera.Top)[(camera.Left * 4)..];
            Span<byte> to = beside.AsSpan(y * view.Width * 4, view.Width * 4);
            for (int at = 0; at < to.Length; at += 4)
                (to[at], to[at + 1], to[at + 2], to[at + 3]) = (from[at + 2], from[at + 1], from[at], 255);
        }

        return Draw(view, area, PairSide, beside, cancellationToken);
    }

    private static PixelBuffer Draw(ReferenceView view, RectI area, int side, byte[]? beside, CancellationToken cancellationToken)
    {
        area = RectI.Intersect(area, new RectI(0, 0, view.Width, view.Height));
        if (area.IsEmpty)
            throw new ArgumentException(
                $"The area lies outside the picture of {view.Name}, which has {view.Width} columns and {view.Height} rows.",
                nameof(area)
            );
        int scale = Math.Max(1, side / Math.Max(area.Width, area.Height));
        int panel = (area.Width * scale) + (2 * BesideRows);
        int width = beside is null ? panel : 2 * panel;
        int height = (area.Height * scale) + (2 * BesideColumns);
        if ((long)width * height > MostPixels)
            throw new ModelLimitExceededException(
                $"{view.Name}: the enlarged piece would have {width} by {height} pixels, allowed are {MostPixels} in all"
            );

        PixelBuffer drawing = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        try
        {
            Fill(drawing, 0, 0, width, height, Ground);
            DrawPicture(drawing, 0, view, view.Pixels, isTinted: true, area, scale, cancellationToken);
            DrawScales(drawing, 0, view, area, scale);
            if (beside is not null)
            {
                DrawPicture(drawing, panel, view, beside, isTinted: false, area, scale, cancellationToken);
                DrawScales(drawing, panel, view, area, scale);
            }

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
        int left,
        ReferenceView view,
        ReadOnlySpan<byte> pixels,
        bool isTinted,
        RectI area,
        int scale,
        CancellationToken cancellationToken
    )
    {
        for (int y = 0; y < area.Height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Span<byte> first = drawing
                .GetRow(0, BesideColumns + (y * scale))
                .Slice((left + BesideRows) * 4, area.Width * scale * 4);
            for (int x = 0; x < area.Width; x++)
            {
                (int column, int row) = (area.X + x, area.Y + y);
                ReadOnlySpan<byte> pixel = pixels.Slice(((row * view.Width) + column) * 4, 4);
                (int r, int g, int b) = (pixel[0], pixel[1], pixel[2]);
                if (isTinted && view.LeftOut?[column, row] == true)
                    (r, g, b) = ((r + 255) / 2, (g + 220) / 2, b / 2);
                if (isTinted && !view.Figure[column, row])
                    (r, g, b) = ((r + 255) / 2, g / 2, (b + 200) / 2);
                for (int i = 0; i < scale; i++)
                    Set(first[(((x * scale) + i) * 4)..], ((byte)r, (byte)g, (byte)b));
            }

            for (int i = 1; i < scale; i++)
                first.CopyTo(drawing.GetRow(0, BesideColumns + (y * scale) + i)[((left + BesideRows) * 4)..]);
        }
    }

    private static void DrawScales(PixelBuffer drawing, int start, ReferenceView view, RectI area, int scale)
    {
        int left = start + BesideRows;
        int right = left + (area.Width * scale);
        int bottom = BesideColumns + (area.Height * scale);
        int step = StepOf(scale);
        for (int row = NextOf(area.Y, step); row <= area.Bottom; row += step)
        {
            int y = Math.Min(BesideColumns + ((row - area.Y) * scale), bottom - 1);
            Fill(drawing, left - Tick, y, Tick, 1, Ink);
            Fill(drawing, right, y, Tick, 1, Ink);
            int top = y - (GlyphHeight * FontScale / 2);
            Write(drawing, row, left - Tick - 3 - LengthOf(row), top);
            Write(drawing, row, right + Tick + 3, top);
        }

        for (int column = NextOf(area.X, step); column <= area.Right; column += step)
        {
            int x = Math.Min(left + ((column - area.X) * scale), right - 1);
            Fill(drawing, x, BesideColumns - Tick, 1, Tick, Ink);
            Write(drawing, column, x - (LengthOf(column) / 2), BesideColumns - Tick - 3 - (GlyphHeight * FontScale));
        }

        // From the back and from the right the figure's own measures run against the picture's columns.
        int sign = PictureMeasures.DirectionOf(view.Turn).Turned ? -1 : 1;
        double from = Math.Min((area.X - view.Centre) * sign, (area.Right - view.Centre) * sign);
        for (int dots = NextOf((int)Math.Ceiling(from), step); dots <= from + area.Width; dots += step)
        {
            double column = view.Centre + (dots * sign);
            int x = Math.Min(left + (int)Math.Round((column - area.X) * scale), right - 1);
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
