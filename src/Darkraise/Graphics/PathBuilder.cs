using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// Collects contours into a <see cref="GraphicsPath"/>. Every method but <see cref="ToPath"/> returns the builder. A segment
/// after <see cref="Close"/> starts a new contour at the closed one's first point; a segment before any
/// <see cref="MoveTo"/> throws <see cref="InvalidOperationException"/>.
/// </summary>
public sealed class PathBuilder
{
    // The control distance of a cubic that follows a quarter circle: 4/3 (sqrt(2) - 1).
    private const double QuarterCircle = 0.5522847498307936;

    // An arc of less, in radians, is nearer to its chord than its points are to where they should be.
    private const double ShortestSweep = 1e-8;

    private readonly List<PathVerb> _verbs = [];
    private readonly List<PointD> _points = [];
    private PointD _start;
    private PointD _current;
    private bool _open;
    private bool _hasStart;

    /// <summary>The end of the last segment, or null before the first contour.</summary>
    public PointD? CurrentPoint => _hasStart ? _current : null;

    internal int PointCount => _points.Count;

    /// <summary>Starts a contour. A contour with no segment is dropped when the next one starts.</summary>
    /// <param name="x">The x coordinate of its first point.</param>
    /// <param name="y">The y coordinate of its first point.</param>
    public PathBuilder MoveTo(double x, double y)
    {
        _start = _current = new PointD(x, y);
        _hasStart = true;
        if (_verbs.Count > 0 && _verbs[^1] == PathVerb.Move)
        {
            _points[^1] = _start;
        }
        else
        {
            _verbs.Add(PathVerb.Move);
            _points.Add(_start);
        }

        _open = true;
        return this;
    }

    /// <summary>Adds a straight line.</summary>
    /// <param name="x">The x coordinate of its end.</param>
    /// <param name="y">The y coordinate of its end.</param>
    public PathBuilder LineTo(double x, double y)
    {
        Begin(PathVerb.Line);
        return End(x, y);
    }

    /// <summary>Adds a quadratic Bézier curve.</summary>
    /// <param name="controlX">The x coordinate of the control point.</param>
    /// <param name="controlY">The y coordinate of the control point.</param>
    /// <param name="x">The x coordinate of its end.</param>
    /// <param name="y">The y coordinate of its end.</param>
    public PathBuilder QuadraticTo(double controlX, double controlY, double x, double y)
    {
        Begin(PathVerb.Quadratic);
        _points.Add(new PointD(controlX, controlY));
        return End(x, y);
    }

    /// <summary>Adds a cubic Bézier curve.</summary>
    /// <param name="control1X">The x coordinate of the first control point.</param>
    /// <param name="control1Y">The y coordinate of the first control point.</param>
    /// <param name="control2X">The x coordinate of the second control point.</param>
    /// <param name="control2Y">The y coordinate of the second control point.</param>
    /// <param name="x">The x coordinate of its end.</param>
    /// <param name="y">The y coordinate of its end.</param>
    public PathBuilder CubicTo(double control1X, double control1Y, double control2X, double control2Y, double x, double y)
    {
        Begin(PathVerb.Cubic);
        _points.Add(new PointD(control1X, control1Y));
        _points.Add(new PointD(control2X, control2Y));
        return End(x, y);
    }

