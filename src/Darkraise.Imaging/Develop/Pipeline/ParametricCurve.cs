using Darkraise.Imaging.Adjustments;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// The parametric tone curve: the identity bent region by region. The split points divide [0,1] into
/// Shadows, Darks, Lights and Highlights; each slider adds a sin² bump confined to its own region, zero
/// with zero slope at both of the region's edges, so black and white are fixed and neighbouring regions
/// never overlap.
/// </summary>
internal static class ParametricCurve
{
    /// <summary>
    /// A bump's amplitude at ±100, as a fraction of its region's width. TUNING POINT for the owner
    /// review. Its ceiling is not a taste: the curve's slope inside a region is
    /// <c>1 ± RegionGain·π</c> at worst, so any value at or above 1/π (about 0.318) lets a full
    /// negative slider make the curve non-monotone.
    /// </summary>
    internal const double RegionGain = 0.3;

    internal static double Evaluate(ToneCurveSettings t, double x)
    {
        double s1 = t.ShadowSplit / 100,
            s2 = t.MidtoneSplit / 100,
            s3 = t.HighlightSplit / 100;
        double y =
            x
            + Bump(x, 0, s1, t.Shadows)
            + Bump(x, s1, s2, t.Darks)
            + Bump(x, s2, s3, t.Lights)
            + Bump(x, s3, 1, t.Highlights);
        return System.Math.Clamp(y, 0, 1);
    }

    /// <summary>The parametric curve with the composite point curve applied to its output, as one table,
    /// or null when both are identity.</summary>
    internal static float[]? BuildMaster(ToneCurveSettings t, int size)
    {
        float[]? composite =
            t.Composite is { } c && !c.IsIdentity ? CubicSpline.BuildLut(c.Points, size) : null;
        bool parametric = !t.IsParametricIdentity;
        if (!parametric && composite is null)
            return null;

        var lut = new float[size];
        for (int i = 0; i < size; i++)
        {
            double x = (double)i / (size - 1);
            float y = (float)(parametric ? Evaluate(t, x) : x);
            lut[i] = composite is null ? y : CompiledDevelopPlan.SampleUnitLut(composite, y);
        }
        return lut;
    }

    private static double Bump(double x, double lo, double hi, double slider)
    {
        if (slider == 0 || x <= lo || x >= hi)
            return 0;
        double width = hi - lo;
        double s = System.Math.Sin(System.Math.PI * (x - lo) / width);
        return slider / 100 * RegionGain * width * s * s;
    }
}
