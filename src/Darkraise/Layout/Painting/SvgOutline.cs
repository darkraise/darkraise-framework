using System.Numerics;
using System.Runtime.InteropServices;

namespace Darkraise.Layout.Painting;

/// <summary>
/// The outlines of an svg's shapes as polylines, one after another in one list. Curves are cut finely enough for the scale
/// they are drawn at to stay within a fraction of a pixel. It stops at a number of points, after which
/// <see cref="IsFull"/> says that what it holds is not all.
/// </summary>
internal sealed class SvgOutline(int maxPoints)
{
    private const int MaxSegments = 64;

    // A quarter of a circle as one cubic curve.
    private const float Kappa = 0.5522848f;

    private readonly List<Vector2> _points = [];
    private readonly List<(int Start, bool Closed)> _lines = [];
    private Vector2 _start;
    private Vector2 _last;
    private bool _isOpen;

    internal bool IsFull { get; private set; }

    internal int PointCount => _points.Count;

    // How far a unit of the shape being added reaches in pixels.
    internal float Scale { get; set; } = 1;

    // Where the shape added next starts, among the polylines and among their points.
    internal (int Line, int Point) Mark => (_lines.Count, _points.Count);

    internal ReadOnlySpan<Vector2> Points((int Line, int Point) from, (int Line, int Point) to) =>
        CollectionsMarshal.AsSpan(_points)[from.Point..to.Point];

    /// <summary>
    /// Where a marker may stand, and the directions of the line before it and after it. A line without a length has the
    /// direction (0, 0), as in Chrome.
    /// </summary>
    internal record struct Vertex(Vector2 At, Vector2 In, Vector2 Out, bool HasIn, bool HasOut)
    {
        /// <summary>The way <c>orient="auto"</c> turns a marker here, in degrees.</summary>
        internal readonly float Angle()
        {
            float to = Degrees(Out);
            // A point no line goes to is the end of the way there from the one before it.
            float from = Degrees(In);
            if (HasIn != HasOut || !HasIn)
                return HasOut ? to : from;
            // Where a line doubles back, Chrome's side depends on the order of the two and on their single precision.
            double turn = (double)to - from;
            return (from + to + (turn is >= 180 or < -180 ? 360 : 0)) / 2;
        }

        // MathF.Atan2 rounds the last bit differently from one system to another.
        private static float Degrees(Vector2 way) => (float)Math.Atan2(way.Y, way.X) * (180 / MathF.PI);
    }

    /// <summary>Gets the vertices of the paths and polylines added while it is set.</summary>
    internal List<Vertex>? Vertices { get; set; }

    // The vertex the open subpath starts at.
    private int _firstVertex;

    private void Turn(Vector2 leaves, Vector2 arrives, Vector2 end)
    {
        if (Vertices is not { Count: > 0 } vertices || vertices.Count > maxPoints)
            return;
        ref Vertex last = ref CollectionsMarshal.AsSpan(vertices)[^1];
        if (!last.HasOut)
            (last.Out, last.HasOut) = (leaves, true);
        vertices.Add(new Vertex(end, arrives, default, true, false));
    }

    private static Vector2 FirstOf(Vector2 a, Vector2 b, Vector2 c) =>
        a != default ? a
        : b != default ? b
        : c;

    private void Put(Vector2 point)
    {
        if (_points.Count >= maxPoints || !float.IsFinite(point.X) || !float.IsFinite(point.Y))
        {
            IsFull |= _points.Count >= maxPoints;
            return;
        }
        _points.Add(point);
    }

    internal void MoveTo(Vector2 point)
    {
        if (Vertices is { } vertices && vertices.Count <= maxPoints)
        {
            _firstVertex = vertices.Count;
            vertices.Add(new Vertex(point, point - _last, default, false, false));
        }
        (_start, _last) = (point, point);
        _isOpen = false;
    }

    private void Begin()
    {
        if (_isOpen)
            return;
        _isOpen = true;
        _lines.Add((_points.Count, false));
        Put(_last);
        _start = _last;
    }

    internal void LineTo(Vector2 point)
    {
        Turn(point - _last, point - _last, point);
        Begin();
        Put(point);
        _last = point;
    }

