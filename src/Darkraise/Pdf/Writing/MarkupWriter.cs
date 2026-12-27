using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes a note with its look, so that every program shows it in one way.</summary>
internal sealed class MarkupWriter
{
    private const double SymbolSize = 20;

    private readonly PdfWriter _writer;
    private readonly PdfMarkup _markup;
    private readonly RectD _box;
    private readonly ColorRgba _color;

    internal MarkupWriter(PdfWriter writer, PdfMarkup markup)
    {
        (_writer, _markup) = (writer, markup);
        bool isKnown =
            markup.Kind
                is PdfAnnotationKind.Text
                    or PdfAnnotationKind.Square
                    or PdfAnnotationKind.Circle
                    or PdfAnnotationKind.Ink
                    or PdfAnnotationKind.Stamp
                    or PdfAnnotationKind.FreeText
            || IsMark;
        if (!isKnown)
            throw new ArgumentException($"A note of the kind {markup.Kind} cannot be made.", nameof(markup));
        if (markup.Kind is PdfAnnotationKind.Stamp or PdfAnnotationKind.FreeText && markup.Draw is null)
            throw new ArgumentException($"A note of the kind {markup.Kind} needs something that draws it.", nameof(markup));
        _color =
            markup.Color
            ?? (
                markup.Kind is PdfAnnotationKind.Highlight or PdfAnnotationKind.Text
                    ? new ColorRgba(255, 221, 0, 255)
                    : new ColorRgba(214, 40, 40, 255)
            );
        _box = GetBox();
        if (!double.IsFinite(_box.X + _box.Y + _box.Width + _box.Height) || !(_box.Width > 0) || !(_box.Height > 0))
            throw new ArgumentException("The note has no place on the page.", nameof(markup));
    }

    private bool IsMark =>
        _markup.Kind
            is PdfAnnotationKind.Highlight
                or PdfAnnotationKind.Underline
                or PdfAnnotationKind.Squiggly
                or PdfAnnotationKind.StrikeOut;

    /// <summary>Writes the note.</summary>
    /// <param name="page">Its page.</param>
    /// <param name="toPage">From the coordinates of the note to those of the page.</param>
    internal PdfReference Write(PdfReference page, Matrix3x2D toPage)
    {
        const int Printed = 4;
        // The look stands as the page does, which may be turned.
        int rotation = (((int)Math.Round(Math.Atan2(toPage.M21, toPage.M11) / (Math.PI / 2)) % 4) + 4) % 4 * 90;
        PointD[] corners = GetCorners(_box, toPage);
        double[] place =
        [
            corners.Min(corner => corner.X),
            corners.Min(corner => corner.Y),
            corners.Max(corner => corner.X),
            corners.Max(corner => corner.Y),
        ];
        bool isInk = _markup.Kind == PdfAnnotationKind.Ink,
            hasLines = isInk || _markup.Kind is PdfAnnotationKind.Square or PdfAnnotationKind.Circle;
        PdfDictionary note = Values.Dictionary(
            ("Type", Values.Name("Annot")),
            ("Subtype", Values.Name(_markup.Kind.ToString())),
            ("Rect", Round(place)),
            ("P", page),
            ("F", Values.Integer(Printed)),
            ("Contents", Values.Text(_markup.Text)),
            ("T", _markup.Author is { } author ? Values.Text(author) : null),
            ("Subj", _markup.Subject is { } subject ? Values.Text(subject) : null),
            ("M", _markup.Time is { } time ? Values.Date(time) : null),
            ("C", Values.Numbers(((byte[])[_color.R, _color.G, _color.B]).Select(part => Math.Round(part / 255.0, 4)))),
            ("CA", _markup.Opacity < 1 ? Values.Number(Math.Round(_markup.Opacity, 4)) : null),
            ("QuadPoints", IsMark ? Round(_markup.Areas.SelectMany(area => GetCorners(area, toPage)).SelectMany(Split)) : null),
            (
                "InkList",
                isInk
                    ? Values.Array(
                        _markup.Strokes.Select(stroke => Round(stroke.Select(point => toPage.Transform(point)).SelectMany(Split)))
                    )
                    : null
            ),
            ("BS", hasLines ? Values.Dictionary(("W", Values.Number(_markup.LineWidth))) : null),
            ("DA", _markup.Kind == PdfAnnotationKind.FreeText ? Values.Text("/Helv 12 Tf 0 g") : null),
            ("AP", Values.Dictionary(("N", Draw(rotation))))
        );
        return _writer.File.Add(note);
    }

    private static PdfArray Round(IEnumerable<double> numbers) => Values.Numbers(numbers.Select(number => Math.Round(number, 3)));

    private static double[] Split(PointD point) => [point.X, point.Y];

    // In the order programs write them in, which is not the standard's.
    private static PointD[] GetCorners(RectD area, Matrix3x2D matrix) =>
        [
            matrix.Transform(new PointD(area.X, area.Y)),
            matrix.Transform(new PointD(area.X + area.Width, area.Y)),
            matrix.Transform(new PointD(area.X, area.Y + area.Height)),
            matrix.Transform(new PointD(area.X + area.Width, area.Y + area.Height)),
        ];