    /// <summary>
    /// Adds an elliptical arc to a point, as SVG's <c>A</c> command defines it: radii too small to reach the point are scaled
    /// up, and a zero radius draws a line.
    /// </summary>
    /// <param name="radiusX">The ellipse's radius along its own x axis.</param>
    /// <param name="radiusY">The ellipse's radius along its own y axis.</param>
    /// <param name="rotation">The angle from the x axis to the ellipse's x axis, in radians, clockwise.</param>
    /// <param name="largeArc">Whether to take the arc of more than half a turn.</param>
    /// <param name="clockwise">Whether the arc runs clockwise.</param>
    /// <param name="x">The x coordinate of its end.</param>
    /// <param name="y">The y coordinate of its end.</param>
    public PathBuilder ArcTo(double radiusX, double radiusY, double rotation, bool largeArc, bool clockwise, double x, double y)
    {
        RequireStart();
        PointD from = _current;
        double rx = Math.Abs(radiusX),
            ry = Math.Abs(radiusY);
        if (from.X == x && from.Y == y)
            return this;
        if (!(rx > 0) || !(ry > 0) || !double.IsFinite(rx) || !double.IsFinite(ry) || !double.IsFinite(rotation))
            return LineTo(x, y);

        // SVG 1.1, implementation note F.6.5: from two points to a centre.
        (double sin, double cos) = Math.SinCos(rotation);
        double halfX = (from.X - x) / 2,
            halfY = (from.Y - y) / 2;
        double x1 = ((cos * halfX) + (sin * halfY)) / rx,
            y1 = ((cos * halfY) - (sin * halfX)) / ry;
        double distance = (x1 * x1) + (y1 * y1);
        if (!double.IsFinite(distance) || distance == 0)
            return LineTo(x, y);
        double centerScale = 0;
        if (distance > 1)
        {
            double grow = Math.Sqrt(distance);
            rx *= grow;
            ry *= grow;
            x1 /= grow;
            y1 /= grow;
        }
        else
        {
            centerScale = Math.Sqrt((1 - distance) / distance);
        }

        if (largeArc == clockwise)
            centerScale = -centerScale;
        double cx = centerScale * y1,
            cy = -centerScale * x1;
        double start = Math.Atan2(y1 - cy, x1 - cx);
        double sweep = Math.Atan2(-y1 - cy, -x1 - cx) - start;
        if (clockwise && sweep <= 0)
            sweep += 2 * Math.PI;
        else if (!clockwise && sweep >= 0)
            sweep -= 2 * Math.PI;
        // On a huge ellipse the two angles are one but for their rounding, which can put them in the wrong order.
        double turn = Math.Abs(sweep);
        if (!largeArc && (turn < ShortestSweep || turn > 1.5 * Math.PI))
            return LineTo(x, y);
        if (largeArc && turn < Math.PI / 2)
            sweep += Math.CopySign(2 * Math.PI, sweep);

        var toEllipse = new Matrix3x2D(
            cos * rx,
            -sin * ry,
            sin * rx,
            cos * ry,
            (from.X + x) / 2 + (cos * rx * cx) - (sin * ry * cy),
            (from.Y + y) / 2 + (sin * rx * cx) + (cos * ry * cy)
        );
        AddUnitArc(toEllipse, start, sweep, new PointD(x, y));
        return this;
    }

    /// <summary>
    /// Adds an arc of an ellipse whose axes are the picture's. A line joins the current point to the arc's start; without
    /// one, the arc starts a contour.
    /// </summary>
    /// <param name="center">The ellipse's centre.</param>
    /// <param name="radiusX">The horizontal radius.</param>
    /// <param name="radiusY">The vertical radius.</param>
    /// <param name="startAngle">Where the arc starts, in radians clockwise from the x axis.</param>
    /// <param name="sweepAngle">How far it runs, in radians, clockwise when positive; more than a full turn draws one turn.</param>
    public PathBuilder AddArc(PointD center, double radiusX, double radiusY, double startAngle, double sweepAngle)
    {
        double sweep = Math.Clamp(sweepAngle, -2 * Math.PI, 2 * Math.PI);
        var matrix = new Matrix3x2D(radiusX, 0, 0, radiusY, center.X, center.Y);
        PointD start = matrix.Transform(OnUnitCircle(startAngle));
        if (!_open)
            MoveTo(start.X, start.Y);
        else if (_current != start)
            LineTo(start.X, start.Y);
        AddUnitArc(matrix, startAngle, sweep, matrix.Transform(OnUnitCircle(startAngle + sweep)));
        return this;
    }

    /// <summary>Joins the contour's last point to its first; without an open contour it does nothing.</summary>
    public PathBuilder Close()
    {
        if (!_open)
            return this;
        _verbs.Add(PathVerb.Close);
        _open = false;
        _current = _start;
        return this;
    }

    /// <summary>Adds a closed rectangle, clockwise from its top left corner.</summary>
    /// <param name="rectangle">The rectangle.</param>
    public PathBuilder AddRectangle(RectD rectangle)
    {
        double right = rectangle.X + rectangle.Width,
            bottom = rectangle.Y + rectangle.Height;
        return MoveTo(rectangle.X, rectangle.Y)
            .LineTo(right, rectangle.Y)
            .LineTo(right, bottom)
            .LineTo(rectangle.X, bottom)
            .Close();
    }

    /// <summary>Adds a closed ellipse, clockwise from its rightmost point.</summary>
    /// <param name="bounds">The rectangle the ellipse touches.</param>
    public PathBuilder AddEllipse(RectD bounds) => AddRoundedRectangle(bounds, bounds.Width / 2, bounds.Height / 2);

