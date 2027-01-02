// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/glyf.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.TrueType;

// A glyph's phantom points: where its origin and its advance lie in the coordinates its points are written in, along x for
// horizontal text and along y for vertical text. Without vertical metrics the last two are both 0.
internal readonly record struct PhantomPoints(float Origin, float Advance, float Top, float Bottom)
{
    public const int Count = 4;

    public float Width => Advance - Origin;

    public float Height => Top - Bottom;

    // Only the coordinate that means something is kept of each.
    public PhantomPoints Move(ReadOnlySpan<PointDelta> deltas) =>
        new(Origin + deltas[0].X, Advance + deltas[1].X, Top + deltas[2].Y, Bottom + deltas[3].Y);
}

// One glyph at one location with its components put in place, in the coordinates of the glyf table.
internal sealed class TrueTypeOutline
{
    private readonly TrueTypeGlyphs _glyphs;
    private readonly ReadOnlyMemory<float> _location;
    private readonly GlyphWork _work;
    private readonly Stack<int> _open = new();
    private TrueTypePoint[] _points = [];
    private int _pointCount;
    private int[] _ends = [];
    private int _contourCount;

    private TrueTypeOutline(TrueTypeGlyphs glyphs, ReadOnlyMemory<float> location, GlyphWork work)
    {
        _glyphs = glyphs;
        _location = location;
        _work = work;
    }

    public PhantomPoints Phantoms { get; private set; }

    public static TrueTypeOutline Build(TrueTypeGlyphs glyphs, int glyphId, ReadOnlyMemory<float> location, GlyphWork work)
    {
        var outline = new TrueTypeOutline(glyphs, location, work);
        outline.Phantoms = outline.Add(glyphId);
        return outline;
    }

    // The glyph is moved so that its origin, which its side bearing places, is at x = 0.
    public void Send(IGlyphOutlineSink sink)
    {
        int start = 0;
        foreach (int end in _ends.AsSpan(0, _contourCount))
        {
            SendContour(_points.AsSpan(start, end - start), -Phantoms.Origin, sink);
            start = end;
        }
    }

    private PhantomPoints Add(int glyphId)
    {
        if (_open.Contains(glyphId))
        {
            throw new MalformedFileException($"Glyph {glyphId} is a component of itself.");
        }

        if (_open.Count > _work.Limits.MaxCompositeDepth)
        {
            throw new LimitExceededException(
                $"The glyph nests components more than {_work.Limits.MaxCompositeDepth} levels deep."
            );
        }

        TrueTypeGlyph glyph = _glyphs.Read(glyphId, _work);
        ReadOnlySpan<PointDelta> deltas = _glyphs.GetDeltas(glyphId, glyph, _location.Span, _work);
        PhantomPoints phantoms = _glyphs.GetPhantoms(glyphId, glyph.Bounds, deltas);
        AddContours(glyph, deltas);
        _open.Push(glyphId);
        int first = _pointCount;
        for (int i = 0; i < glyph.Components.Length; i++)
        {
            TrueTypeComponent component = glyph.Components[i];
            if (!deltas.IsEmpty)
            {
                component = component.Move(deltas[i]);
            }

            int start = _pointCount;
            PhantomPoints own = Add(component.GlyphId);
            if (component.GivesMetrics)
            {
                phantoms = own;
            }

            Place(component, _points.AsSpan(first, start - first), _points.AsSpan(start, _pointCount - start));
        }

        _open.Pop();
        return phantoms;
    }

    private void AddContours(TrueTypeGlyph glyph, ReadOnlySpan<PointDelta> deltas)
    {
        _work.CheckPoints((long)_pointCount + glyph.Points.Length);
        GlyphWork.Reserve(ref _points, _pointCount, glyph.Points.Length);
        GlyphWork.Reserve(ref _ends, _contourCount, glyph.ContourEnds.Length);
        Span<TrueTypePoint> points = _points.AsSpan(_pointCount, glyph.Points.Length);
        glyph.Points.CopyTo(points);
        if (!deltas.IsEmpty)
        {
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = points[i] with { X = points[i].X + deltas[i].X, Y = points[i].Y + deltas[i].Y };
            }
        }

        foreach (ushort end in glyph.ContourEnds)
        {
            _ends[_contourCount++] = _pointCount + end + 1;
        }

        _pointCount += glyph.Points.Length;
    }

    private void Place(in TrueTypeComponent component, ReadOnlySpan<TrueTypePoint> before, Span<TrueTypePoint> points)
    {
        _work.Charge(points.Length);
        (float xx, float xy, float yx, float yy) = (component.XX, component.XY, component.YX, component.YY);
        (float offsetX, float offsetY) = component.ScalesOffset
            ? Transform(component.OffsetX, component.OffsetY)
            : (component.OffsetX, component.OffsetY);
        if (component.MatchesPoints)
        {
            if (component.ParentPoint >= before.Length || component.ChildPoint >= points.Length)
            {
                throw new MalformedFileException(
                    $"A component matches point {component.ChildPoint} of {points.Length} to point {component.ParentPoint} of "
                        + $"{before.Length}."
                );
            }

            TrueTypePoint anchor = before[component.ParentPoint];
            (float x, float y) = Transform(points[component.ChildPoint].X, points[component.ChildPoint].Y);
            (offsetX, offsetY) = (anchor.X - x, anchor.Y - y);
        }

        for (int i = 0; i < points.Length; i++)
        {
            (float x, float y) = Transform(points[i].X, points[i].Y);
            points[i] = points[i] with { X = x + offsetX, Y = y + offsetY };
        }

        (float X, float Y) Transform(float x, float y) => ((xx * x) + (yx * y), (xy * x) + (yy * y));
    }

    // A contour starts at its first point on the curve, or, when it has none, midway between its last and first points.
    // Between two control points in a row lies an implied point on the curve.
    internal static void SendContour(ReadOnlySpan<TrueTypePoint> contour, float shift, IGlyphOutlineSink sink)
    {
        if (contour.IsEmpty)
        {
            return;
        }

        int first = 0;
        while (first < contour.Length && !contour[first].IsOnCurve)
        {
            first++;
        }

        bool startsOnPoint = first < contour.Length;
        TrueTypePoint start = startsOnPoint ? contour[first] : Middle(contour[^1], contour[0]);
        int next = startsOnPoint ? first + 1 : 0;
        int count = startsOnPoint ? contour.Length - 1 : contour.Length;
        sink.MoveTo(start.X + shift, start.Y);
        TrueTypePoint? control = null;
        for (int i = 0; i < count; i++)
        {
            TrueTypePoint point = contour[(next + i) % contour.Length];
            if (control is { } held)
            {
                Curve(held, point.IsOnCurve ? point : Middle(held, point));
            }
            else if (point.IsOnCurve)
            {
                sink.LineTo(point.X + shift, point.Y);
            }

            control = point.IsOnCurve ? null : point;
        }

        if (control is { } last)
        {
            Curve(last, start);
        }

        sink.Close();

        void Curve(TrueTypePoint by, TrueTypePoint to) => sink.QuadraticTo(by.X + shift, by.Y, to.X + shift, to.Y);
    }

    private static TrueTypePoint Middle(TrueTypePoint a, TrueTypePoint b) => new(0.5f * (a.X + b.X), 0.5f * (a.Y + b.Y), true);
}
