using System;

namespace Darkraise.Imaging.Color;

/// <summary>
/// A point in CIE XYZ at unit luminance (Y = 1), returned by <see cref="RobertsonLocus.XyzFor"/>.
/// </summary>
internal readonly record struct Xyz(double X, double Y, double Z);

/// <summary>
/// Robertson's isotherm table: converts temperature and tint (a Planckian-referenced convention, unlike
/// <see cref="WhiteBalanceMath"/>'s daylight-locus-referenced one -- see that file's <c>CctToXy</c>) to a
/// point on the CIE 1960 uv plane and back. Takes no dependency on raw, LibRaw or Develop, which is what
/// lets it be tested against an independent formula rather than against its own output.
///
/// <para>The table is transcribed from Wyszecki &amp; Stiles, <i>Color Science</i>, 2nd ed., Table
/// 1(3.11) -- the same 31-row table Adobe's DNG SDK carries in <c>dng_temperature.cpp</c>. Each row is
/// (reciprocal megakelvin, u, v, slope). The published spacing is NOT uniform: it steps by 10 rMK from 0
/// to 100, then by 25 rMK from 125 to 600. A row index is never derived from a temperature; every lookup
/// here brackets the table by search.</para>
/// </summary>
internal static class RobertsonLocus
{
    private const double MinTemperatureK = 1667.0;
    private const double MaxTemperatureK = 1_000_000.0;

    private static readonly double[] ReciprocalMegakelvin =
    {
        0,
        10,
        20,
        30,
        40,
        50,
        60,
        70,
        80,
        90,
        100,
        125,
        150,
        175,
        200,
        225,
        250,
        275,
        300,
        325,
        350,
        375,
        400,
        425,
        450,
        475,
        500,
        525,
        550,
        575,
        600,
    };

    private static readonly double[] U =
    {
        0.18006,
        0.18066,
        0.18133,
        0.18208,
        0.18293,
        0.18388,
        0.18494,
        0.18611,
        0.18740,
        0.18880,
        0.19032,
        0.19462,
        0.19962,
        0.20525,
        0.21142,
        0.21807,
        0.22511,
        0.23247,
        0.24010,
        0.24792,
        0.25591,
        0.26400,
        0.27218,
        0.28039,
        0.28863,
        0.29685,
        0.30505,
        0.31320,
        0.32129,
        0.32931,
        0.33724,
    };

    private static readonly double[] V =
    {
        0.26352,
        0.26589,
        0.26846,
        0.27119,
        0.27407,
        0.27709,
        0.28021,
        0.28342,
        0.28668,
        0.28997,
        0.29326,
        0.30141,
        0.30921,
        0.31647,
        0.32312,
        0.32909,
        0.33439,
        0.33904,
        0.34308,
        0.34655,
        0.34951,
        0.35200,
        0.35407,
        0.35577,
        0.35714,
        0.35823,
        0.35907,
        0.35968,
        0.36011,
        0.36038,
        0.36051,
    };

    private static readonly double[] Slope =
    {
        -0.24341,
        -0.25479,
        -0.26876,
        -0.28539,
        -0.30470,
        -0.32675,
        -0.35156,
        -0.37915,
        -0.40955,
        -0.44278,
        -0.47888,
        -0.58204,
        -0.70471,
        -0.84901,
        -1.0182,
        -1.2168,
        -1.4512,
        -1.7298,
        -2.0637,
        -2.4681,
        -2.9641,
        -3.5814,
        -4.3633,
        -5.3762,
        -6.7262,
        -8.5955,
        -11.324,
        -15.628,
        -23.325,
        -40.770,
        -116.45,
    };

    /// <summary>Row count, exposed so tests can walk the table by index rather than derive one from K.</summary>
    internal static int RowCountForTests => ReciprocalMegakelvin.Length;

    /// <summary>Row <paramref name="rowIndex"/>'s reciprocal megakelvin, named for what it is.</summary>
    internal static double ReciprocalMegakelvinForTests(int rowIndex) =>
        ReciprocalMegakelvin[rowIndex];

    /// <summary>Row <paramref name="rowIndex"/>'s isotherm slope, named for what it is.</summary>
    internal static double SlopeForTests(int rowIndex) => Slope[rowIndex];

