using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;

namespace Darkraise.Graphics.Text;

/// <summary>
/// Draws a font's glyphs on a <see cref="Canvas"/>, at any size and any place between pixels, unhinted. It keeps the outlines
/// it has read, so one painter serves all text in its font. One thread uses a painter at a time.
/// </summary>
public sealed class GlyphPainter
{
    // What the kept outlines may hold together; past it they are read afresh.
    private const int MaxKeptPoints = 1 << 20;

    private readonly Dictionary<ushort, GraphicsPath> _paths = [];
    private readonly GlyphStyle _style;
    private readonly GraphicsLimits _limits;
    private readonly Matrix3x2D _toEm;
    private int _keptPoints;

    /// <summary>Creates a painter.</summary>
    /// <param name="font">The font.</param>
    /// <param name="style">What is done to its outlines; null for nothing.</param>
    /// <param name="limits">What making a bold outline may cost; null for <see cref="GraphicsLimits.Default"/>.</param>
    public GlyphPainter(FontInstance font, GlyphStyle? style = null, GraphicsLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(font);
        Font = font;
        _style = style ?? GlyphStyle.Regular;
        _limits = limits ?? GraphicsLimits.Default;
        FontMatrix m = font.Face.FontMatrix;
        _toEm = new Matrix3x2D(1, -_style.Slant, 0, 1, 0, 0) * new Matrix3x2D(m.A, m.C, -m.B, -m.D, m.E, -m.F);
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
    public GraphicsPath GetOutline(ushort glyphId, CancellationToken cancellationToken = default)
    {
        if (_paths.TryGetValue(glyphId, out GraphicsPath? kept))
            return kept;

        var sink = new PathSink();
        Font.GetOutline(glyphId, sink, cancellationToken);
        GraphicsPath path = sink.ToPath().Transform(_toEm);
        if (_style.Embolden > 0 && !path.IsEmpty)
        {
            var pen = new Stroke(_style.Embolden) { Join = LineJoin.Miter };
            // The pen's outline is as fine as the glyph seen at 1,024 pixels an em.
            GraphicsPath edge = pen.GetOutline(path, Matrix3x2D.Scale(1024, 1024), _limits)
                .Transform(Matrix3x2D.Scale(1.0 / 1024, 1.0 / 1024));
            path = path.Combine(edge, PathOperation.Union, limits: _limits, cancellationToken: cancellationToken);
        }

        if (_keptPoints + path.Points.Length > MaxKeptPoints)
        {
            _paths.Clear();
            _keptPoints = 0;
        }

        _keptPoints += path.Points.Length;
        _paths.Add(glyphId, path);
        return path;
    }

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

    private sealed class PathSink : IGlyphOutlineSink
    {
        private readonly PathBuilder _builder = new();

        internal GraphicsPath ToPath() => _builder.ToPath();

        public void MoveTo(float x, float y) => _builder.MoveTo(x, y);

        public void LineTo(float x, float y) => _builder.LineTo(x, y);

        public void QuadraticTo(float controlX, float controlY, float x, float y) =>
            _builder.QuadraticTo(controlX, controlY, x, y);

        public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
            _builder.CubicTo(control1X, control1Y, control2X, control2Y, x, y);

        public void Close() => _builder.Close();
    }
}
