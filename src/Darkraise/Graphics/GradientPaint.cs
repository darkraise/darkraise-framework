using System.Collections.Immutable;
using System.Numerics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics;

/// <summary>
/// Colours that change along a parameter. Between two stops the colour and the alpha change evenly, before they are
/// multiplied; of two stops at one place the later one starts there.
/// </summary>
public abstract class GradientPaint : Paint
{
    private readonly ColorRamp _ramp;

    private protected GradientPaint(IEnumerable<GradientStop> stops, GradientSpread spread)
    {
        ArgumentNullException.ThrowIfNull(stops);
        if (spread is < GradientSpread.Pad or > GradientSpread.PadEnd)
            throw new ArgumentOutOfRangeException(nameof(spread), spread, "The spread is one of the enumeration's values.");
        Stops = [.. stops];
        Spread = spread;
        _ramp = new ColorRamp(Stops.AsSpan());
    }

    /// <summary>The colours, as they were given.</summary>
    public ImmutableArray<GradientStop> Stops { get; }

    /// <summary>What is painted before the start and after the end.</summary>
    public GradientSpread Spread { get; }

    // Whether the gradient paints anything at a parameter outside 0 to 1.
    private protected bool Paints(double t) =>
        Spread switch
        {
            GradientSpread.None => t is >= 0 and <= 1,
            GradientSpread.PadStart => t <= 1,
            GradientSpread.PadEnd => t >= 0,
            _ => !double.IsNaN(t),
        };

    private protected Vector4 ColorAt(double t)
    {
        if (!Paints(t))
            return Vector4.Zero;
        if (t is < 0 or > 1)
        {
            switch (Spread)
            {
                case GradientSpread.Repeat:
                    t -= Math.Floor(t);
                    break;
                case GradientSpread.Reflect:
                    t = Math.Abs(t - (2 * Math.Floor((t + 1) / 2)));
                    break;
                default:
                    // Not the colour at 0, which is another one when several stops lie there.
                    return t < 0 ? _ramp.First : _ramp.Last;
            }
        }

        return _ramp.At((float)t);
    }

    // Colours without a place of their own: two points that are one, or two circles.
    private protected Vector4 ColorBefore => _ramp.First;

    private protected Vector4 ColorAfter => _ramp.Last;

    private protected static double Checked(double value, string name) =>
        double.IsFinite(value) ? value : throw new ArgumentOutOfRangeException(name, value, "The value is a finite number.");

    private protected static PointD Checked(PointD point, string name)
    {
        Checked(point.X, name);
        Checked(point.Y, name);
        return point;
    }
}
