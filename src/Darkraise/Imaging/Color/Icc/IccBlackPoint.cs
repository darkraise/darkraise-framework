// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/cmssamp.c
// Version: Little CMS 2.19.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Color.Icc;

/// <summary>The black point black point compensation scales from and to, found as LittleCMS finds it.</summary>
internal static class IccBlackPoint
{
    // A lut16Type table indexed by Lab expects the v2 encoding.
    private const double LabV4ToV2 = 65280.0 / 65535.0;

    /// <summary>The profile's black point in XYZ relative to D50, for the intent; zero where none is defined.</summary>
    internal static (double X, double Y, double Z) Detect(ColorProfile profile, RenderingIntent intent)
    {
        ArgumentNullException.ThrowIfNull(profile);
        IccProfileData data = IccLink.DataOf(profile);
        if (data.DeviceClass is IccSignature.LinkClass or IccSignature.AbstractClass or IccSignature.NamedColorClass)
            return default;
        if (intent == RenderingIntent.AbsoluteColorimetric)
            return default;

        // A v4 profile's perceptual and saturation tables share one specified black; a matrix profile has no such
        // tables and is measured through its relative colorimetric path.
        if (data.MajorVersion >= 4 && intent is RenderingIntent.Perceptual or RenderingIntent.Saturation)
            return IccLink.IsMatrixShaper(profile)
                ? AsDarkestColorant(profile, data, RenderingIntent.RelativeColorimetric)
                : (0.00336, 0.0034731, 0.00287);

        if (
            intent == RenderingIntent.RelativeColorimetric
            && data.DeviceClass == IccSignature.OutputClass
            && data.ColorSpace == IccSignature.Cmyk
        )
            return ThroughPerceptualBlack(profile, data);

        return AsDarkestColorant(profile, data, intent);
    }

    // The most ink, or no light, through the profile's own table: assumes more ink is darker and no ink limit.
    private static (double X, double Y, double Z) AsDarkestColorant(
        ColorProfile profile,
        IccProfileData data,
        RenderingIntent intent
    )
    {
        if (!SupportsInput(profile, data, intent))
            return default;
        ReadOnlySpan<float> black = data.ColorSpace switch
        {
            IccSignature.Gray => [0f],
            IccSignature.Rgb => [0f, 0f, 0f],
            IccSignature.Cmyk => [1f, 1f, 1f, 1f],
            _ => default,
        };
        if (black.IsEmpty)
            return default;

        var stages = new List<IccStage>();
        uint pcs = IccLink.AddInputSide(stages, profile, data, intent);
        IccLink.AddConversion(stages, pcs, IccSignature.Lab, null, null);
        Span<float> lab = stackalloc float[3];
        new IccPipeline(stages).Evaluate(black, lab, 1);

        double l = lab[0] * 100.0;
        if (l > 95)
            l = 0; // a synthetic negative profile
        else if (l < 0)
            l = 0;
        else if (l > 50)
            l = 50;
        return IccPcs.LabToXyz(l, (lab[1] * 255.0) - 128.0, (lab[2] * 255.0) - 128.0);
    }

    // A CMYK output profile's relative colorimetric table carries the ink limit, so its black is read back from what
    // the perceptual table prints for L* 0: Lab (0, 0, 0), perceptual to CMYK, relative colorimetric back to Lab.
    private static (double X, double Y, double Z) ThroughPerceptualBlack(ColorProfile profile, IccProfileData data)
    {
        if (!SupportsInput(profile, data, RenderingIntent.Perceptual) || data.PcsToDevice[0] is not { } toDevice)
            return default;

        var stages = new List<IccStage>();
        IccLink.AddConversion(stages, IccSignature.Lab, data.ConnectionSpace, null, null);
        bool lab = data.ConnectionSpace == IccSignature.Lab;
        if (lab && toDevice.IsLut16)
            stages.Add(IccMatrixStage.Scale(LabV4ToV2));
        stages.AddRange(toDevice.Stages(trilinear: lab));
        uint pcs = IccLink.AddInputSide(stages, profile, data, RenderingIntent.RelativeColorimetric);
        IccLink.AddConversion(stages, pcs, IccSignature.Lab, null, null);

        Span<float> result = stackalloc float[3];
        new IccPipeline(stages).Evaluate([0f, 128f / 255f, 128f / 255f], result, 1);
        return IccPcs.LabToXyz(Math.Min(result[0] * 100.0, 50.0), 0, 0);
    }

    private static bool SupportsInput(ColorProfile profile, IccProfileData data, RenderingIntent intent) =>
        data.DeviceToPcs[IccLink.TableIndex(intent)] is not null || IccLink.IsMatrixShaper(profile);
}
