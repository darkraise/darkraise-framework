// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/cmssamp.c
// Version: Little CMS 2.19.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Color.Icc;

/// <summary>The black points that black point compensation scales between, found as LittleCMS finds them.</summary>
internal static class IccBlackPoint
{
    private static readonly (double X, double Y, double Z) PerceptualBlack = (0.00336, 0.0034731, 0.00287);

    /// <summary>
    /// The profile's black point as a source, in XYZ relative to D50, for the intent; zero where none is defined.
    /// </summary>
    internal static (double X, double Y, double Z) Detect(ColorProfile profile, RenderingIntent intent)
    {
        ArgumentNullException.ThrowIfNull(profile);
        TryDetect(profile, IccLink.DataOf(profile), intent, out var black);
        return black;
    }

    /// <summary>
    /// The profile's black point as a target. A gray, RGB or CMYK profile with a table for the intent is measured
    /// through a round trip of the L* axis, the way Adobe's black point compensation specifies; any other profile has
    /// the black point <see cref="Detect"/> finds.
    /// </summary>
    internal static (double X, double Y, double Z) DetectDestination(ColorProfile profile, RenderingIntent intent)
    {
        ArgumentNullException.ThrowIfNull(profile);
        IccProfileData data = IccLink.DataOf(profile);
        bool specified = data.MajorVersion >= 4 && intent is RenderingIntent.Perceptual or RenderingIntent.Saturation;
        bool measured =
            data.PcsToDevice[IccLink.TableIndex(intent)] is not null
            && data.ColorSpace is IccSignature.Gray or IccSignature.Rgb or IccSignature.Cmyk;
        if (IsExcluded(data, intent) || specified || !measured)
        {
            TryDetect(profile, data, intent, out var black);
            return black;
        }

        // A first guess that holds for a well-made profile: its black as a source, or L* 0 for the other intents.
        (double L, double A, double B) initial = default;
        if (intent == RenderingIntent.RelativeColorimetric)
        {
            if (!TryDetect(profile, data, intent, out var source))
                return default;
            initial = IccPcs.XyzToLab(source.X, source.Y, source.Z);
        }
        if (!IccLink.HasInputSide(profile, data, RenderingIntent.RelativeColorimetric))
            return default;

        // Lab through the intent's table to the device and back through the colorimetric one.
        var stages = new List<IccStage>();
        IccLink.AddConversion(stages, IccSignature.Lab, data.ConnectionSpace, null, null);
        IccLink.AddOutputSide(stages, profile, data, intent);
        uint pcs = IccLink.AddInputSide(stages, profile, data, RenderingIntent.RelativeColorimetric);
        IccLink.AddConversion(stages, pcs, IccSignature.Lab, null, null);
        var roundTrip = new IccPipeline(stages);

        const int Steps = 256;
        Span<double> inRamp = stackalloc double[Steps];
        Span<double> outRamp = stackalloc double[Steps];
        Span<float> lab = stackalloc float[3];
        Span<float> result = stackalloc float[3];
        lab[1] = (float)((Math.Clamp(initial.A, -50.0, 50.0) + 128.0) / 255.0);
        lab[2] = (float)((Math.Clamp(initial.B, -50.0, 50.0) + 128.0) / 255.0);
        for (int l = 0; l < Steps; l++)
        {
            inRamp[l] = l * 100.0 / 255.0;
            lab[0] = (float)(inRamp[l] / 100.0);
            roundTrip.Evaluate(lab, result, 1);
            outRamp[l] = result[0] * 100.0;
        }

        for (int l = Steps - 2; l > 0; l--)
            outRamp[l] = Math.Min(outRamp[l], outRamp[l + 1]);
        if (!(outRamp[0] < outRamp[Steps - 1]))
            return default;

        double minL = outRamp[0];
        double maxL = outRamp[Steps - 1];
        if (intent == RenderingIntent.RelativeColorimetric)
        {
            // A round trip that is straight above the shadows means the first guess is the black point.
            bool straight = true;
            for (int l = 0; l < Steps; l++)
            {
                if (!(inRamp[l] <= minL + (0.2 * (maxL - minL)) || Math.Abs(inRamp[l] - outRamp[l]) < 4.0))
                    straight = false;
            }
            if (straight)
                return IccPcs.LabToXyz(initial.L, initial.A, initial.B);
        }

        // Otherwise the round trip is flat at the black point, turns a corner and runs straight to white: the black
        // point is where a quadratic fitted to the shadow points meets zero.
        (double lo, double hi) = intent == RenderingIntent.RelativeColorimetric ? (0.1, 0.5) : (0.03, 0.25);
        Span<double> x = stackalloc double[Steps];
        Span<double> y = stackalloc double[Steps];
        int n = 0;
        for (int l = 0; l < Steps; l++)
        {
            double fraction = (outRamp[l] - minL) / (maxL - minL);
            if (fraction >= lo && fraction < hi)
            {
                x[n] = inRamp[l];
                y[n] = fraction;
                n++;
            }
        }
        if (n < 3)
            return default;
        return IccPcs.LabToXyz(Math.Max(RootOfQuadraticFit(x[..n], y[..n]), 0.0), initial.A, initial.B);
    }

