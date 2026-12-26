using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

// One line or curve of a path, with 2, 3 or 4 points.
internal readonly struct Segment(PointD p0, PointD p1, PointD p2, PointD p3, int count)
{
    internal PointD Start => p0;

    internal PointD End =>
        count switch
        {
            2 => p1,
            3 => p2,
            _ => p3,
        };

    internal bool IsLine => count == 2;

    internal PointD At(double t)
    {
        if (t <= 0)
            return Start;
        if (t >= 1)
            return End;
        double s = 1 - t;
        return count switch
        {
            2 => new((s * p0.X) + (t * p1.X), (s * p0.Y) + (t * p1.Y)),
            3 => new((s * s * p0.X) + (2 * s * t * p1.X) + (t * t * p2.X), (s * s * p0.Y) + (2 * s * t * p1.Y) + (t * t * p2.Y)),
            _ => new(
                (s * s * s * p0.X) + (3 * s * s * t * p1.X) + (3 * s * t * t * p2.X) + (t * t * t * p3.X),
                (s * s * s * p0.Y) + (3 * s * s * t * p1.Y) + (3 * s * t * t * p2.Y) + (t * t * t * p3.Y)
            ),
        };
    }

    // The places between 0 and 1 where the curve turns back in x or in y, so that between them it runs one way in both.
    internal void AddTurns(List<double> turns)
    {
        if (count == 3)
        {
            Linear(p1.X - p0.X, p2.X - p1.X);
            Linear(p1.Y - p0.Y, p2.Y - p1.Y);
        }
        else if (count == 4)
        {
            Quadratic(p1.X - p0.X, p2.X - p1.X, p3.X - p2.X);
            Quadratic(p1.Y - p0.Y, p2.Y - p1.Y, p3.Y - p2.Y);
        }

        void Linear(double a, double b) => Add(a / (a - b));

        // Where a s^2 + 2 b s t + c t^2 is 0.
        void Quadratic(double a, double b, double c)
        {
            double square = a - (2 * b) + c,
                half = b - a,
                root = Math.Sqrt((half * half) - (square * a));
            double q = -(half + Math.CopySign(root, half));
            Add(q / square);
            Add(a / q);
        }

        void Add(double t)
        {
            if (t is > 0 and < 1)
                turns.Add(t);
        }
    }

    // Writes the part from one place to another, which may lie before it, with ends of its own.
    internal void Write(double from, double to, PointD start, PointD end, PathBuilder path)
    {
        if (count == 2)
        {
            path.LineTo(end.X, end.Y);
            return;
        }

        if (from == 0 && to == 1 && start == Start && end == End)
        {
            _ = count == 3 ? path.QuadraticTo(p1.X, p1.Y, end.X, end.Y) : path.CubicTo(p1.X, p1.Y, p2.X, p2.Y, end.X, end.Y);
            return;
        }

        if (count == 3)
        {
            PointD control = Between(Between(p0, p1, from), Between(p1, p2, from), to);
            path.QuadraticTo(control.X, control.Y, end.X, end.Y);
            return;
        }

        PointD first = Blossom(from, from, to),
            second = Blossom(from, to, to);
        path.CubicTo(first.X, first.Y, second.X, second.Y, end.X, end.Y);
    }

    // How far to the side of a line through a point the control points of a part lie, and so all of the part.
    internal (double Low, double High) Across(double from, double to, PointD origin, double x, double y)
    {
        double low = Side(At(from)),
            high = low;
        Add(At(to));
        if (count == 3)
        {
            Add(Between(Between(p0, p1, from), Between(p1, p2, from), to));
        }
        else if (count == 4)
        {
            Add(Blossom(from, from, to));
            Add(Blossom(from, to, to));
        }

        return (low, high);

        double Side(PointD point) => (x * (point.Y - origin.Y)) - (y * (point.X - origin.X));

        void Add(PointD point)
        {
            double side = Side(point);
            (low, high) = (Math.Min(low, side), Math.Max(high, side));
        }
    }

    private PointD Blossom(double r, double s, double t)
    {
        PointD a = Between(p0, p1, r),
            b = Between(p1, p2, r),
            c = Between(p2, p3, r);
        return Between(Between(a, b, s), Between(b, c, s), t);
    }

    private static PointD Between(PointD a, PointD b, double t) => new(a.X + ((b.X - a.X) * t), a.Y + ((b.Y - a.Y) * t));
}