    internal void Close()
    {
        if (Vertices is { Count: > 0 } vertices && vertices.Count <= maxPoints)
        {
            // The last vertex leads back to the first, and both turn about the corner there.
            Vector2 back = _start - _last;
            Turn(back, back, _start);
            Span<Vertex> all = CollectionsMarshal.AsSpan(vertices);
            ref Vertex first = ref all[_firstVertex];
            (first.In, first.HasIn) = (back, true);
            (all[^1].Out, all[^1].HasOut) = (first.Out, true);
            _firstVertex = vertices.Count - 1;
        }
        if (_isOpen)
            CollectionsMarshal.AsSpan(_lines)[^1].Closed = true;
        _isOpen = false;
        _last = _start;
    }

    private int Segments(float length) => Math.Clamp((int)MathF.Sqrt(length * Scale) + 2, 4, MaxSegments);

    internal void CurveTo(Vector2 a, Vector2 b, Vector2 end)
    {
        Vector2 from = _last;
        Turn(FirstOf(a - from, b - from, end - from), FirstOf(end - b, end - a, end - from), end);
        Begin();
        float length = Vector2.Distance(from, a) + Vector2.Distance(a, b) + Vector2.Distance(b, end);
        int count = float.IsFinite(length) ? Segments(length) : 1;
        for (int i = 1; i < count && !IsFull; i++)
        {
            float t = (float)i / count;
            float u = 1 - t;
            Put(u * u * u * from + 3 * u * u * t * a + 3 * u * t * t * b + t * t * t * end);
        }
        Put(end);
        _last = end;
    }

    internal void QuadTo(Vector2 a, Vector2 end)
    {
        Vector2 from = _last;
        CurveTo(from + 2f / 3 * (a - from), end + 2f / 3 * (a - end), end);
    }

    // SVG 2 §B.2.4: the ellipse through both ends, and the part of it the flags choose.
    internal void ArcTo(Vector2 radii, float degrees, bool large, bool sweep, Vector2 end)
    {
        Vector2 from = _last;
        radii = Vector2.Abs(radii);
        if (radii.X == 0 || radii.Y == 0 || from == end)
        {
            LineTo(end);
            return;
        }
        Matrix3x2 turn = Matrix3x2.CreateRotation(SvgReader.Radians(degrees));
        Vector2 half = Vector2.TransformNormal((from - end) / 2, Matrix3x2.CreateRotation(-SvgReader.Radians(degrees)));
        Vector2 unit = half / radii;
        float reach = unit.LengthSquared();
        if (reach > 1)
        {
            radii *= MathF.Sqrt(reach);
            unit = half / radii;
            reach = 1;
        }
        float off = MathF.Sqrt(Math.Max(0, 1 / reach - 1)) * (large == sweep ? -1 : 1);
        var centre = new Vector2(off * unit.Y, -off * unit.X);
        float first = MathF.Atan2(unit.Y - centre.Y, unit.X - centre.X);
        float sweepAngle = MathF.Atan2(-unit.Y - centre.Y, -unit.X - centre.X) - first;
        if (sweep && sweepAngle < 0)
            sweepAngle += MathF.Tau;
        else if (!sweep && sweepAngle > 0)
            sweepAngle -= MathF.Tau;
        Vector2 Along(float angle)
        {
            (float sin, float cos) = MathF.SinCos(angle);
            return Vector2.TransformNormal(new Vector2(-sin, cos) * radii, turn) * MathF.Sign(sweepAngle);
        }
        Turn(Along(first), Along(first + sweepAngle), end);
        Begin();
        Vector2 middle = (from + end) / 2;
        float length = Math.Abs(sweepAngle) * Math.Max(radii.X, radii.Y);
        int count = float.IsFinite(length) ? Segments(length) : 1;
        for (int i = 1; i < count && !IsFull; i++)
        {
            (float sin, float cos) = MathF.SinCos(first + sweepAngle * i / count);
            Put(middle + Vector2.TransformNormal((centre + new Vector2(cos, sin)) * radii, turn));
        }
        Put(end);
        _last = end;
    }

    internal void Ellipse(Vector2 centre, Vector2 radii) => RoundedRect(centre - radii, centre + radii, radii);

