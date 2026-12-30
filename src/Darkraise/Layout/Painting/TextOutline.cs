using Darkraise.Text.Fonts;

namespace Darkraise.Layout.Painting;

/// <summary>
/// The outlines of a run's letters from the start of its baseline, as a measurer writes them: kept to be drawn at any place, and
/// to end a line where a letter crosses it.
/// </summary>
public sealed class TextOutline : IGlyphOutlineSink
{
    // Each figure's start (one point), its lines (one) and its curves (three), after one another.
    private readonly List<(float X, float Y)> _points = [];
    private readonly List<Segment> _segments = [];

    private enum Segment : byte
    {
        Move,
        Line,
        Curve,
        Close,
    }

    // A run can be a whole book on one line: the figures past so many points are left out.
    private const int MostPoints = 2_000_000;
    private bool _isFull;

    /// <summary>Gets how many points the outlines have.</summary>
    public int Points => _points.Count;

    /// <inheritdoc/>
    public void MoveTo(float x, float y) => Add(Segment.Move, (x, y));

    /// <inheritdoc/>
    public void LineTo(float x, float y) => Add(Segment.Line, (x, y));

    /// <inheritdoc/>
    public void QuadraticTo(float controlX, float controlY, float x, float y)
    {
        (float fromX, float fromY) = _points.Count > 0 ? _points[^1] : default;
        CubicTo(
            fromX + (controlX - fromX) * 2 / 3,
            fromY + (controlY - fromY) * 2 / 3,
            x + (controlX - x) * 2 / 3,
            y + (controlY - y) * 2 / 3,
            x,
            y
        );
    }

    /// <inheritdoc/>
    public void CubicTo(float control1X, float control1Y, float control2X, float control2Y, float x, float y) =>
        Add(Segment.Curve, (control1X, control1Y), (control2X, control2Y), (x, y));

    /// <inheritdoc/>
    public void Close() => Add(Segment.Close);

    private void Add(Segment segment, params ReadOnlySpan<(float X, float Y)> points)
    {
        if (segment == Segment.Move)
            _isFull = _points.Count >= MostPoints;
        if (_isFull)
            return;
        _segments.Add(segment);
        _points.AddRange(points);
    }

    // A page can change a line's place at every frame.
    private const int MostBands = 8;
    private readonly Dictionary<(float, float), (float From, float To)[]> _crossings = [];

    /// <summary>Finds where the letters cross the band between two heights, in order and apart, from the run's start.</summary>
    /// <param name="top">The band's top, below the baseline where it is positive.</param>
    /// <param name="bottom">The band's bottom.</param>
    public ReadOnlySpan<(float From, float To)> Crossings(float top, float bottom)
    {
        if (_crossings.TryGetValue((top, bottom), out (float From, float To)[]? known))
            return known;
        var found = new List<(float From, float To)>();
        int next = 0;
        (float X, float Y) at = default;
        (float X, float Y) start = default;
        (float From, float To) reach = (float.MaxValue, float.MinValue);
        void End()
        {
            Reach(at, start, top, bottom, ref reach);
            if (reach.From <= reach.To)
                found.Add(reach);
            reach = (float.MaxValue, float.MinValue);
        }
        foreach (Segment segment in _segments)
            switch (segment)
            {
                case Segment.Move:
                    End();
                    at = start = _points[next++];
                    break;
                case Segment.Line:
                    Reach(at, _points[next], top, bottom, ref reach);
                    at = _points[next++];
                    break;
                case Segment.Curve:
                    ((float X, float Y) a, (float X, float Y) b, (float X, float Y) end) = (
                        _points[next],
                        _points[next + 1],
                        _points[next + 2]
                    );
                    next += 3;
                    (float X, float Y) from = at;
                    const int steps = 8;
                    for (int i = 1; i <= steps; i++)
                    {
                        float t = (float)i / steps;
                        float u = 1 - t;
                        (float wFrom, float wA, float wB, float wEnd) = (u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t);
                        (float X, float Y) to = (
                            wFrom * from.X + wA * a.X + wB * b.X + wEnd * end.X,
                            wFrom * from.Y + wA * a.Y + wB * b.Y + wEnd * end.Y
                        );
                        Reach(at, to, top, bottom, ref reach);
                        at = to;
                    }
                    break;
                default:
                    End();
                    at = start;
                    break;
            }
        End();
        if (_crossings.Count >= MostBands)
            _crossings.Clear();
        return _crossings[(top, bottom)] = Joined(found);
    }

    private static (float From, float To)[] Joined(List<(float From, float To)> parts)
    {
        parts.Sort();
        var joined = new List<(float From, float To)>(parts.Count);
        foreach ((float From, float To) part in parts)
            if (joined.Count > 0 && part.From <= joined[^1].To)
                joined[^1] = (joined[^1].From, Math.Max(joined[^1].To, part.To));
            else
                joined.Add(part);
        return [.. joined];
    }

    // Widens a reach by the part of a side that lies inside the band.
    private static void Reach(
        (float X, float Y) a,
        (float X, float Y) b,
        float top,
        float bottom,
        ref (float From, float To) reach
    )
    {
        if ((a.Y <= top && b.Y <= top) || (a.Y >= bottom && b.Y >= bottom))
            return;
        float x0 = a.X;
        float x1 = b.X;
        float height = b.Y - a.Y;
        if (height != 0)
        {
            x0 = a.X + (b.X - a.X) * Math.Clamp((top - a.Y) / height, 0, 1);
            x1 = a.X + (b.X - a.X) * Math.Clamp((bottom - a.Y) / height, 0, 1);
        }
        reach = (Math.Min(reach.From, Math.Min(x0, x1)), Math.Max(reach.To, Math.Max(x0, x1)));
    }

    /// <summary>Writes the outlines to a sink at a place.</summary>
    /// <param name="sink">What takes them.</param>
    /// <param name="x">Where the run starts.</param>
    /// <param name="baseline">Its baseline.</param>
    public void WriteTo(IGlyphOutlineSink sink, float x, float baseline)
    {
        ArgumentNullException.ThrowIfNull(sink);
        int next = 0;
        (float X, float Y) Next() => (_points[next].X + x, _points[next++].Y + baseline);
        foreach (Segment segment in _segments)
            switch (segment)
            {
                case Segment.Move:
                    (float startX, float startY) = Next();
                    sink.MoveTo(startX, startY);
                    break;
                case Segment.Line:
                    (float lineX, float lineY) = Next();
                    sink.LineTo(lineX, lineY);
                    break;
                case Segment.Curve:
                    ((float aX, float aY), (float bX, float bY), (float endX, float endY)) = (Next(), Next(), Next());
                    sink.CubicTo(aX, aY, bX, bY, endX, endY);
                    break;
                default:
                    sink.Close();
                    break;
            }
    }
}
