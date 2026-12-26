using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

internal static class SvgBoxes
{
    internal static bool IsNothing(this in Box box) => !(box.Left <= box.Right && box.Top <= box.Bottom);

    internal static bool HasArea(this in Box box) =>
        box.Right > box.Left
        && box.Bottom > box.Top
        && double.IsFinite(box.Right - box.Left)
        && double.IsFinite(box.Bottom - box.Top);

    internal static RectD ToRect(this in Box box) => new(box.Left, box.Top, box.Right - box.Left, box.Bottom - box.Top);

    internal static Box ToBox(this RectD rectangle) =>
        new(rectangle.X, rectangle.Y, rectangle.X + rectangle.Width, rectangle.Y + rectangle.Height);

    internal static bool HasArea(this RectD rectangle) => rectangle.ToBox().HasArea();

    internal static Box Transform(this in Box box, in Matrix3x2D matrix) => box.IsNothing() ? box : Box.Of(box.ToRect(), matrix);

    /// <summary>The matrix from the unit square to a box, which the units <c>objectBoundingBox</c> are measured in.</summary>
    internal static Matrix3x2D UnitTo(RectD box) => new(box.Width, 0, 0, box.Height, box.X, box.Y);

    /// <summary>The smallest box around a path; its curves count, their control points do not.</summary>
    internal static Box Of(GraphicsPath path)
    {
        Box box = Box.Nothing;
        ReadOnlySpan<PointD> points = path.Points;
        int next = 0;
        PointD at = default;
        foreach (PathVerb verb in path.Verbs)
        {
            switch (verb)
            {
                case PathVerb.Move or PathVerb.Line:
                    at = points[next++];
                    break;
                case PathVerb.Quadratic:
                    PointD control = points[next],
                        end = points[next + 1];
                    AddTurn(ref box, at, control, end, Turn(at.X, control.X, end.X));
                    AddTurn(ref box, at, control, end, Turn(at.Y, control.Y, end.Y));
                    at = end;
                    next += 2;
                    break;
                case PathVerb.Cubic:
                    AddCubic(ref box, at, points[next], points[next + 1], points[next + 2]);
                    at = points[next + 2];
                    next += 3;
                    break;
                default:
                    continue;
            }

            Add(ref box, at);
        }

        return box;
    }

    private static void Add(ref Box box, PointD at) => box = box.Union(new Box(at.X, at.Y, at.X, at.Y));

    private static double Turn(double from, double control, double to) => (from - control) / (from - (2 * control) + to);

    private static void AddTurn(ref Box box, PointD from, PointD control, PointD to, double t)
    {
        if (!(t > 0 && t < 1))
            return;
        double u = 1 - t;
        Add(
            ref box,
            new PointD(
                (u * u * from.X) + (2 * u * t * control.X) + (t * t * to.X),
                (u * u * from.Y) + (2 * u * t * control.Y) + (t * t * to.Y)
            )
        );
    }

    private static void AddCubic(ref Box box, PointD p0, PointD p1, PointD p2, PointD p3)
    {
        Span<double> turns = stackalloc double[4];
        int count = Turns(p0.X, p1.X, p2.X, p3.X, turns);
        count += Turns(p0.Y, p1.Y, p2.Y, p3.Y, turns[count..]);
        foreach (double t in turns[..count])
        {
            double u = 1 - t,
                a = u * u * u,
                b = 3 * u * u * t,
                c = 3 * u * t * t,
                d = t * t * t;
            Add(
                ref box,
                new PointD((a * p0.X) + (b * p1.X) + (c * p2.X) + (d * p3.X), (a * p0.Y) + (b * p1.Y) + (c * p2.Y) + (d * p3.Y))
            );
        }
    }

    // Where the derivative of one coordinate of a cubic is zero inside the curve.
    private static int Turns(double p0, double p1, double p2, double p3, Span<double> turns)
    {
        double a = p3 - (3 * p2) + (3 * p1) - p0,
            b = 2 * (p2 - (2 * p1) + p0),
            c = p1 - p0;
        int count = 0;
        if (Math.Abs(a) < 1e-12)
        {
            Keep(-c / b, turns);
            return count;
        }

        double root = Math.Sqrt((b * b) - (4 * a * c));
        double q = -0.5 * (b + Math.CopySign(root, b));
        Keep(q / a, turns);
        Keep(c / q, turns);
        return count;

        void Keep(double t, Span<double> kept)
        {
            if (t > 0 && t < 1)
                kept[count++] = t;
        }
    }

    internal static RectI Grow(this RectI area, int by) =>
        new(area.X - by, area.Y - by, area.Width + (2 * by), area.Height + (2 * by));
}
