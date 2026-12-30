using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// Colours that change from one circle to another. Every circle between them, and past them where the spread paints, is drawn
/// in its colour, and the later one lies on top; a point no circle reaches stays clear. When both circles are the same, a
/// <see cref="GradientSpread.Pad"/> gradient is its first colour inside and its last one outside, and any other paints
/// nothing.
/// </summary>
public sealed class RadialGradientPaint : GradientPaint
{
    /// <summary>Creates a gradient from a point to the circle around it.</summary>
    /// <param name="center">The centre.</param>
    /// <param name="radius">The circle's radius.</param>
    /// <param name="stops">The colours, at least one; an offset before the one of an earlier stop is moved to it.</param>
    /// <param name="spread">What is painted outside the circle.</param>
    /// <exception cref="ArgumentException">There is no stop.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number is not finite, a radius negative, or a colour out of range.</exception>
    public RadialGradientPaint(
        PointD center,
        double radius,
        IEnumerable<GradientStop> stops,
        GradientSpread spread = GradientSpread.Pad
    )
        : this(center, 0, center, radius, stops, spread) { }

    /// <summary>Creates a gradient from one circle to another.</summary>
    /// <param name="startCenter">The first circle's centre.</param>
    /// <param name="startRadius">The first circle's radius.</param>
    /// <param name="endCenter">The last circle's centre.</param>
    /// <param name="endRadius">The last circle's radius.</param>
    /// <param name="stops">The colours, at least one; an offset before the one of an earlier stop is moved to it.</param>
    /// <param name="spread">What is painted before the first circle and after the last one.</param>
    /// <exception cref="ArgumentException">There is no stop.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A number is not finite, a radius negative, or a colour out of range.</exception>
    public RadialGradientPaint(
        PointD startCenter,
        double startRadius,
        PointD endCenter,
        double endRadius,
        IEnumerable<GradientStop> stops,
        GradientSpread spread = GradientSpread.Pad
    )
        : base(stops, spread)
    {
        StartCenter = Checked(startCenter, nameof(startCenter));
        EndCenter = Checked(endCenter, nameof(endCenter));
        ArgumentOutOfRangeException.ThrowIfNegative(startRadius);
        ArgumentOutOfRangeException.ThrowIfNegative(endRadius);
        StartRadius = Checked(startRadius, nameof(startRadius));
        EndRadius = Checked(endRadius, nameof(endRadius));
    }

    private RadialGradientPaint(IEnumerable<GradientStop> stops, GradientSpread spread, PointD start, PointD end)
        : base(stops, spread)
    {
        StartCenter = Checked(start, nameof(start));
        EndCenter = Checked(end, nameof(end));
    }

    // The radii may be negative: such a circle paints nothing, but others between the two do.
    internal static RadialGradientPaint Unchecked(
        PointD startCenter,
        double startRadius,
        PointD endCenter,
        double endRadius,
        IEnumerable<GradientStop> stops,
        GradientSpread spread
    ) =>
        new(stops, spread, startCenter, endCenter)
        {
            StartRadius = Checked(startRadius, nameof(startRadius)),
            EndRadius = Checked(endRadius, nameof(endRadius)),
        };

    /// <summary>The first circle's centre.</summary>
    public PointD StartCenter { get; }

    /// <summary>The first circle's radius.</summary>
    public double StartRadius { get; private init; }

    /// <summary>The last circle's centre.</summary>
    public PointD EndCenter { get; }

    /// <summary>The last circle's radius.</summary>
    public double EndRadius { get; private init; }

    /// <inheritdoc/>
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        // The circle at t goes through p where |p - c0 - t (c1 - c0)| = r0 + t (r1 - r0): a t^2 - 2 b t + c = 0.
        double cx = EndCenter.X - StartCenter.X,
            cy = EndCenter.Y - StartCenter.Y,
            grow = EndRadius - StartRadius;
        double a = (cx * cx) + (cy * cy) - (grow * grow);
        double scale = (cx * cx) + (cy * cy) + (grow * grow);
        bool same = !(scale > 0);
        bool flat = Math.Abs(a) <= scale * 1e-12;
        PointD first = toPaint.Transform(new PointD(x + 0.5, y + 0.5));
        for (int i = 0; i < pixels.Length; i++)
        {
            double px = first.X + (toPaint.M11 * i) - StartCenter.X,
                py = first.Y + (toPaint.M21 * i) - StartCenter.Y;
            double c = (px * px) + (py * py) - (StartRadius * StartRadius);
            if (same)
            {
                bool paints = Spread == GradientSpread.Pad && EndRadius > 0;
                pixels[i] =
                    !paints ? Vector4.Zero
                    : c < 0 ? ColorBefore
                    : ColorAfter;
                continue;
            }

            double b = (px * cx) + (py * cy) + (StartRadius * grow);
            double larger,
                smaller;
            if (flat)
            {
                larger = smaller = c / (2 * b);
            }
            else
            {
                double root = Math.Sqrt((b * b) - (a * c));
                double t0 = (b - root) / a,
                    t1 = (b + root) / a;
                (smaller, larger) = t0 < t1 ? (t0, t1) : (t1, t0);
            }

            pixels[i] =
                Reaches(larger) ? ColorAt(larger)
                : Reaches(smaller) ? ColorAt(smaller)
                : Vector4.Zero;
        }

        bool Reaches(double t) => StartRadius + (t * grow) >= 0 && Paints(t) && double.IsFinite(t);
    }
}
