// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/cmscnvrt.c
// Version: Little CMS 2.19.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// Links two profiles into one pipeline the way LittleCMS's default intents do: the source's side to the connection
/// space, the conversion between the two connection spaces with the intent's scaling, then the target's side.
/// </summary>
internal static class IccLink
{
    internal static IccPipeline Build(
        ColorProfile source,
        ColorProfile target,
        RenderingIntent intent,
        bool blackPointCompensation
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        IccProfileData sourceData = DataOf(source);
        IccProfileData targetData = DataOf(target);
        if (!HasInputSide(source, sourceData, intent))
            throw new UnsupportedFormatException("The source profile has no table and no matrix for this conversion.");
        if (!HasOutputSide(target, targetData, intent))
            throw new UnsupportedFormatException("The target profile has no table and no matrix for this conversion.");

        bool compensate = Compensates(targetData, intent, blackPointCompensation);

        // Device Lab and XYZ arrive in their own units; a pipeline carries both encoded.
        var stages = new List<IccStage>();
        if (sourceData.ColorSpace == IccSignature.Lab)
            stages.Add(IccLabUnitsStage.Encode);
        else if (sourceData.ColorSpace == IccSignature.Xyz)
            stages.Add(IccMatrixStage.Scale(1.0 / IccPcs.MaxXyz));
        uint sourcePcs = AddInputSide(stages, source, sourceData, intent);

        // The observer is taken as fully adapted, LittleCMS's default, so the absolute intent scales by the two media
        // white points alone; chad would enter only for a partly adapted observer.
        double[] matrix = [1, 0, 0, 0, 1, 0, 0, 0, 1];
        double[] offset = [0, 0, 0];
        if (intent == RenderingIntent.AbsoluteColorimetric)
        {
            var whiteIn = MediaWhitePoint(sourceData);
            var whiteOut = MediaWhitePoint(targetData);
            matrix[0] = whiteIn.X / whiteOut.X;
            matrix[4] = whiteIn.Y / whiteOut.Y;
            matrix[8] = whiteIn.Z / whiteOut.Z;
        }
        else if (compensate)
        {
            var blackIn = IccBlackPoint.Detect(source, intent);
            var blackOut = IccBlackPoint.DetectDestination(target, intent);
            if (blackIn != blackOut)
                CompensateBlackPoint(blackIn, blackOut, matrix, offset);
        }

        // The offset applies to XYZ as the pipeline carries it, divided by the largest encodable value.
        for (int i = 0; i < 3; i++)
            offset[i] /= IccPcs.MaxXyz;

        bool scales = AddConversion(stages, sourcePcs, targetData.ConnectionSpace, matrix, offset);
        AddOutputSide(stages, target, targetData, intent);
        if (targetData.ColorSpace == IccSignature.Lab)
            stages.Add(IccLabUnitsStage.Decode);
        else if (targetData.ColorSpace == IccSignature.Xyz)
            stages.Add(IccMatrixStage.Scale(IccPcs.MaxXyz));
        return new IccPipeline(stages) { ScalesConnectionSpace = scales };
    }

    // A profile without bytes of its own links as the profile ToIcc writes for it, colourants and curve parameters
    // rounded as stored, so the engine and any other reader of those bytes convert alike.
    internal static IccProfileData DataOf(ColorProfile profile) => profile.Data ?? profile.WrittenData ?? IccProfileData.BuiltIn;

    internal static bool IsMatrixShaper(ColorProfile profile) => profile.IsMatrixShaper;

    /// <summary>
    /// Whether a link to the target scales between the two black points: never for absolute colorimetric, and always
    /// for a v4 target's perceptual and saturation intents, whatever the caller asked.
    /// </summary>
    internal static bool Compensates(IccProfileData targetData, RenderingIntent intent, bool blackPointCompensation) =>
        intent != RenderingIntent.AbsoluteColorimetric
        && (
            blackPointCompensation
            || (intent is RenderingIntent.Perceptual or RenderingIntent.Saturation && targetData.MajorVersion >= 4)
        );

