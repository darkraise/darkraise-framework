using System.Numerics;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Color;

namespace Darkraise.Graphics.Text;

// Draws the glyphs of a font's COLR table.
internal sealed class ColorGlyphPainter
{
    private readonly ColorGlyphReader _reader;
    private readonly CpalTable? _palettes;
    private readonly int _palette;
    private readonly OutlineCache _outlines;

    private ColorGlyphPainter(FontInstance font, ColrTable table, int palette, GraphicsLimits limits, OutlineStock stock)
    {
        _reader = new ColorGlyphReader(table, font.Location);
        _palettes = font.Face.Data.Palettes;
        _palette = palette;
        _outlines = new OutlineCache(font, Matrix3x2D.Identity, 0, limits, stock);
    }

    internal static ColorGlyphPainter? For(FontInstance font, int palette, GraphicsLimits limits, OutlineStock stock) =>
        font.Face.Data.ColorGlyphs is { } table ? new ColorGlyphPainter(font, table, palette, limits, stock) : null;

    internal bool Has(ushort glyphId) => _reader.Has(glyphId);

    // False for a glyph without colours. The matrix takes font units to the canvas's.
    internal bool TryDraw(Canvas canvas, ushort glyphId, Matrix3x2D matrix, Paint text, CancellationToken cancellationToken)
    {
        // Going through the glyph once before drawing finds its box, and any damage while the canvas is untouched.
        var bounds = new BoundsSink(canvas.Matrix * matrix, _outlines, cancellationToken);
        if (!_reader.Send(glyphId, bounds, cancellationToken))
            return false;

        Canvas.CanvasMark mark = canvas.Mark();
        try
        {
            canvas.Save();
            canvas.ClipToPixels(bounds.Drawn);
            if (_reader.FindClip(glyphId) is { } clip)
                canvas.ClipToPixels(Box.Of(BoxOf(clip), canvas.Matrix * matrix));
            if (!canvas.ClipBounds.IsEmpty)
            {
                bool grouped = !canvas.IsPlain;
                if (grouped)
                    canvas.BeginGroup();
                canvas.Transform(matrix);
                _reader.Send(glyphId, new CanvasSink(this, canvas, matrix, text, cancellationToken), cancellationToken);
                if (grouped)
                    canvas.EndGroup();
            }

            canvas.Restore();
        }
        catch
        {
            canvas.GoBackTo(mark);
            throw;
        }

        return true;
    }

    private static RectD BoxOf(in FontBounds box) =>
        new(box.XMin, box.YMin, Math.Max(box.XMax - box.XMin, 0), Math.Max(box.YMax - box.YMin, 0));

    // A paint for a fill in font units, or null for one that shows nothing.
    private Paint? CreatePaint(ColorFill fill, Paint text, in Matrix3x2D toCanvas)
    {
        switch (fill)
        {
            case SolidFill solid:
                return ColorOf(solid.Color, text, toCanvas) is { W: > 0 } color ? new SolidPaint(color) : null;
            case LinearFill linear:
                return CreateLinear(linear, text, toCanvas);
            case RadialFill radial:
                return Normalize(radial.Line, text, toCanvas) is not { } line
                    ? null
                    : RadialGradientPaint.Unchecked(
                        PointOf(Vector2.Lerp(radial.Start, radial.End, line.Start)),
                        double.Lerp(radial.StartRadius, radial.EndRadius, line.Start),
                        PointOf(Vector2.Lerp(radial.Start, radial.End, line.End)),
                        double.Lerp(radial.StartRadius, radial.EndRadius, line.End),
                        line.Stops,
                        SpreadOf(radial.Line)
                    );
            case SweepFill sweep:
                return CreateSweep(sweep, text, toCanvas);
            default:
                return null;
        }
    }

    private Paint? CreateLinear(LinearFill fill, Paint text, in Matrix3x2D toCanvas)
    {
        Vector2 along = fill.End - fill.Start,
            turn = fill.Turn - fill.Start;
        // Such a gradient has no direction; one colour stands for it.
        if (along == Vector2.Zero || turn == Vector2.Zero || (along.X * turn.Y) - (along.Y * turn.X) == 0)
        {
            return fill.Line.Stops is [var first, ..] && ColorOf(first.Color, text, toCanvas) is { W: > 0 } color
                ? new SolidPaint(color)
                : null;
        }

        if (Normalize(fill.Line, text, toCanvas) is not { } line)
            return null;
        var across = new Vector2(turn.Y, -turn.X);
        along = across * (Vector2.Dot(along, across) / across.LengthSquared());
        return new LinearGradientPaint(
            PointOf(fill.Start + (along * line.Start)),
            PointOf(fill.Start + (along * line.End)),
            line.Stops,
            SpreadOf(fill.Line)
        );
    }

