using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Graphics.Text;

/// <summary>
/// Draws a font's glyphs on a <see cref="Canvas"/>, at any size and any place between pixels, unhinted. It keeps the outlines
/// it has read, so one painter serves all text in its font. A glyph the font has in colours (its <c>COLR</c>, <c>sbix</c> or
/// <c>CBDT</c> table) is drawn in them, and a font without outlines through its bitmaps (<c>EBDT</c>). One thread uses a painter at a time.
/// </summary>
public sealed class GlyphPainter
{
    private readonly OutlineCache _outlines;
    private readonly ColorGlyphPainter? _colors;
    private readonly BitmapGlyphPainter? _bitmaps;
    private readonly Matrix3x2D _slant;
    private readonly Matrix3x2D _toEm;

    /// <summary>Creates a painter.</summary>
    /// <param name="font">The font.</param>
    /// <param name="style">What is done to its outlines; null for nothing.</param>
    /// <param name="limits">What making a bold outline may cost; null for <see cref="GraphicsLimits.Default"/>.</param>
    public GlyphPainter(FontInstance font, GlyphStyle? style = null, GraphicsLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(font);
        Font = font;
        style ??= GlyphStyle.Regular;
        limits ??= GraphicsLimits.Default;
        FontMatrix m = font.Face.FontMatrix;
        _slant = new Matrix3x2D(1, -style.Slant, 0, 1, 0, 0);
        _toEm = _slant * new Matrix3x2D(m.A, m.C, -m.B, -m.D, m.E, -m.F);
        _outlines = new OutlineCache(font, _toEm, style.Embolden, limits);
        _colors = ColorGlyphPainter.For(font, style.Palette, limits);
        _bitmaps = BitmapGlyphPainter.For(font);
    }

    /// <summary>The font.</summary>
    public FontInstance Font { get; }

    /// <summary>A glyph's outline in ems, with its origin at 0 and y pointing down.</summary>
    /// <param name="glyphId">The glyph.</param>
    /// <param name="cancellationToken">Stops the outlining.</param>
    /// <returns>The outline, to be filled by <see cref="FillRule.NonZero"/>; empty for a glyph that shows nothing.</returns>
    /// <exception cref="MalformedFileException">The glyph is damaged. The font's other glyphs may still be sound.</exception>
    /// <exception cref="ImageLimitExceededException">
    /// The glyph is past a limit the font was loaded with, or making it bold past one of the painter's.
    /// </exception>
    public GraphicsPath GetOutline(ushort glyphId, CancellationToken cancellationToken = default) =>
        _outlines.Get(glyphId, cancellationToken);

    /// <summary>Whether a glyph is drawn in colours or as a picture, not as an outline in the text's paint.</summary>
    internal bool IsPicture(ushort glyphId) => _colors?.Has(glyphId) == true || _bitmaps?.Has(glyphId) == true;

    /// <summary>Draws glyphs, one over the other in their order.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="glyphs">The glyphs.</param>
    /// <param name="size">How large an em is drawn.</param>
    /// <param name="paint">The colours; its coordinates are the canvas's, not the glyph's.</param>
    /// <param name="cancellationToken">Stops the drawing.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative or not a number.</exception>
    /// <exception cref="MalformedFileException">A glyph is damaged; those before it are drawn.</exception>
    /// <exception cref="ImageLimitExceededException">A glyph is past the font's, the painter's or the canvas's limits.</exception>
    public void Draw(
        Canvas canvas,
        ReadOnlySpan<PlacedGlyph> glyphs,
        double size,
        Paint paint,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(paint);
        if (!(size >= 0 && double.IsFinite(size)))
            throw new ArgumentOutOfRangeException(nameof(size), size, "The size is a number from 0.");
        foreach (PlacedGlyph glyph in glyphs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var place = new Matrix3x2D(size, 0, 0, size, glyph.Origin.X, glyph.Origin.Y);
            if (_colors?.TryDraw(canvas, glyph.GlyphId, place * _toEm, paint, cancellationToken) == true)
                continue;
            if (_bitmaps?.TryDraw(canvas, glyph.GlyphId, place * _slant, paint, cancellationToken) != true)
                canvas.Fill(GetOutline(glyph.GlyphId, cancellationToken), place, paint);
        }
    }

    /// <summary>Draws shaped text on one baseline.</summary>
    /// <param name="canvas">The canvas.</param>
    /// <param name="run">The shaped text, in this painter's font.</param>
    /// <param name="origin">Where the run's pen starts.</param>
    /// <param name="size">How large an em is drawn.</param>
    /// <param name="paint">The colours; its coordinates are the canvas's, not the glyph's.</param>
    /// <param name="cancellationToken">Stops the drawing.</param>
    /// <returns>Where the pen ends.</returns>
    /// <exception cref="ArgumentException">The run was shaped with a font other than the painter's.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative or not a number.</exception>
    /// <exception cref="MalformedFileException">A glyph is damaged; those before it are drawn.</exception>
    /// <exception cref="ImageLimitExceededException">A glyph is past the font's, the painter's or the canvas's limits.</exception>
    public PointD Draw(
        Canvas canvas,
        GlyphRun run,
        PointD origin,
        double size,
        Paint paint,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Font.Instance != Font)
            throw new ArgumentException("The run was shaped with another font.", nameof(run));
        double scale = size / Font.Face.UnitsPerEm;
        ReadOnlySpan<ShapedGlyph> shaped = run.Glyphs.Span;
        var glyphs = new List<PlacedGlyph>(shaped.Length);
        foreach (ShapedGlyph glyph in shaped)
        {
            var at = new PointD(origin.X + (glyph.XOffset * scale), origin.Y - (glyph.YOffset * scale));
            glyphs.Add(new PlacedGlyph(glyph.GlyphId, at));
            origin = new PointD(origin.X + (glyph.XAdvance * scale), origin.Y - (glyph.YAdvance * scale));
        }

        Draw(canvas, CollectionsMarshal.AsSpan(glyphs), size, paint, cancellationToken);
        return origin;
    }
}
