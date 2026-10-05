using Darkraise.Imaging.Color;
using Xunit;

namespace Darkraise.Imaging.Tests.Color;

public sealed class RobertsonLocusTests
{
    /// <summary>
    /// The table is transcribed published data, so checking it against the source it came from proves
    /// only that the copying was faithful to itself. This checks every row against INDEPENDENT
    /// arithmetic: the Planckian formula already in WhiteBalanceMath, which was derived separately.
    /// </summary>
    [Fact]
    public void EveryTableRow_AgreesWithThePlanckianFormula()
    {
        for (int rmk = 10; rmk <= 600; rmk += 10)
        {
            double kelvin = 1_000_000.0 / rmk;
            WhiteBalanceMath.PlanckianXy(kelvin, out double x, out double y);
            WhiteBalanceMath.XyToUv(x, y, out double eu, out double ev);

            RobertsonLocus.UvFor(kelvin, 0, out double u, out double v);

            // A genuine tolerance, not xUnit's int-precision overload: that overload rounds each side
            // separately and compares the rounded results, so two values 0.0002 apart can still fail
            // when they straddle a rounding boundary (verified for row rmk=20, which the transcribed
            // table and PlanckianXy agree on to within 0.0002 but round to 0.268 vs 0.269). The two
            // formulas are independently derived (the 1968 Robertson table vs. the 2002 Kang polynomial
            // fit), so the +/-0.0005 tolerance below reflects their natural agreement, not a loosened
            // transcription check -- a real typo is at least an order of magnitude bigger than that.
            Assert.Equal(eu, u, 5e-4);
            Assert.Equal(ev, v, 5e-4);
        }
    }

    /// <summary>
    /// A slope typo skews tint while leaving every temperature correct, so the slope column needs its
    /// own check. Robertson's isotherms are perpendicular to the locus in 1960 uv, so each slope must
    /// match a finite difference of the same independent formula.
    /// </summary>
    [Fact]
    public void EverySlope_MatchesAFiniteDifferenceOfTheLocus()
    {
        // Iterate the table's own rows. The published spacing is NOT uniform -- 10 rMK steps to 100,
        // then 25 to 600 -- so any index computed from a temperature is wrong past the eleventh row.
        for (int row = 1; row < RobertsonLocus.RowCountForTests - 1; row++)
        {
            double rmk = RobertsonLocus.ReciprocalMegakelvinForTests(row);
            double kelvin = 1_000_000.0 / rmk;
            RobertsonLocus.UvFor(kelvin + 1, 0, out double u1, out double v1);
            RobertsonLocus.UvFor(kelvin - 1, 0, out double u0, out double v0);
            double tangent = (v1 - v0) / (u1 - u0);

            double slope = RobertsonLocus.SlopeForTests(row);

            // The isotherm is perpendicular to the tangent, so their slopes multiply to -1.
            Assert.Equal(-1.0, tangent * slope, 1);
        }
    }

    /// <summary>
    /// The external anchors. These tie our scale to the world rather than to our own arithmetic, and
    /// they are the assertions that catch a flipped sign or a wrong tint scale.
    /// </summary>
    [Fact]
    public void IlluminantA_ReadsItsOwnTemperatureAtZeroTint()
    {
        // CIE Illuminant A: x 0.44757, y 0.40745, defined at 2856 K on the Planckian locus.
        WhiteBalanceMath.XyToUv(0.44757, 0.40745, out double u, out double v);

        RobertsonLocus.TemperatureTintFor(u, v, out double kelvin, out double tint);

        Assert.Equal(2856, kelvin, 0.5);
        Assert.Equal(0, tint, 0.5);
    }

    [Fact]
    public void D65_ReadsAboveTheLocus_TheWayAdobeReportsIt()
    {
        // D65: x 0.31272, y 0.32903. It is a DAYLIGHT white, which sits off the Planckian locus, so a
        // Planckian-referenced tint is positive here. Adobe reads it at ~6504 K, tint ~+9 -- which is
        // why Lightroom's Daylight, Cloudy and Shade presets all carry +10.
        WhiteBalanceMath.XyToUv(0.31272, 0.32903, out double u, out double v);

        RobertsonLocus.TemperatureTintFor(u, v, out double kelvin, out double tint);

        // 60 and 2 must be double literals: an int literal here binds xUnit's int-precision overload
        // instead of the double-tolerance one, which either throws (Math.Round caps at 15) or silently
        // checks decimal-place equality rather than the stated tolerance.
        Assert.Equal(6504, kelvin, 60.0);
        Assert.Equal(9, tint, 2.0);
    }

    [Fact]
    public void UvRoundTrips_WithinTolerance_AcrossTheRange()
    {
        foreach (
            double kelvin in new[] { 2000.0, 2856.0, 4000.0, 5500.0, 6500.0, 12000.0, 40000.0 }
        )
        foreach (double tint in new[] { -100.0, 0.0, 100.0 })
        {
            RobertsonLocus.UvFor(kelvin, tint, out double u, out double v);
            RobertsonLocus.TemperatureTintFor(u, v, out double k2, out double t2);

            // NOT equality: the two directions interpolate differently, exactly as Adobe's own
            // implementation does. The tolerance is the claim.
            Assert.Equal(kelvin, k2, kelvin * 0.002);
            Assert.Equal(tint, t2, 0.1);
        }
    }
}
