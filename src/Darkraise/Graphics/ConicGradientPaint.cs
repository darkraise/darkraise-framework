using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>Colours that change with the angle around a point.</summary>
public sealed class ConicGradientPaint : GradientPaint
{
    /// <summary>Creates the paint.</summary>
    /// <param name="center">The point in the middle.</param>
    /// <param name="stops">The colours, at least one; an offset before the one of an earlier stop is moved to it.</param>
    /// <param name="startAngle">The angle the gradient starts at, in radians clockwise from the x axis.</param>
    /// <param name="endAngle">The angle it ends at, more than <paramref name="startAngle"/>.</param>
    /// <param name="spread">
    /// What is painted at the angles from 0 up to the start, and from the end up to a full turn. A full turn from any other
    /// start than 0 takes <see cref="GradientSpread.Repeat"/>.
    /// </param>
    /// <exception cref="ArgumentException">There is no stop.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A number is not finite, the end is not after the start, or a colour is out of range.
    /// </exception>
    public ConicGradientPaint(
        PointD center,
        IEnumerable<GradientStop> stops,
        double startAngle = 0,
        double endAngle = 2 * Math.PI,
        GradientSpread spread = GradientSpread.Pad
    )
        : base(stops, spread)
    {
        Center = Checked(center, nameof(center));
        StartAngle = Checked(startAngle, nameof(startAngle));
        EndAngle = Checked(endAngle, nameof(endAngle));
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(endAngle, startAngle);
    }

    /// <summary>The point in the middle.</summary>
    public PointD Center { get; }

    /// <summary>The angle the gradient starts at, in radians clockwise from the x axis.</summary>
    public double StartAngle { get; }

    /// <summary>The angle the gradient ends at.</summary>
    public double EndAngle { get; }

    /// <inheritdoc/>
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        PointD first = toPaint.Transform(new PointD(x + 0.5, y + 0.5));
        for (int i = 0; i < pixels.Length; i++)
        {
            double angle = Math.Atan2(first.Y + (toPaint.M21 * i) - Center.Y, first.X + (toPaint.M11 * i) - Center.X);
            if (angle < 0)
                angle += 2 * Math.PI;
            pixels[i] = ColorAt((angle - StartAngle) / (EndAngle - StartAngle));
        }
    }
}