    internal void RoundedRect(Vector2 from, Vector2 to, Vector2 radii)
    {
        if (radii.X <= 0 || radii.Y <= 0)
        {
            MoveTo(from);
            LineTo(new Vector2(to.X, from.Y));
            LineTo(to);
            LineTo(new Vector2(from.X, to.Y));
            Close();
            return;
        }
        Vector2 off = radii * (1 - Kappa);
        MoveTo(new Vector2(from.X + radii.X, from.Y));
        LineTo(new Vector2(to.X - radii.X, from.Y));
        CurveTo(new(to.X - off.X, from.Y), new(to.X, from.Y + off.Y), new(to.X, from.Y + radii.Y));
        LineTo(new Vector2(to.X, to.Y - radii.Y));
        CurveTo(new(to.X, to.Y - off.Y), new(to.X - off.X, to.Y), new(to.X - radii.X, to.Y));
        LineTo(new Vector2(from.X + radii.X, to.Y));
        CurveTo(new(from.X + off.X, to.Y), new(from.X, to.Y - off.Y), new(from.X, to.Y - radii.Y));
        LineTo(new Vector2(from.X, from.Y + radii.Y));
        CurveTo(new(from.X, from.Y + off.Y), new(from.X + off.X, from.Y), new(from.X + radii.X, from.Y));
        Close();
    }

    internal void Poly(string? points, bool closed)
    {
        var reader = new SvgReader(points);
        Span<float> v = stackalloc float[2];
        for (bool first = true; !IsFull && reader.TryNumbers(v); first = false)
            if (first)
                MoveTo(new Vector2(v[0], v[1]));
            else
                LineTo(new Vector2(v[0], v[1]));
        if (closed)
            Close();
    }

    /// <summary>Adds a path (SVG 2 §9.3) up to the first command that is not valid, as renderers draw it.</summary>
    internal void Path(string? data)
    {
        var reader = new SvgReader(data);
        Span<float> v = stackalloc float[7];
        char command = '\0';
        char before = '\0';
        Vector2 control = default;
        (_start, _last, _isOpen) = (default, default, false);
        while (!IsFull && reader.Peek() is not '\0' and var next)
        {
            if (char.IsAsciiLetter(next))
                command = reader.Take();
            else if (command is '\0' or 'Z' or 'z')
                return;
            char kind = char.ToUpperInvariant(command);
            if (before == '\0' && kind != 'M')
                return;
            Vector2 origin = kind == command ? default : _last;
            Vector2 At(Span<float> values, int i) => origin + new Vector2(values[i], values[i + 1]);
            switch (kind)
            {
                case 'M':
                    if (!reader.TryNumbers(v[..2]))
                        return;
                    MoveTo(At(v, 0));
                    // More pairs after the first are lines.
                    command = command == 'M' ? 'L' : 'l';
                    break;
                case 'L':
                    if (!reader.TryNumbers(v[..2]))
                        return;
                    LineTo(At(v, 0));
                    break;
                case 'H':
                    if (!reader.TryNumbers(v[..1]))
                        return;
                    LineTo(new Vector2(origin.X + v[0], _last.Y));
                    break;
                case 'V':
                    if (!reader.TryNumbers(v[..1]))
                        return;
                    LineTo(new Vector2(_last.X, origin.Y + v[0]));
                    break;
                case 'C':
                    if (!reader.TryNumbers(v[..6]))
                        return;
                    control = At(v, 2);
                    CurveTo(At(v, 0), control, At(v, 4));
                    break;
                case 'S':
                    if (!reader.TryNumbers(v[..4]))
                        return;
                    Vector2 mirrored = before is 'C' or 'S' ? 2 * _last - control : _last;
                    control = At(v, 0);
                    CurveTo(mirrored, control, At(v, 2));
                    break;
                case 'Q':
                    if (!reader.TryNumbers(v[..4]))
                        return;
                    control = At(v, 0);
                    QuadTo(control, At(v, 2));
                    break;
                case 'T':
                    if (!reader.TryNumbers(v[..2]))
                        return;
                    control = before is 'Q' or 'T' ? 2 * _last - control : _last;
                    QuadTo(control, At(v, 0));
                    break;
                case 'A':
                    if (
                        !reader.TryNumbers(v[..3])
                        || !reader.TryFlag(out bool large)
                        || !reader.TryFlag(out bool sweep)
                        || !reader.TryNumbers(v[3..5])
                    )
                        return;
                    ArcTo(new Vector2(v[0], v[1]), v[2], large, sweep, At(v, 3));
                    break;
                case 'Z':
                    Close();
                    break;
                default:
                    return;
            }
            before = kind;
        }
    }