    private static bool IsExcluded(IccProfileData data, RenderingIntent intent) =>
        data.DeviceClass is IccSignature.LinkClass or IccSignature.AbstractClass or IccSignature.NamedColorClass
        || intent == RenderingIntent.AbsoluteColorimetric;

    private static bool TryDetect(
        ColorProfile profile,
        IccProfileData data,
        RenderingIntent intent,
        out (double X, double Y, double Z) black
    )
    {
        black = default;
        if (IsExcluded(data, intent))
            return false;

        // A v4 profile's perceptual and saturation tables share one specified black; a matrix profile has no such
        // tables and is measured through its relative colorimetric path.
        if (data.MajorVersion >= 4 && intent is RenderingIntent.Perceptual or RenderingIntent.Saturation)
        {
            if (IccLink.HasCurvePath(profile, data))
                return AsDarkestColorant(profile, data, RenderingIntent.RelativeColorimetric, out black);
            black = PerceptualBlack;
            return true;
        }

        if (
            intent == RenderingIntent.RelativeColorimetric
            && data.DeviceClass == IccSignature.OutputClass
            && data.ColorSpace == IccSignature.Cmyk
        )
            return ThroughPerceptualBlack(profile, data, out black);

        return AsDarkestColorant(profile, data, intent, out black);
    }

    // The root of the least-squares quadratic through the points, kept inside L* 0 to 50; 0 where there is none.
    private static double RootOfQuadraticFit(ReadOnlySpan<double> x, ReadOnlySpan<double> y)
    {
        if (x.Length < 4)
            return 0;
        double sumX = 0,
            sumX2 = 0,
            sumX3 = 0,
            sumX4 = 0,
            sumY = 0,
            sumYx = 0,
            sumYx2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double xn = x[i];
            double yn = y[i];
            sumX += xn;
            sumX2 += xn * xn;
            sumX3 += xn * xn * xn;
            sumX4 += xn * xn * xn * xn;
            sumY += yn;
            sumYx += yn * xn;
            sumYx2 += yn * xn * xn;
        }

        // Solve the normal equations for c + b·x + a·x² by Cramer's rule.
        double m00 = x.Length,
            m01 = sumX,
            m02 = sumX2,
            m11 = sumX2,
            m12 = sumX3,
            m22 = sumX4;
        double determinant =
            (m00 * ((m11 * m22) - (m12 * m12))) - (m01 * ((m01 * m22) - (m12 * m02))) + (m02 * ((m01 * m12) - (m11 * m02)));
        if (Math.Abs(determinant) < 0.0001)
            return 0;
        double c =
            (
                (sumY * ((m11 * m22) - (m12 * m12)))
                - (m01 * ((sumYx * m22) - (m12 * sumYx2)))
                + (m02 * ((sumYx * m12) - (m11 * sumYx2)))
            ) / determinant;
        double b =
            (
                (m00 * ((sumYx * m22) - (m12 * sumYx2)))
                - (sumY * ((m01 * m22) - (m12 * m02)))
                + (m02 * ((m01 * sumYx2) - (sumYx * m02)))
            ) / determinant;
        double a =
            (
                (m00 * ((m11 * sumYx2) - (sumYx * m12)))
                - (m01 * ((m01 * sumYx2) - (sumYx * m02)))
                + (sumY * ((m01 * m12) - (m11 * m02)))
            ) / determinant;

