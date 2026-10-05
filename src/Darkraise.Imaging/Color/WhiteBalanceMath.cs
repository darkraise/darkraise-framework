namespace Darkraise.Imaging.Color;

/// <summary>
/// Temperature/tint to a chromatic-adaptation matrix, for the develop white-balance stage on RENDERED
/// sources. The RAW path converts temp/tint to camera-space multipliers instead (doc 15) and does not
/// come through here.
/// </summary>
internal static class WhiteBalanceMath
{
    // The slider's neutral position. 6500 K on the daylight locus is (0.3128, 0.3292), which is D65 to
    // within 2e-4 - the tie to the D65-referenced matrices in Matrix3 (Matrix3.cs:80). Deriving the
    // adaptation's target from that same locus rather than from a D65 constant is what makes
    // AdaptationFor(6500, 0) exactly the identity; the tie itself is pinned by a test, because no
    // arithmetic in this file would notice the two whites drifting apart.
    private const double ReferenceTemperatureK = 6500;

    // One tint unit is 1/3000 of a step in CIE 1960 uv, the magnitude Adobe's DNG SDK uses for the same
    // slider (dng_temperature.cpp, kTintScale = -3000), so the shipped -150..+150 range spans +/-0.05 uv.
    // Only the magnitude is taken from there: the sign lives in ApplyTint, which orients the
    // perpendicular toward green so that a positive tint corrects toward magenta.
    //
    // ⚠ ONE OWNER. RobertsonLocus reads this constant rather than declaring its own; two copies of 3000
    // in this repository would let one path's tint scale drift from the other's silently.
    internal const double TintPerUvUnit = 3000.0;

    // The Bradford cone-response transform, XYZ -> LMS. Declared once as doubles and cast down for the
    // Matrix3 form, because the two are used for different halves of the same adaptation - these
    // coefficients compute the cone ratios, the matrix builds the sandwich around them. Transcribing
    // them twice would let a swap to CAT02 change one half and leave a product that is no longer an
    // adaptation at all, yet still renders a plausible image.
    private const double LFromX = 0.8951,
        LFromY = 0.2664,
        LFromZ = -0.1614;
    private const double MFromX = -0.7502,
        MFromY = 1.7135,
        MFromZ = 0.0367;
    private const double SFromX = 0.0389,
        SFromY = -0.0685,
        SFromZ = 1.0296;

    private static readonly Matrix3 BradfordConeResponse = new(
        (float)LFromX,
        (float)LFromY,
        (float)LFromZ,
        (float)MFromX,
        (float)MFromY,
        (float)MFromZ,
        (float)SFromX,
        (float)SFromY,
        (float)SFromZ
    );

    private static readonly Matrix3 BradfordConeResponseInverse = BradfordConeResponse.Inverse();

    private static readonly Matrix3 WorkingFromXyz = Matrix3.ProPhotoToXyz.Inverse();

    /// <summary>
    /// The chromaticity the neutral slider position names: the daylight locus at
    /// <see cref="ReferenceTemperatureK"/>, which is D65 to within 2e-4. Exposed so a test can pin that
    /// closeness, which is the one link between this file and the D65-referenced rails in
    /// <see cref="Matrix3"/> that no arithmetic here depends on and so nothing here would catch.
    /// </summary>
    internal static void ReferenceWhiteXy(out double x, out double y) =>
        CctToXy(ReferenceTemperatureK, out x, out y);

    /// <summary>
    /// Bradford adaptation FROM the illuminant the user says the scene was lit by, TO the reference
    /// white above. Direction matters and is the whole behaviour: a HIGHER temperature names a bluer
    /// illuminant, so correcting it toward D65 WARMS the picture, which is the Lightroom convention
    /// the slider label implies. Reversing this silently inverts every white-balance edit.
    /// <para>The adaptation is pre-composed into linear develop-working-space RGB, so the caller can
    /// apply it exactly where the pipeline does white balance without wrapping it in a change of basis
    /// of its own. The XYZ form is that same operator in another basis, but it is not readable
    /// channel-wise: its outputs are X, Y and Z, so "green went down" is not a question you can ask
    /// of it.</para>
    /// </summary>
    internal static Matrix3 AdaptationFor(double temperatureK, double tint)
    {
        CctToXy(temperatureK, out double x, out double y);
        ApplyTint(temperatureK, tint, ref x, ref y);
        ReferenceWhiteXy(out double referenceX, out double referenceY);
        var adaptation = BradfordFromTo(XyToXyz(x, y), XyToXyz(referenceX, referenceY));
        return WorkingFromXyz.Multiply(adaptation).Multiply(Matrix3.ProPhotoToXyz);
    }

    private readonly record struct Xyz(double X, double Y, double Z);

    private static Xyz XyToXyz(double x, double y) => new(x / y, 1.0, (1.0 - x - y) / y);

    private static Matrix3 BradfordFromTo(Xyz source, Xyz destination)
    {
        ConeResponse(source, out double sourceL, out double sourceM, out double sourceS);
        ConeResponse(destination, out double destL, out double destM, out double destS);
        var scale = new Matrix3(
            (float)(destL / sourceL),
            0f,
            0f,
            0f,
            (float)(destM / sourceM),
            0f,
            0f,
            0f,
            (float)(destS / sourceS)
        );
        return BradfordConeResponseInverse.Multiply(scale).Multiply(BradfordConeResponse);
    }