    /// <summary>Whether the area inside a shape's outline holds a point; an open line is closed for it.</summary>
    internal bool Fills((int Line, int Point) from, (int Line, int Point) to, bool evenOdd, Vector2 p)
    {
        int winding = 0;
        int crossings = 0;
        for (int line = from.Line; line < to.Line; line++)
        {
            ReadOnlySpan<Vector2> points = Line(line, to);
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 a = points[i];
                Vector2 b = points[i + 1 < points.Length ? i + 1 : 0];
                if (a.Y <= p.Y == b.Y <= p.Y)
                    continue;
                bool isDown = b.Y > p.Y;
                if (Cross(b - a, p - a) > 0 != isDown)
                    continue;
                winding += isDown ? 1 : -1;
                crossings++;
            }
        }
        return evenOdd ? (crossings & 1) != 0 : winding != 0;
    }

    /// <summary>Whether a line of a width drawn along a shape's outline holds a point.</summary>
    internal bool Strokes((int Line, int Point) from, (int Line, int Point) to, in SvgPen pen, Vector2 p)
    {
        for (int line = from.Line; line < to.Line; line++)
        {
            ReadOnlySpan<Vector2> points = Line(line, to);
            bool closed = _lines[line].Closed;
            int count = closed ? points.Length : points.Length - 1;
            for (int i = 0; i < count; i++)
            {
                Vector2 a = points[i];
                Vector2 b = points[(i + 1) % points.Length];
                bool isFirst = !closed && i == 0;
                bool isLast = !closed && i == count - 1;
                if (OnSegment(a, b, isFirst, isLast, pen, p))
                    return true;
                if (!isLast && pen.HasMiter && InMiter(a, b, points[(i + 2) % points.Length], pen.Half, p))
                    return true;
            }
        }
        return false;
    }

    internal float Length((int Line, int Point) from, (int Line, int Point) to)
    {
        float length = 0;
        for (int line = from.Line; line < to.Line; line++)
        {
            ReadOnlySpan<Vector2> points = Line(line, to);
            for (int i = 1; i < points.Length; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            if (_lines[line].Closed && points.Length > 0)
                length += Vector2.Distance(points[^1], points[0]);
        }
        return length;
    }

    internal ReadOnlySpan<Vector2> LineOf(int line) => Line(line, Mark);

    private ReadOnlySpan<Vector2> Line(int line, (int Line, int Point) to)
    {
        int end = line + 1 < to.Line ? _lines[line + 1].Start : to.Point;
        return CollectionsMarshal.AsSpan(_points)[_lines[line].Start..end];
    }

    private static bool OnSegment(Vector2 a, Vector2 b, bool isFirst, bool isLast, in SvgPen pen, Vector2 p)
    {
        Vector2 along = b - a;
        float length = along.Length();
        if (length == 0)
            return pen.Cap == SvgCap.Round && Vector2.DistanceSquared(a, p) <= pen.Half * pen.Half;
        along /= length;
        float at = Vector2.Dot(p - a, along);
        if (at >= 0 && at <= length)
            return Math.Abs(Cross(along, p - a)) <= pen.Half;
        // Past an end of the line stands its cap, past any other corner a round join.
        if (pen.Cap != SvgCap.Round && (at < 0 ? isFirst : isLast))
            return pen.Cap == SvgCap.Square
                && at >= -pen.Half
                && at <= length + pen.Half
                && Math.Abs(Cross(along, p - a)) <= pen.Half;
        return Vector2.DistanceSquared(at < 0 ? a : b, p) <= pen.Half * pen.Half;
    }

    // The corner a mitred join adds where two segments meet, unless it would pass the limit, 4 widths.
    private static bool InMiter(Vector2 a, Vector2 b, Vector2 c, float half, Vector2 p)
    {
        Vector2 to = b - a;
        Vector2 onward = c - b;
        float lengths = to.Length() * onward.Length();
        if (lengths == 0 || 1 + Vector2.Dot(to, onward) / lengths < 0.125f)
            return false;
        Vector2 off = p - b;
        to = Vector2.Normalize(to);
        onward = Vector2.Normalize(onward);
        return Vector2.Dot(off, to) >= 0
            && Vector2.Dot(off, onward) <= 0
            && Math.Abs(Cross(to, off)) <= half
            && Math.Abs(Cross(onward, off)) <= half;
    }

    private static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
}

internal enum SvgCap
{
    Butt,
    Round,
    Square,
}

internal readonly record struct SvgPen(float Half, SvgCap Cap, bool HasMiter);
