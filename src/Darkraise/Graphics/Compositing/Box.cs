using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

// A box whose edges may be infinitely far out.
internal readonly record struct Box(double Left, double Top, double Right, double Bottom)
{
    internal static Box Nothing { get; } =
        new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);

    internal static Box Everything { get; } =
        new(double.NegativeInfinity, double.NegativeInfinity, double.PositiveInfinity, double.PositiveInfinity);

    // The box around a rectangle that a matrix has turned.
    internal static Box Of(RectD area, in Matrix3x2D matrix)
    {
        Box box = Nothing;
        for (int corner = 0; corner < 4; corner++)
        {
            double x = area.X + (corner % 2 * area.Width),
                y = area.Y + (corner / 2 * area.Height);
            PointD at = matrix.Transform(new PointD(x, y));
            box = box.Union(new Box(at.X, at.Y, at.X, at.Y));
        }

        return box;
    }

    internal Box Union(in Box other) =>
        new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    // Two boxes apart leave one whose edges are the wrong way round, which a union must not take in.
    internal Box Intersect(in Box other)
    {
        var box = new Box(
            Math.Max(Left, other.Left),
            Math.Max(Top, other.Top),
            Math.Min(Right, other.Right),
            Math.Min(Bottom, other.Bottom)
        );
        return box.Left <= box.Right && box.Top <= box.Bottom ? box : Nothing;
    }
}
