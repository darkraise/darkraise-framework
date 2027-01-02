using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Text;

/// <summary>A path as a line to go along.</summary>
internal sealed class SvgPathLine
{
    // Between two of these places a curve is almost as fast as its parameter says.
    private const int Parts = 32;

    /// <summary>What a curve takes in memory, in numbers of eight bytes.</summary>
    internal const int CurveSize = 50;

    private readonly List<Curve> _curves = [];

    internal SvgPathLine(GraphicsPath path)
    {
        PointD start = default,
            last = default;
        ReadOnlySpan<PointD> points = path.Points;
        foreach (PathVerb verb in path.Verbs)
        {
            switch (verb)
            {
                case PathVerb.Move:
                    start = last = points[0];
                    points = points[1..];
                    continue;
                case PathVerb.Line:
                    AddLine(points[0]);
                    points = points[1..];
                    break;
                case PathVerb.Quadratic:
                    Add(Between(last, points[0]), Between(points[1], points[0]), points[1]);
                    points = points[2..];
                    break;
                case PathVerb.Cubic:
                    Add(points[0], points[1], points[2]);
                    points = points[3..];
                    break;
                default:
                    AddLine(start);
                    break;
            }
        }

        // The control points of the cubic curve that is the same as a quadratic one.
        static PointD Between(PointD end, PointD control) =>
            new(end.X + ((control.X - end.X) * 2 / 3), end.Y + ((control.Y - end.Y) * 2 / 3));

        void AddLine(PointD to)
        {
            PointD from = last;
            Add(
                new PointD(from.X + ((to.X - from.X) / 3), from.Y + ((to.Y - from.Y) / 3)),
                new PointD(to.X - ((to.X - from.X) / 3), to.Y - ((to.Y - from.Y) / 3)),
                to
            );
        }

        void Add(PointD control1, PointD control2, PointD to)
        {
            var curve = new Curve(last, control1, control2, to, Length);
            last = to;
            if (!(curve.Length > 0 && double.IsFinite(curve.Length)))
                return;
            _curves.Add(curve);
            Length += curve.Length;
        }
    }

    internal double Length { get; private set; }

    /// <summary>The point at a distance from the start, and the direction in degrees there; null beyond the ends.</summary>
    internal (PointD Point, double Angle)? At(double distance)
    {
        if (!(distance >= 0 && distance <= Length) || _curves.Count == 0)
            return null;
        int low = 0,
            high = _curves.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_curves[middle].Start <= distance)
                low = middle;
            else
                high = middle - 1;
        }

        return _curves[low].At(distance - _curves[low].Start);
    }

    private sealed class Curve
    {
        private readonly PointD _from,
            _control1,
            _control2,
            _to;
        private readonly double[] _lengths = new double[Parts + 1];

        internal Curve(PointD from, PointD control1, PointD control2, PointD to, double start)
        {
            (_from, _control1, _control2, _to, Start) = (from, control1, control2, to, start);
            for (int i = 0; i < Parts; i++)
                _lengths[i + 1] = _lengths[i] + Measure((double)i / Parts, (i + 1d) / Parts);
        }

        internal double Start { get; }

        internal double Length => _lengths[Parts];

        internal (PointD, double) At(double distance)
        {
            int part = Array.BinarySearch(_lengths, distance);
            part = Math.Clamp(part < 0 ? ~part - 1 : part, 0, Parts - 1);
            double length = _lengths[part + 1] - _lengths[part];
            double t = (part + (length > 0 ? Math.Clamp((distance - _lengths[part]) / length, 0, 1) : 0)) / Parts;
            double u = 1 - t;
            double a = u * u * u,
                b = 3 * u * u * t,
                c = 3 * u * t * t,
                d = t * t * t;
            var point = new PointD(
                (a * _from.X) + (b * _control1.X) + (c * _control2.X) + (d * _to.X),
                (a * _from.Y) + (b * _control1.Y) + (c * _control2.Y) + (d * _to.Y)
            );
            (double x, double y) = Speed(t);
            // A curve whose control point is its end stands still there.
            if (x == 0 && y == 0)
                (x, y) = Speed(t < 0.5 ? t + 1e-4 : t - 1e-4);
            return (point, Math.Atan2(y, x) * 180 / Math.PI);
        }

        private (double X, double Y) Speed(double t)
        {
            double u = 1 - t,
                a = 3 * u * u,
                b = 6 * u * t,
                c = 3 * t * t;
            return (
                (a * (_control1.X - _from.X)) + (b * (_control2.X - _control1.X)) + (c * (_to.X - _control2.X)),
                (a * (_control1.Y - _from.Y)) + (b * (_control2.Y - _control1.Y)) + (c * (_to.Y - _control2.Y))
            );
        }

        // Gauss's rule with three points.
        private double Measure(double from, double to)
        {
            double middle = (from + to) / 2,
                half = (to - from) / 2,
                side = half * Math.Sqrt(0.6);
            return half * ((5 * Pace(middle - side)) + (8 * Pace(middle)) + (5 * Pace(middle + side))) / 9;

            double Pace(double t)
            {
                (double x, double y) = Speed(t);
                return Math.Sqrt((x * x) + (y * y));
            }
        }
    }
}