    /// <summary>The table index of an intent's <c>A2B</c> and <c>B2A</c> tags: absolute colorimetric reads relative's.</summary>
    internal static int TableIndex(RenderingIntent intent) =>
        intent switch
        {
            RenderingIntent.Perceptual => 0,
            RenderingIntent.Saturation => 2,
            _ => 1,
        };

    /// <summary>True when the profile has a path from its device values for the intent.</summary>
    internal static bool HasInputSide(ColorProfile profile, IccProfileData data, RenderingIntent intent) =>
        (data.DeviceToPcs[TableIndex(intent)] ?? data.DeviceToPcs[0]) is not null || HasCurvePath(profile, data);

    /// <summary>True when the profile has a path to its device values for the intent.</summary>
    internal static bool HasOutputSide(ColorProfile profile, IccProfileData data, RenderingIntent intent) =>
        (data.PcsToDevice[TableIndex(intent)] ?? data.PcsToDevice[0]) is not null || HasCurvePath(profile, data);

    /// <summary>True for a profile LittleCMS calls a matrix-shaper: an RGB matrix with curves, or a gray curve.</summary>
    internal static bool HasCurvePath(ColorProfile profile, IccProfileData data) =>
        IsMatrixShaper(profile) || GrayCurve(data) is not null;

    /// <summary>
    /// Appends the stages from the profile's device values to its connection space and returns that space: the
    /// intent's table, else the perceptual one, else the matrix and curves, or a gray profile's curve.
    /// </summary>
    internal static uint AddInputSide(List<IccStage> stages, ColorProfile profile, IccProfileData data, RenderingIntent intent)
    {
        bool labPcs = data.ConnectionSpace == IccSignature.Lab;
        IccLut? lut = data.DeviceToPcs[TableIndex(intent)] ?? data.DeviceToPcs[0];
        if (lut is not null)
        {
            bool v2Lab = lut.IsLut16 && labPcs;
            if (v2Lab && data.ColorSpace == IccSignature.Lab)
                stages.Add(IccMatrixStage.Scale(IccPcs.LabV4ToV2));
            stages.AddRange(lut.Stages());
            if (v2Lab)
                stages.Add(IccMatrixStage.Scale(IccPcs.LabV2ToV4));
        }
        else if (GrayCurve(data) is { } gray)
        {
            stages.Add(new IccGrayInputStage(gray, labPcs));
        }
        else if (IsMatrixShaper(profile))
        {
            stages.Add(new IccToneCurveStage(profile.Trc, data.TrcFunctions, toLinear: true));
            stages.Add(new IccMatrixStage(ToArray(D50Colorants(profile, data), 1.0 / IccPcs.MaxXyz)));
            if (labPcs)
                stages.Add(IccXyzToLabStage.Instance);
        }
        else
        {
            throw new UnsupportedFormatException("The source profile has no table and no matrix for this conversion.");
        }
        return data.ConnectionSpace;
    }

    /// <summary>
    /// Appends the stages from the profile's connection space to its device values: the intent's table, else the
    /// perceptual one, else the inverted matrix and curves, or the inverse of a gray profile's curve. A grid indexed by
    /// Lab interpolates trilinearly, as LittleCMS makes it.
    /// </summary>
    internal static void AddOutputSide(List<IccStage> stages, ColorProfile profile, IccProfileData data, RenderingIntent intent)
    {
        bool labPcs = data.ConnectionSpace == IccSignature.Lab;
        IccLut? lut = data.PcsToDevice[TableIndex(intent)] ?? data.PcsToDevice[0];
        if (lut is not null)
        {
            bool v2Lab = lut.IsLut16 && labPcs;
            if (v2Lab)
                stages.Add(IccMatrixStage.Scale(IccPcs.LabV4ToV2));
            stages.AddRange(lut.Stages(trilinear: labPcs));
            if (v2Lab && data.ColorSpace == IccSignature.Lab)
                stages.Add(IccMatrixStage.Scale(IccPcs.LabV2ToV4));
        }
        else if (GrayCurve(data) is { } gray)
        {
            stages.Add(new IccGrayOutputStage(gray, labPcs));
        }
        else if (IsMatrixShaper(profile))
        {
            if (labPcs)
                stages.Add(IccLabToXyzStage.Instance);
            stages.Add(new IccMatrixStage(ToArray(D50Colorants(profile, data).Inverse(), IccPcs.MaxXyz)));
            stages.Add(new IccToneCurveStage(profile.Trc, data.TrcFunctions, toLinear: false));
        }
        else
        {
            throw new UnsupportedFormatException("The target profile has no table and no matrix for this conversion.");
        }
    }