    /// <summary>
    /// Temperature and tint to a point in CIE 1960 uv. Brackets the two rows either side of
    /// <c>1e6 / temperatureK</c>, interpolates the locus point linearly in reciprocal megakelvin, then
    /// displaces along the interpolated isotherm's unit vector by <c>-tint / TintPerUvUnit</c> -- the
    /// sign that makes a positive tint correct toward magenta.
    /// </summary>
    internal static void UvFor(double temperatureK, double tint, out double u, out double v)
    {
        double clampedK = Math.Clamp(temperatureK, MinTemperatureK, MaxTemperatureK);
        double reciprocalMegakelvin = 1_000_000.0 / clampedK;

        int lo = BracketLowIndex(reciprocalMegakelvin);
        int hi = lo + 1;
        double weight =
            (reciprocalMegakelvin - ReciprocalMegakelvin[lo])
            / (ReciprocalMegakelvin[hi] - ReciprocalMegakelvin[lo]);

        InterpolatedIsotherm(
            lo,
            hi,
            weight,
            out double locusU,
            out double locusV,
            out double dirU,
            out double dirV
        );

        double offset = -tint / WhiteBalanceMath.TintPerUvUnit;
        u = locusU + dirU * offset;
        v = locusV + dirV * offset;
    }

    /// <summary>
    /// A CIE 1960 uv point to temperature and tint. Walks the rows computing each isotherm's signed
    /// perpendicular distance from the point; on the first sign change, interpolates reciprocal
    /// temperature between the two bracketing rows weighted by those distances, and takes tint from the
    /// projection onto the interpolated isotherm. Clamps to the table's ends rather than extrapolating.
    /// </summary>
    internal static void TemperatureTintFor(
        double u,
        double v,
        out double temperatureK,
        out double tint
    )
    {
        int lastRow = ReciprocalMegakelvin.Length - 1;
        double firstDistance = SignedDistance(0, u, v);
        double previousDistance = firstDistance;

        int lo = -1;
        double loDistance = 0.0;
        double hiDistance = 0.0;

        for (int i = 1; i <= lastRow; i++)
        {
            double distance = SignedDistance(i, u, v);
            if ((distance < 0.0) != (previousDistance < 0.0))
            {
                lo = i - 1;
                loDistance = previousDistance;
                hiDistance = distance;
                break;
            }

            previousDistance = distance;
        }

        int hi;
        double weight;
        if (lo < 0)
        {
            // No sign change anywhere in the table: the point lies beyond one end. Clamp to that end
            // rather than extrapolating.
            if (firstDistance >= 0.0)
            {
                lo = 0;
                hi = 1;
                weight = 0.0;
            }
            else
            {
                lo = lastRow - 1;
                hi = lastRow;
                weight = 1.0;
            }
        }
        else
        {
            hi = lo + 1;
            weight = Math.Clamp(loDistance / (loDistance - hiDistance), 0.0, 1.0);
        }

        double reciprocalMegakelvin =
            ReciprocalMegakelvin[lo]
            + weight * (ReciprocalMegakelvin[hi] - ReciprocalMegakelvin[lo]);
        temperatureK = Math.Clamp(
            1_000_000.0 / reciprocalMegakelvin,
            MinTemperatureK,
            MaxTemperatureK
        );

        InterpolatedIsotherm(
            lo,
            hi,
            weight,
            out double locusU,
            out double locusV,
            out double dirU,
            out double dirV
        );
        double projection = (u - locusU) * dirU + (v - locusV) * dirV;
        tint = -projection * WhiteBalanceMath.TintPerUvUnit;
    }

    /// <summary>The illuminant at unit luminance named by <paramref name="temperatureK"/> and <paramref name="tint"/>.</summary>
    internal static Xyz XyzFor(double temperatureK, double tint)
    {
        UvFor(temperatureK, tint, out double u, out double v);
        WhiteBalanceMath.UvToXy(u, v, out double x, out double y);
        return new Xyz(x / y, 1.0, (1.0 - x - y) / y);
    }

    private static double SignedDistance(int row, double u, double v)
    {
        double t = Slope[row];
        return ((v - V[row]) - t * (u - U[row])) / Math.Sqrt(1.0 + t * t);
    }

    private static void InterpolatedIsotherm(
        int lo,
        int hi,
        double weight,
        out double locusU,
        out double locusV,
        out double dirU,
        out double dirV
    )
    {
        locusU = U[lo] + weight * (U[hi] - U[lo]);
        locusV = V[lo] + weight * (V[hi] - V[lo]);
        double slope = Slope[lo] + weight * (Slope[hi] - Slope[lo]);

        double length = Math.Sqrt(1.0 + slope * slope);
        dirU = 1.0 / length;
        dirV = slope / length;
    }

    private static int BracketLowIndex(double reciprocalMegakelvin)
    {
        int lastRow = ReciprocalMegakelvin.Length - 1;
        if (reciprocalMegakelvin <= ReciprocalMegakelvin[0])
            return 0;
        if (reciprocalMegakelvin >= ReciprocalMegakelvin[lastRow])
            return lastRow - 1;

        for (int i = 0; i < lastRow; i++)
        {
            if (
                reciprocalMegakelvin >= ReciprocalMegakelvin[i]
                && reciprocalMegakelvin <= ReciprocalMegakelvin[i + 1]
            )
                return i;
        }

        return lastRow - 1;
    }
}