    private ConicGradientPaint? CreateSweep(SweepFill fill, Paint text, in Matrix3x2D toCanvas)
    {
        if (Normalize(fill.Line, text, toCanvas) is not { } line)
            return null;
        double start = double.Lerp(fill.StartAngle, fill.EndAngle, line.Start) * Math.PI,
            end = double.Lerp(fill.StartAngle, fill.EndAngle, line.End) * Math.PI;
        IEnumerable<GradientStop> stops = line.Stops;
        if (start > end)
        {
            (start, end) = (end, start);
            stops = line.Stops.Reverse().Select(static stop => stop with { Offset = 1 - stop.Offset });
        }

        const double Narrowest = 1e-9;
        if (end - start < Narrowest)
        {
            if (fill.Line.Extend != ColorExtend.Pad)
                return null;
            end = start + Narrowest;
        }

        return new ConicGradientPaint(PointOf(fill.Center), stops, start, end, SpreadOf(fill.Line));
    }

    // The stops from 0 to 1, and where the first and the last of them were; null when there is nothing to draw.
    private (float Start, float End, GradientStop[] Stops)? Normalize(ColorLine line, Paint text, in Matrix3x2D toCanvas)
    {
        if (line.Stops.Length == 0)
            return null;
        float start = line.Stops[0].Offset,
            end = line.Stops[^1].Offset;
        bool narrow = start == end;
        if (narrow && line.Extend != ColorExtend.Pad)
            return null;
        if (narrow)
            end = start + 1;
        var stops = new List<GradientStop>(line.Stops.Length + 1);
        foreach (ColorStop stop in line.Stops)
            stops.Add(new GradientStop((stop.Offset - start) / (end - start), ColorOf(stop.Color, text, toCanvas)));
        if (narrow)
            stops.Add(new GradientStop(1, stops[^1].Color));
        return (start, end, [.. stops]);
    }

    private Vector4 ColorOf(PaletteColor color, Paint text, in Matrix3x2D toCanvas)
    {
        Vector4 value;
        if (color.Entry == PaletteColor.Foreground)
        {
            value = text is SolidPaint solid ? solid.Color : ColorAtOrigin(text, toCanvas);
        }
        else
        {
            if (_palettes?.Find(_palette, color.Entry) is not { } entry)
                return Vector4.Zero;
            value = new Vector4(entry.Red, entry.Green, entry.Blue, entry.Alpha) / 255;
        }

        return value with
        {
            W = value.W * color.Alpha,
        };
    }

    // A gradient cannot be the colour of a stop, so the one at the glyph's origin stands for all of it.
    private static Vector4 ColorAtOrigin(Paint text, in Matrix3x2D toCanvas)
    {
        Vector4 pixel = default;
        text.Fill(Matrix3x2D.Translation(toCanvas.Tx - 0.5, toCanvas.Ty - 0.5), 0, 0, new Span<Vector4>(ref pixel));
        return pixel.W > 0 ? (pixel / pixel.W) with { W = pixel.W } : Vector4.Zero;
    }

    private static GradientSpread SpreadOf(ColorLine line) =>
        line.Extend switch
        {
            ColorExtend.Repeat => GradientSpread.Repeat,
            ColorExtend.Reflect => GradientSpread.Reflect,
            _ => GradientSpread.Pad,
        };

    private static PointD PointOf(Vector2 point) => new(point.X, point.Y);

    private static Matrix3x2D MatrixOf(in FontMatrix m) => new(m.A, m.C, m.B, m.D, m.E, m.F);

    // Finds the pixels a glyph can reach.
    private sealed class BoundsSink(Matrix3x2D matrix, OutlineCache outlines, CancellationToken cancellationToken)
        : IColorGlyphSink
    {
        private readonly Stack<Matrix3x2D> _matrices = [];
        private readonly Stack<Box> _clips = [];
        private Matrix3x2D _matrix = matrix;
        private Box _clip = Box.Everything;

        internal Box Drawn { get; private set; } = Box.Nothing;

        public void PushTransform(in FontMatrix matrix)
        {
            _matrices.Push(_matrix);
            _matrix *= MatrixOf(matrix);
        }

        public void PopTransform() => _matrix = _matrices.Pop();

        public void PushClip(ushort glyphId) => Push(BoundsOf(glyphId));

        public void PushClip(FontBounds box) => Push(Box.Of(BoxOf(box), _matrix));

        public void PopClip() => _clip = _clips.Pop();

        public void PushLayer(ColorCompositeMode mode) { }

        public void PopLayer(ColorCompositeMode mode) { }

        public void Fill(ColorFill fill) => Drawn = Drawn.Union(_clip);

        public void Fill(ushort glyphId, in FontMatrix matrix, ColorFill fill) =>
            Drawn = Drawn.Union(_clip.Intersect(BoundsOf(glyphId)));

        private void Push(Box box)
        {
            _clips.Push(_clip);
            _clip = _clip.Intersect(box);
        }

        private Box BoundsOf(ushort glyphId)
        {
            GraphicsPath path = outlines.Get(glyphId, cancellationToken);
            return path.IsEmpty ? Box.Nothing : Box.Of(path.GetControlBounds(), _matrix);
        }
    }

