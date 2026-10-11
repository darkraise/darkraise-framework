using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dcp;

/// <summary>
/// The lookup table a profile's <c>ProfileToneCurve</c> becomes on the per-pixel path.
/// </summary>
/// <remarks>
/// The curve's points map linear light to linear light. DNG tag <c>0xC6FC</c> defines
/// <c>ProfileToneCurve</c>'s pairs as being "in linear gamma", and the output colour space's own
/// transfer is applied AFTER the curve, not replaced by it -- so this table is not an encode table
/// and the renderer must not treat it as one. <see cref="CubicSpline.BuildLut"/> samples over the
/// input domain, so it produces the table directly with no inverse anywhere. This deliberately does
/// not go through <c>TabulatedToneCurve</c>: that type's array runs the other way and its
/// <c>FromLinear</c> is a binary search, which is both the wrong direction and the wrong cost for a
/// table read per channel per pixel.
/// </remarks>
public static class DcpToneCurve
{
    /// <summary>
    /// Samples <paramref name="points"/> into a linear-light table of <paramref name="samples"/> + 1
    /// entries, so that the last entry is the curve's value at exactly 1.0 and a unit input maps onto
    /// index <c>x * samples</c> with no fractional bias at either end.
    /// </summary>
    /// <returns>
    /// An empty array when the profile carries no usable curve -- no points, or the single point a
    /// spline cannot be fitted through. Callers treat that as "this profile shapes no tone".
    /// </returns>
    public static float[] BuildToneLut(ImmutableArray<PointD> points, int samples)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(samples, 1);

        if (points.IsDefaultOrEmpty || points.Length < 2)
        {
            return [];
        }

        return CubicSpline.BuildLut(points, samples + 1);
    }
}