    /// <summary>
    /// Appends the stages from the connection space <paramref name="from"/> to <paramref name="to"/>; the matrix
    /// and offset apply in XYZ and are left out when they change nothing. Returns whether they were applied.
    /// </summary>
    internal static bool AddConversion(List<IccStage> stages, uint from, uint to, double[]? matrix, double[]? offset)
    {
        bool empty = matrix is null || offset is null || IsEmptyLayer(matrix, offset);
        if (from == IccSignature.Lab)
        {
            if (to == IccSignature.Lab && empty)
                return false;
            stages.Add(IccLabToXyzStage.Instance);
        }
        if (!empty)
            stages.Add(new IccMatrixStage(matrix!, offset));
        if (to == IccSignature.Lab)
            stages.Add(IccXyzToLabStage.Instance);
        return !empty;
    }

    private static bool IsEmptyLayer(double[] matrix, double[] offset)
    {
        double difference = 0;
        for (int i = 0; i < 9; i++)
            difference += Math.Abs(matrix[i] - (i % 4 == 0 ? 1.0 : 0.0));
        for (int i = 0; i < 3; i++)
            difference += Math.Abs(offset[i]);
        return difference < 0.002;
    }

    // A linear scaling in XYZ that takes the source's black point to the target's and keeps D50 where it is.
    internal static void CompensateBlackPoint(
        (double X, double Y, double Z) blackIn,
        (double X, double Y, double Z) blackOut,
        double[] matrix,
        double[] offset
    )
    {
        double tx = blackIn.X - IccPcs.D50X;
        double ty = blackIn.Y - IccPcs.D50Y;
        double tz = blackIn.Z - IccPcs.D50Z;
        matrix[0] = (blackOut.X - IccPcs.D50X) / tx;
        matrix[4] = (blackOut.Y - IccPcs.D50Y) / ty;
        matrix[8] = (blackOut.Z - IccPcs.D50Z) / tz;
        offset[0] = -IccPcs.D50X * (blackOut.X - blackIn.X) / tx;
        offset[1] = -IccPcs.D50Y * (blackOut.Y - blackIn.Y) / ty;
        offset[2] = -IccPcs.D50Z * (blackOut.Z - blackIn.Z) / tz;
    }

    // A v2 display profile's media white point is taken as D50, as is a missing one.
    internal static (double X, double Y, double Z) MediaWhitePoint(IccProfileData data) =>
        data.MediaWhitePoint is { } white && !(data.MajorVersion < 4 && data.DeviceClass == IccSignature.DisplayClass)
            ? white
            : (IccPcs.D50X, IccPcs.D50Y, IccPcs.D50Z);

    // The connection space is D50, as a profile stores its colourants; ColorProfile.RgbToXyz is adapted to D65, and
    // is all a built-in has.
    private static Matrix3 D50Colorants(ColorProfile profile, IccProfileData data) =>
        data.Colorants ?? Matrix3.BradfordD50ToD65.Inverse().Multiply(profile.RgbToXyz);

    private static ToneCurve? GrayCurve(IccProfileData data) => data.ColorSpace == IccSignature.Gray ? data.GrayTrc : null;

    private static double[] ToArray(Matrix3 matrix, double scale)
    {
        var values = new double[9];
        for (int column = 0; column < 3; column++)
        {
            matrix.Apply(
                column == 0 ? 1f : 0f,
                column == 1 ? 1f : 0f,
                column == 2 ? 1f : 0f,
                out float x,
                out float y,
                out float z
            );
            values[column] = x * scale;
            values[3 + column] = y * scale;
            values[6 + column] = z * scale;
        }
        return values;
    }
}
