using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// Colours that change along a line and are the same across it. When both ends are one point, a
/// <see cref="GradientSpread.Pad"/> gradient is its last colour everywhere and any other paints nothing.
/// </summary>
public sealed class LinearGradientPaint : GradientPaint
{
    /// <summary>Creates the paint.</summary>
    /// <param name="start">Where the gradient starts.</param>
    /// <param name="end">Where it ends.</param>
    /// <param name="stops">The colours, at least one; an offset before the one of an earlier stop is moved to it.</param>
    /// <param name="spread">What is painted before the start and after the end.</param>
    /// <exception cref="ArgumentException">There is no stop.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number is not finite, or a colour out of range.</exception>
    public LinearGradientPaint(
        PointD start,
        PointD end,
        IEnumerable<GradientStop> stops,
        GradientSpread spread = GradientSpread.Pad
    )
        : base(stops, spread)
    {
        Start = Checked(start, nameof(start));
        End = Checked(end, nameof(end));
    }

    /// <summary>Where the gradient starts.</summary>
    public PointD Start { get; }

    /// <summary>Where the gradient ends.</summary>
    public PointD End { get; }

    /// <inheritdoc/>
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        double dx = End.X - Start.X,
            dy = End.Y - Start.Y;
        double length = (dx * dx) + (dy * dy);
        if (!(length > 0))
        {
            pixels.Fill(Spread == GradientSpread.Pad ? ColorAfter : Vector4.Zero);
            return;
        }

        (dx, dy) = (dx / length, dy / length);
        PointD first = toPaint.Transform(new PointD(x + 0.5, y + 0.5));
        double t = ((first.X - Start.X) * dx) + ((first.Y - Start.Y) * dy);
        double step = (toPaint.M11 * dx) + (toPaint.M21 * dy);
        if (step == 0)
        {
            pixels.Fill(ColorAt(t));
            return;
        }

        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = ColorAt(t + (step * i));
    }
}