    /// <summary>Adds a closed rectangle with rounded corners, clockwise.</summary>
    /// <param name="rectangle">The rectangle.</param>
    /// <param name="radiusX">The corners' horizontal radius, at most half the width.</param>
    /// <param name="radiusY">The corners' vertical radius, at most half the height.</param>
    public PathBuilder AddRoundedRectangle(RectD rectangle, double radiusX, double radiusY)
    {
        double rx = Math.Min(Math.Abs(radiusX), Math.Abs(rectangle.Width) / 2),
            ry = Math.Min(Math.Abs(radiusY), Math.Abs(rectangle.Height) / 2);
        if (!(rx > 0) || !(ry > 0))
            return AddRectangle(rectangle);
        double left = Math.Min(rectangle.X, rectangle.X + rectangle.Width),
            top = Math.Min(rectangle.Y, rectangle.Y + rectangle.Height);
        double right = left + Math.Abs(rectangle.Width),
            bottom = top + Math.Abs(rectangle.Height);
        double kx = rx * (1 - QuarterCircle),
            ky = ry * (1 - QuarterCircle);
        bool flat = rx * 2 < right - left,
            tall = ry * 2 < bottom - top;

        MoveTo(right, bottom - ry).CubicTo(right, bottom - ky, right - kx, bottom, right - rx, bottom);
        if (flat)
            LineTo(left + rx, bottom);
        CubicTo(left + kx, bottom, left, bottom - ky, left, bottom - ry);
        if (tall)
            LineTo(left, top + ry);
        CubicTo(left, top + ky, left + kx, top, left + rx, top);
        if (flat)
            LineTo(right - rx, top);
        CubicTo(right - kx, top, right, top + ky, right, tall ? top + ry : bottom - ry);
        return Close();
    }

    /// <summary>Adds the contours of a path, moved by a matrix.</summary>
    /// <param name="path">The path.</param>
    /// <param name="matrix">The matrix.</param>
    public PathBuilder AddPath(GraphicsPath path, Matrix3x2D matrix)
    {
        ArgumentNullException.ThrowIfNull(path);
        int next = 0;
        foreach (PathVerb verb in path.Verbs)
        {
            ReadOnlySpan<PointD> points = path.Points[next..];
            PointD a = verb == PathVerb.Close ? default : matrix.Transform(points[0]);
            switch (verb)
            {
                case PathVerb.Move:
                    MoveTo(a.X, a.Y);
                    next++;
                    break;
                case PathVerb.Line:
                    LineTo(a.X, a.Y);
                    next++;
                    break;
                case PathVerb.Quadratic:
                    PointD end = matrix.Transform(points[1]);
                    QuadraticTo(a.X, a.Y, end.X, end.Y);
                    next += 2;
                    break;
                case PathVerb.Cubic:
                    PointD b = matrix.Transform(points[1]),
                        c = matrix.Transform(points[2]);
                    CubicTo(a.X, a.Y, b.X, b.Y, c.X, c.Y);
                    next += 3;
                    break;
                default:
                    Close();
                    break;
            }
        }

        return this;
    }

    /// <summary>The contours added so far as a path; the builder can be used further.</summary>
    public GraphicsPath ToPath()
    {
        int verbs = _verbs.Count,
            points = _points.Count;
        if (verbs > 0 && _verbs[^1] == PathVerb.Move)
        {
            verbs--;
            points--;
        }

        return verbs == 0
            ? GraphicsPath.Empty
            : new GraphicsPath(
                CollectionsMarshal.AsSpan(_verbs)[..verbs].ToArray(),
                CollectionsMarshal.AsSpan(_points)[..points].ToArray()
            );
    }

    private static PointD OnUnitCircle(double angle)
    {
        (double sin, double cos) = Math.SinCos(angle);
        return new PointD(cos, sin);
    }

    private void AddUnitArc(in Matrix3x2D matrix, double start, double sweep, PointD end)
    {
        int parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2) - 1e-9));
        double step = sweep / parts;
        double k = 4.0 / 3.0 * Math.Tan(step / 4);
        PointD from = OnUnitCircle(start);
        for (int i = 1; i <= parts; i++)
        {
            PointD to = OnUnitCircle(start + (step * i));
            PointD a = matrix.Transform(new PointD(from.X - (k * from.Y), from.Y + (k * from.X)));
            PointD b = matrix.Transform(new PointD(to.X + (k * to.Y), to.Y - (k * to.X)));
            PointD c = i == parts ? end : matrix.Transform(to);
            CubicTo(a.X, a.Y, b.X, b.Y, c.X, c.Y);
            from = to;
        }
    }

    private void RequireStart()
    {
        if (!_hasStart)
            throw new InvalidOperationException("A path's first contour starts with MoveTo.");
    }

    private void Begin(PathVerb verb)
    {
        RequireStart();
        if (!_open)
            MoveTo(_start.X, _start.Y);
        _verbs.Add(verb);
    }

    private PathBuilder End(double x, double y)
    {
        _current = new PointD(x, y);
        _points.Add(_current);
        return this;
    }
}