        if (Math.Abs(a) < 1.0e-10)
            return Math.Abs(b) < 1.0e-10 ? 0 : Math.Max(0, Math.Min(50, -c / b));
        double discriminant = (b * b) - (4.0 * a * c);
        return discriminant <= 0 ? 0 : Math.Max(0, Math.Min(50, (-b + Math.Sqrt(discriminant)) / (2.0 * a)));
    }

    // The most ink, or no light, through the profile's own table: assumes more ink is darker and no ink limit.
    private static bool AsDarkestColorant(
        ColorProfile profile,
        IccProfileData data,
        RenderingIntent intent,
        out (double X, double Y, double Z) black
    )
    {
        black = default;
        if (!SupportsInput(profile, data, intent))
            return false;
        ReadOnlySpan<float> darkest = data.ColorSpace switch
        {
            IccSignature.Gray => [0f],
            IccSignature.Rgb => [0f, 0f, 0f],
            IccSignature.Cmyk => [1f, 1f, 1f, 1f],
            IccSignature.Lab => [0f, 128f / 255f, 128f / 255f],
            _ => default,
        };
        if (darkest.IsEmpty)
            return false;

        var stages = new List<IccStage>();
        uint pcs = IccLink.AddInputSide(stages, profile, data, intent);
        IccLink.AddConversion(stages, pcs, IccSignature.Lab, null, null);
        Span<float> lab = stackalloc float[3];
        new IccPipeline(stages).Evaluate(darkest, lab, 1);

        double l = lab[0] * 100.0;
        if (l > 95)
            l = 0; // a synthetic negative profile
        else if (l < 0)
            l = 0;
        else if (l > 50)
            l = 50;
        black = IccPcs.LabToXyz(l, (lab[1] * 255.0) - 128.0, (lab[2] * 255.0) - 128.0);
        return true;
    }

    // A CMYK output profile's relative colorimetric table carries the ink limit, so its black is read back from what
    // the perceptual table prints for L* 0: Lab (0, 0, 0), perceptual to CMYK, relative colorimetric back to Lab.
    private static bool ThroughPerceptualBlack(
        ColorProfile profile,
        IccProfileData data,
        out (double X, double Y, double Z) black
    )
    {
        black = default;
        if (!SupportsInput(profile, data, RenderingIntent.Perceptual) || data.PcsToDevice[0] is not { } toDevice)
            return false;

        // LittleCMS compensates a v4 profile's perceptual table whatever it is asked, here from the black of its own
        // Lab profile, which is zero, to the black every v4 perceptual table shares.
        double[]? matrix = null;
        double[]? offset = null;
        if (data.MajorVersion >= 4)
        {
            matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1];
            offset = [0, 0, 0];
            IccLink.CompensateBlackPoint(default, PerceptualBlack, matrix, offset);
            for (int i = 0; i < 3; i++)
                offset[i] /= IccPcs.MaxXyz;
        }

        var stages = new List<IccStage>();
        IccLink.AddConversion(stages, IccSignature.Lab, data.ConnectionSpace, matrix, offset);
        bool lab = data.ConnectionSpace == IccSignature.Lab;
        if (lab && toDevice.IsLut16)
            stages.Add(IccMatrixStage.Scale(IccPcs.LabV4ToV2));
        stages.AddRange(toDevice.Stages(trilinear: lab));
        uint pcs = IccLink.AddInputSide(stages, profile, data, RenderingIntent.RelativeColorimetric);
        IccLink.AddConversion(stages, pcs, IccSignature.Lab, null, null);

        Span<float> result = stackalloc float[3];
        new IccPipeline(stages).Evaluate([0f, 128f / 255f, 128f / 255f], result, 1);
        black = IccPcs.LabToXyz(Math.Min(result[0] * 100.0, 50.0), 0, 0);
        return true;
    }

    private static bool SupportsInput(ColorProfile profile, IccProfileData data, RenderingIntent intent) =>
        data.DeviceToPcs[IccLink.TableIndex(intent)] is not null || IccLink.HasCurvePath(profile, data);
}