    private static void ConeResponse(Xyz c, out double l, out double m, out double s)
    {
        l = LFromX * c.X + LFromY * c.Y + LFromZ * c.Z;
        m = MFromX * c.X + MFromY * c.Y + MFromZ * c.Z;
        s = SFromX * c.X + SFromY * c.Y + SFromZ * c.Z;
    }

    /// <summary>
    /// Tint moves the stated illuminant perpendicular to the locus in CIE 1960 uv, where that
    /// perpendicular is well defined. A POSITIVE tint moves the illuminant toward green, so the
    /// correction removes green and the picture reads magenta - the Lightroom sign.
    /// </summary>
    private static void ApplyTint(double temperatureK, double tint, ref double x, ref double y)
    {
        if (tint == 0)
            return;

        double step = temperatureK * 0.01;
        CctToXy(temperatureK - step, out double lowX, out double lowY);
        CctToXy(temperatureK + step, out double highX, out double highY);
        XyToUv(lowX, lowY, out double lowU, out double lowV);
        XyToUv(highX, highY, out double highU, out double highV);

        double tangentU = highU - lowU;
        double tangentV = highV - lowV;
        double length = System.Math.Sqrt(tangentU * tangentU + tangentV * tangentV);
        double normalU = -tangentV / length;
        double normalV = tangentU / length;
        if (normalV < 0)
        {
            normalU = -normalU;
            normalV = -normalV;
        }

        XyToUv(x, y, out double u, out double v);
        double offset = tint / TintPerUvUnit;
        UvToXy(u + normalU * offset, v + normalV * offset, out x, out y);
    }

    internal static void XyToUv(double x, double y, out double u, out double v)
    {
        double denominator = -2.0 * x + 12.0 * y + 3.0;
        u = 4.0 * x / denominator;
        v = 6.0 * y / denominator;
    }

    internal static void UvToXy(double u, double v, out double x, out double y)
    {
        double denominator = 2.0 * u - 8.0 * v + 4.0;
        x = 3.0 * u / denominator;
        y = 2.0 * v / denominator;
    }

    // The CIE daylight locus above 4000 K and the Planckian locus below it, crossfaded across a narrow
    // band because the two published forms do not meet: at 4000 K they differ by ~0.002 in x and ~0.007
    // in y, which under a dragged slider is a visible step rather than a smooth warm-up.
    private const double BlendLowK = 3800;
    private const double BlendHighK = 4200;

    private static void CctToXy(double temperatureK, out double x, out double y)
    {
        if (temperatureK <= BlendLowK)
        {
            PlanckianXy(temperatureK, out x, out y);
            return;
        }

        if (temperatureK >= BlendHighK)
        {
            DaylightXy(temperatureK, out x, out y);
            return;
        }

        PlanckianXy(temperatureK, out double planckianX, out double planckianY);
        DaylightXy(temperatureK, out double daylightX, out double daylightY);
        double t = (temperatureK - BlendLowK) / (BlendHighK - BlendLowK);
        double weight = t * t * (3.0 - 2.0 * t);
        x = planckianX + (daylightX - planckianX) * weight;
        y = planckianY + (daylightY - planckianY) * weight;
    }

    // CIE D-illuminant (daylight) locus, valid 4000-25000 K. CIE 15:2004 section 3.1; the same closed
    // form is tabulated in Wyszecki & Stiles, Color Science, 2nd ed., p.145.
    private static void DaylightXy(double temperatureK, out double x, out double y)
    {
        double inverse = 1.0 / temperatureK;
        double inverse2 = inverse * inverse;
        double inverse3 = inverse2 * inverse;
        x =
            temperatureK <= 7000
                ? 0.244063 + 0.09911e3 * inverse + 2.9678e6 * inverse2 - 4.6070e9 * inverse3
                : 0.237040 + 0.24748e3 * inverse + 1.9018e6 * inverse2 - 2.0064e9 * inverse3;
        y = -3.000 * x * x + 2.870 * x - 0.275;
    }

    // Planckian (blackbody) locus, valid 1667-25000 K. Kang, Moon, Hong, Lee, Cho and Kim, "Design of
    // Advanced Color Temperature Control System for HDTV Applications", Journal of the Korean Physical
    // Society 41(6), 2002, pp.865-871, equations (2) and (3).
    internal static void PlanckianXy(double temperatureK, out double x, out double y)
    {
        double inverse = 1.0 / temperatureK;
        double inverse2 = inverse * inverse;
        double inverse3 = inverse2 * inverse;
        x =
            temperatureK <= 4000
                ? -0.2661239e9 * inverse3
                    - 0.2343589e6 * inverse2
                    + 0.8776956e3 * inverse
                    + 0.179910
                : -3.0258469e9 * inverse3
                    + 2.1070379e6 * inverse2
                    + 0.2226347e3 * inverse
                    + 0.240390;
        double x2 = x * x;
        double x3 = x2 * x;
        y = temperatureK switch
        {
            <= 2222 => -1.1063814 * x3 - 1.34811020 * x2 + 2.18555832 * x - 0.20219683,
            <= 4000 => -0.9549476 * x3 - 1.37418593 * x2 + 2.09137015 * x - 0.16748867,
            _ => 3.0817580 * x3 - 5.87338670 * x2 + 3.75112997 * x - 0.37001483,
        };
    }
}
