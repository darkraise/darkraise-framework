using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Stroking;

// A path being written whose last point can still be moved. Unlike PathBuilder it adds exactly the steps it is told.
internal sealed class OutlineBuffer(int maxPoints)
{
    private readonly List<PathVerb> _verbs = [];
    private readonly List<PointD> _points = [];

    internal int PointCount => _points.Count;

    internal Vector LastPoint
    {
        get => _points.Count == 0 ? default : (Vector)_points[^1];
        set => _points[^1] = value;
    }

    internal void MoveTo(Vector to) => Add(PathVerb.Move, to);

    internal void LineTo(Vector to) => Add(PathVerb.Line, to);

    internal void QuadraticTo(Vector control, Vector to)
    {
        Add(PathVerb.Quadratic, control);
        _points.Add(to);
    }

    internal void CubicTo(Vector control1, Vector control2, Vector to)
    {
        Add(PathVerb.Cubic, control1);
        _points.Add(control2);
        _points.Add(to);
    }

    internal void Close() => _verbs.Add(PathVerb.Close);

    // Part of a circle around a centre, from centre + from; the angle is clockwise when positive.
    internal void Arc(Vector center, Vector from, double angle, double scale, Vector? end = null)
    {
        // One cubic for a quarter circle is off by 0.00027 of the radius, and the error falls with the sixth power.
        double error = Math.Sqrt(from.LengthSquared) * scale * 0.00027 / 0.01;
        double pieces = Math.Abs(angle) / (Math.PI / 2) * Math.Max(1, Math.Pow(error, 1.0 / 6));
        int parts = Math.Max(1, (int)Math.Ceiling(Math.Min(pieces, 4096) - 1e-9));
        (double sin, double cos) = Math.SinCos(angle / parts);
        double k = 4.0 / 3 * Math.Tan(angle / parts / 4);
        for (int i = 1; i <= parts; i++)
        {
            Vector to = (from * cos) + (from.Clockwise * sin);
            CubicTo(
                center + from + (from.Clockwise * k),
                center + to - (to.Clockwise * k),
                i == parts && end is { } last ? last : center + to
            );
            from = to;
        }
    }

    // Adds the segments of a buffer with one contour backwards, from its last point, which is taken as drawn.
    internal void AddReversed(OutlineBuffer other)
    {
        int at = other._points.Count - 1;
        for (int i = other._verbs.Count - 1; i > 0; i--)
        {
            List<PointD> points = other._points;
            switch (other._verbs[i])
            {
                case PathVerb.Line:
                    LineTo(points[at - 1]);
                    at--;
                    break;
                case PathVerb.Quadratic:
                    QuadraticTo(points[at - 1], points[at - 2]);
                    at -= 2;
                    break;
                case PathVerb.Cubic:
                    CubicTo(points[at - 1], points[at - 2], points[at - 3]);
                    at -= 3;
                    break;
            }
        }
    }

    internal bool IsOnePointSince(int first)
    {
        ReadOnlySpan<PointD> points = CollectionsMarshal.AsSpan(_points)[first..];
        return points.Length < 2 || !points.ContainsAnyExcept(points[0]);
    }

    internal void Clear()
    {
        _verbs.Clear();
        _points.Clear();
    }

    internal GraphicsPath ToPath() => _verbs.Count == 0 ? GraphicsPath.Empty : new GraphicsPath([.. _verbs], [.. _points]);

    private void Add(PathVerb verb, Vector point)
    {
        if (_points.Count >= maxPoints)
            throw new ImageLimitExceededException($"The stroke's outline has more than {maxPoints} points.");
        _verbs.Add(verb);
        _points.Add(point);
    }
}
