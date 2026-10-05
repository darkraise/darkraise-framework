using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Develop;

/// <summary>Where a rendered pixel sits for the vignette: the level it was rendered at, the map from
/// full-resolution source positions to the document, and the crop frame in document coordinates.</summary>
internal readonly record struct VignettePlacement(
    int Level,
    Matrix3x2D SourceToDocument,
    RectD Frame
);

/// <summary>
/// Post-crop vignetting's shape (spec §3.6): a superellipse in the crop frame whose roundness runs from
/// a rounded rectangle through the inscribed ellipse to the circle of equal area, with a smoothstep
/// falloff placed by Midpoint and widened by Feather. The constants are starting values for the owner
/// review.
/// </summary>
internal sealed class VignetteStage
{
    internal VignetteStage(VignetteSettings s)
    {
        Amount = (float)(s.Amount / 100);
        Highlights = (float)(s.Highlights / 100);
        _roundness = s.Roundness / 100;
        _exponent = 2 + 8 * Math.Max(0, -_roundness);
        double m = 0.4 + 0.8 * (s.Midpoint / 100);
        double w = 0.05 + 0.95 * (s.Feather / 100);
        _lo = Math.Max(0, m - w / 2);
        _hi = m + w / 2;
    }

    private readonly double _roundness;
    private readonly double _exponent;
    private readonly double _lo;
    private readonly double _hi;

    internal float Amount { get; }
    internal float Highlights { get; }

    internal float Mask(double x, double y, RectD frame)
    {
        double a = frame.Width / 2,
            b = frame.Height / 2;
        double cx = frame.X + a,
            cy = frame.Y + b;
        if (_roundness > 0)
        {
            double r = Math.Sqrt(a * b);
            a += (r - a) * _roundness;
            b += (r - b) * _roundness;
        }
        double u = Math.Abs(x - cx) / a,
            v = Math.Abs(y - cy) / b;
        double delta =
            _exponent == 2
                ? Math.Sqrt(u * u + v * v)
                : Math.Pow(Math.Pow(u, _exponent) + Math.Pow(v, _exponent), 1 / _exponent);
        return (float)SmoothStep(_lo, _hi, delta);
    }

    internal static double SmoothStep(double lo, double hi, double x)
    {
        double t = Math.Clamp((x - lo) / (hi - lo), 0, 1);
        return t * t * (3 - 2 * t);
    }
}