    private RectD GetBox()
    {
        if (_markup.Kind == PdfAnnotationKind.Ink)
        {
            PointD[] points = [.. _markup.Strokes.SelectMany(stroke => stroke)];
            if (points.Length == 0)
                return default;
            double around = Math.Max(_markup.LineWidth, 1) / 2,
                x = points.Min(point => point.X) - around,
                y = points.Min(point => point.Y) - around;
            return new RectD(x, y, points.Max(point => point.X) + around - x, points.Max(point => point.Y) + around - y);
        }

        if (_markup.Areas.Count == 0 || (!IsMark && _markup.Areas.Count > 1))
            return default;
        RectD first = _markup.Areas[0];
        if (_markup.Kind == PdfAnnotationKind.Text && first is { Width: 0, Height: 0 })
            return new RectD(first.X, first.Y, SymbolSize, SymbolSize);
        double left = _markup.Areas.Min(area => area.X),
            top = _markup.Areas.Min(area => area.Y);
        return new RectD(
            left,
            top,
            _markup.Areas.Max(area => area.X + area.Width) - left,
            _markup.Areas.Max(area => area.Y + area.Height) - top
        );
    }

    private PdfReference Draw(int rotation)
    {
        var entry = new PageEntry(_writer.PageTree, new PdfRectangle(0, 0, _box.Width, _box.Height), 0);
        var page = new PdfPageWriter(_writer, entry, _box.Width, _box.Height) { Opacity = _markup.Opacity };
        if (_markup.Draw is { } draw)
            draw(page);
        else
            DrawKind(page);
        (PdfDictionary form, ReadOnlyMemory<byte> content) = page.FinishForm();
        return _writer.File.AddStream(form.With(("Matrix", FieldLook.GetMatrix(rotation, _box.Width, _box.Height))), content);
    }

    private void DrawKind(PdfPageWriter page)
    {
        var ink = new SolidPaint(_color);
        double half = _markup.LineWidth / 2;
        var inside = new RectD(half, half, Math.Max(_box.Width - (2 * half), 0), Math.Max(_box.Height - (2 * half), 0));
        switch (_markup.Kind)
        {
            case PdfAnnotationKind.Text:
                DrawSymbol(page, ink);
                return;
            case PdfAnnotationKind.Square:
                page.Stroke(GraphicsPath.Rectangle(inside), new Stroke(_markup.LineWidth), ink);
                return;
            case PdfAnnotationKind.Circle:
                page.Stroke(GraphicsPath.Ellipse(inside), new Stroke(_markup.LineWidth), ink);
                return;
        }

        page.Transform(Matrix3x2D.Translation(-_box.X, -_box.Y));
        if (_markup.Kind == PdfAnnotationKind.Ink)
        {
            var stroke = new Stroke(_markup.LineWidth) { Cap = LineCap.Round, Join = LineJoin.Round };
            foreach (IReadOnlyList<PointD> points in _markup.Strokes.Where(points => points.Count > 0))
                page.Stroke(Connect(points.Count == 1 ? [points[0], points[0]] : points), stroke, ink);
            return;
        }

        foreach (RectD area in _markup.Areas)
            Mark(page, area, ink);
    }

    private void Mark(PdfPageWriter page, RectD area, SolidPaint ink)
    {
        const double LineShare = 14;
        double width = area.Height / LineShare,
            bottom = area.Y + area.Height - width;
        switch (_markup.Kind)
        {
            case PdfAnnotationKind.Highlight:
                // What is written stays as dark as it is.
                page.Blend = PaintBlend.Multiply;
                page.Fill(GraphicsPath.Rectangle(area), ink);
                break;
            case PdfAnnotationKind.Squiggly:
                const int MostWaves = 1000;
                double step = Math.Max(2 * width, area.Width / MostWaves);
                int count = step > 0 ? (int)(area.Width / step) : 0;
                IEnumerable<PointD> wave = Enumerable
                    .Range(0, count + 1)
                    .Select(i => new PointD(area.X + (i * step), i % 2 == 0 ? bottom : bottom - (1.5 * width)));
                page.Stroke(Connect(wave), new Stroke(width / 2), ink);
                break;
            default:
                double y = _markup.Kind == PdfAnnotationKind.StrikeOut ? area.Y + (area.Height * 0.55) : bottom;
                page.Fill(GraphicsPath.Rectangle(new RectD(area.X, y - (width / 2), area.Width, width)), ink);
                break;
        }
    }

    private static GraphicsPath Connect(IEnumerable<PointD> points)
    {
        var path = new PathBuilder();
        bool isFirst = true;
        foreach (PointD point in points)
        {
            if (isFirst)
                path.MoveTo(point.X, point.Y);
            else
                path.LineTo(point.X, point.Y);
            isFirst = false;
        }

        return path.ToPath();
    }

    // A sheet with lines on it.
    private void DrawSymbol(PdfPageWriter page, SolidPaint ink)
    {
        page.Transform(Matrix3x2D.Scale(_box.Width / SymbolSize, _box.Height / SymbolSize));
        GraphicsPath sheet = new PathBuilder().AddRoundedRectangle(new RectD(1, 1, 18, 18), 3, 3).ToPath();
        var dark = new SolidPaint(new ColorRgba(64, 56, 0, 255));
        page.BeginGroup();
        page.Fill(sheet, ink);
        page.Stroke(sheet, new Stroke(1), dark);
        var lines = new PathBuilder();
        for (int y = 6; y <= 14; y += 4)
            lines.MoveTo(5, y).LineTo(y == 14 ? 11 : 15, y);
        page.Stroke(lines.ToPath(), new Stroke(1.2), dark);
        page.EndGroup();
    }
}