    private sealed class CanvasSink(
        ColorGlyphPainter glyphs,
        Canvas canvas,
        Matrix3x2D matrix,
        Paint text,
        CancellationToken cancellationToken
    ) : IColorGlyphSink
    {
        private readonly Stack<Matrix3x2D> _matrices = [];
        private Matrix3x2D _toCanvas = matrix;

        public void PushTransform(in FontMatrix matrix)
        {
            Matrix3x2D step = MatrixOf(matrix);
            _matrices.Push(_toCanvas);
            _toCanvas *= step;
            canvas.Save();
            canvas.Transform(step);
        }

        public void PopTransform()
        {
            canvas.Restore();
            _toCanvas = _matrices.Pop();
        }

        public void PushClip(ushort glyphId)
        {
            canvas.Save();
            canvas.Clip(glyphs._outlines.Get(glyphId, cancellationToken));
        }

        public void PushClip(FontBounds box)
        {
            canvas.Save();
            canvas.Clip(GraphicsPath.Rectangle(BoxOf(box)));
        }

        public void PopClip() => canvas.Restore();

        public void PushLayer(ColorCompositeMode mode)
        {
            canvas.Save();
            canvas.Blend = BlendOf(mode);
            canvas.BeginGroup();
        }

        public void PopLayer(ColorCompositeMode mode)
        {
            if (OperationOf(mode) is { } operation)
                canvas.EndGroup(operation);
            else
                canvas.EndGroup();
            canvas.Restore();
        }

        public void Fill(ColorFill fill)
        {
            if (fill is SolidFill { Color: { Entry: PaletteColor.Foreground } color })
                DrawText(color.Alpha, paint => canvas.FillClip(paint));
            else if (glyphs.CreatePaint(fill, text, _toCanvas) is { } paint)
                canvas.FillClip(paint);
        }

        public void Fill(ushort glyphId, in FontMatrix matrix, ColorFill fill)
        {
            GraphicsPath path = glyphs._outlines.Get(glyphId, cancellationToken);
            if (fill is SolidFill { Color: { Entry: PaletteColor.Foreground } color })
            {
                DrawText(color.Alpha, paint => canvas.Fill(path, paint));
                return;
            }

            Matrix3x2D place = MatrixOf(matrix);
            if (glyphs.CreatePaint(fill, text, _toCanvas * place) is { } paint)
                canvas.Fill(path, fill is SolidFill ? paint : paint.WithMatrix(place));
        }

        // The text's paint keeps its place on the canvas.
        private void DrawText(float alpha, Action<Paint> draw)
        {
            Paint paint = text;
            if (text is not SolidPaint)
            {
                if (!Matrices.TryInvert(_toCanvas, out Matrix3x2D fromCanvas))
                    return;
                paint = text.WithMatrix(fromCanvas);
            }

            canvas.Save();
            canvas.Opacity *= alpha;
            draw(paint);
            canvas.Restore();
        }

        private static PorterDuff? OperationOf(ColorCompositeMode mode) =>
            mode switch
            {
                ColorCompositeMode.Clear => PorterDuff.Clear,
                ColorCompositeMode.Source => PorterDuff.Source,
                ColorCompositeMode.Destination => PorterDuff.Destination,
                ColorCompositeMode.DestinationOver => PorterDuff.DestinationOver,
                ColorCompositeMode.SourceIn => PorterDuff.SourceIn,
                ColorCompositeMode.DestinationIn => PorterDuff.DestinationIn,
                ColorCompositeMode.SourceOut => PorterDuff.SourceOut,
                ColorCompositeMode.DestinationOut => PorterDuff.DestinationOut,
                ColorCompositeMode.SourceAtop => PorterDuff.SourceAtop,
                ColorCompositeMode.DestinationAtop => PorterDuff.DestinationAtop,
                ColorCompositeMode.Xor => PorterDuff.Xor,
                ColorCompositeMode.Plus => PorterDuff.Plus,
                _ => null,
            };

        private static PaintBlend BlendOf(ColorCompositeMode mode) =>
            mode switch
            {
                ColorCompositeMode.Screen => PaintBlend.Screen,
                ColorCompositeMode.Overlay => PaintBlend.Overlay,
                ColorCompositeMode.Darken => PaintBlend.Darken,
                ColorCompositeMode.Lighten => PaintBlend.Lighten,
                ColorCompositeMode.ColorDodge => PaintBlend.ColorDodge,
                ColorCompositeMode.ColorBurn => PaintBlend.ColorBurn,
                ColorCompositeMode.HardLight => PaintBlend.HardLight,
                ColorCompositeMode.SoftLight => PaintBlend.SoftLight,
                ColorCompositeMode.Difference => PaintBlend.Difference,
                ColorCompositeMode.Exclusion => PaintBlend.Exclusion,
                ColorCompositeMode.Multiply => PaintBlend.Multiply,
                ColorCompositeMode.Hue => PaintBlend.Hue,
                ColorCompositeMode.Saturation => PaintBlend.Saturation,
                ColorCompositeMode.Color => PaintBlend.Color,
                ColorCompositeMode.Luminosity => PaintBlend.Luminosity,
                _ => PaintBlend.Normal,
            };
    }
}
