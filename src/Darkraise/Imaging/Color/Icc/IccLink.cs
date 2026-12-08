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
    // A lut16Type table stores Lab in the v2 encoding, where 0xFF00 is the top of the range; the pipeline carries v4.
    private const double LabV2ToV4 = 65535.0 / 65280.0;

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
        if (!IsMatrixShaper(target))
            throw new UnsupportedFormatException("The target profile has no matrix and tone curves.");

        // Compensation never applies to absolute colorimetric and always applies to a v4 target's perceptual and
        // saturation intents, whatever the caller asked.
        bool compensate =
            intent != RenderingIntent.AbsoluteColorimetric
            && (
                blackPointCompensation
                || (intent is RenderingIntent.Perceptual or RenderingIntent.Saturation && targetData.MajorVersion >= 4)
            );

        var stages = new List<IccStage>();
        uint sourcePcs = AddInputSide(stages, source, sourceData, intent);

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
            var blackOut = IccBlackPoint.Detect(target, intent);
            if (blackIn != blackOut)
                CompensateBlackPoint(blackIn, blackOut, matrix, offset);
        }

        // The offset applies to XYZ as the pipeline carries it, divided by the largest encodable value.
        for (int i = 0; i < 3; i++)
            offset[i] /= IccPcs.MaxXyz;

        AddConversion(stages, sourcePcs, targetData.ConnectionSpace, matrix, offset);

        if (targetData.ConnectionSpace == IccSignature.Lab)
            stages.Add(IccLabToXyzStage.Instance);
        stages.Add(new IccMatrixStage(ToArray(D50Colorants(target).Inverse(), IccPcs.MaxXyz)));
        stages.Add(new IccToneCurveStage(target.Trc, toLinear: false));
        return new IccPipeline(stages);
    }

    internal static IccProfileData DataOf(ColorProfile profile) =>
        profile.Data
        ?? (profile.IccBytes.IsEmpty ? IccProfileData.BuiltIn : IccReader.Read(profile.IccBytes, CancellationToken.None));

    // Every RGB profile the older reader made has its three colourants; a profile the new reader made carries tables.
    internal static bool IsMatrixShaper(ColorProfile profile) =>
        profile.ColorSpace == ColorSpaceClass.Rgb && profile.Data is null;

    /// <summary>The table index of an intent's <c>A2B</c> and <c>B2A</c> tags: absolute colorimetric reads relative's.</summary>
    internal static int TableIndex(RenderingIntent intent) =>
        intent switch
        {
            RenderingIntent.Perceptual => 0,
            RenderingIntent.Saturation => 2,
            _ => 1,
        };

    /// <summary>
    /// Appends the stages from the profile's device values to its connection space and returns that space: the
    /// intent's table, else the perceptual one, else the matrix and curves.
    /// </summary>
    internal static uint AddInputSide(List<IccStage> stages, ColorProfile profile, IccProfileData data, RenderingIntent intent)
    {
        IccLut? lut = data.DeviceToPcs[TableIndex(intent)] ?? data.DeviceToPcs[0];
        if (lut is not null)
        {
            stages.AddRange(lut.Stages());
            if (lut.IsLut16 && data.ConnectionSpace == IccSignature.Lab)
                stages.Add(IccMatrixStage.Scale(LabV2ToV4));
            return data.ConnectionSpace;
        }

        if (!IsMatrixShaper(profile))
            throw new UnsupportedFormatException("The source profile has no table and no matrix for this conversion.");
        stages.Add(new IccToneCurveStage(profile.Trc, toLinear: true));
        stages.Add(new IccMatrixStage(ToArray(D50Colorants(profile), 1.0 / IccPcs.MaxXyz)));
        if (data.ConnectionSpace == IccSignature.Lab)
            stages.Add(IccXyzToLabStage.Instance);
        return data.ConnectionSpace;
    }

    /// <summary>
    /// Appends the stages from the connection space <paramref name="from"/> to <paramref name="to"/>; the matrix
    /// and offset apply in XYZ and are left out when they change nothing.
    /// </summary>
    internal static void AddConversion(List<IccStage> stages, uint from, uint to, double[]? matrix, double[]? offset)
    {
        bool empty = matrix is null || offset is null || IsEmptyLayer(matrix, offset);
        if (from == IccSignature.Lab)
        {
            if (to == IccSignature.Lab && empty)
                return;
            stages.Add(IccLabToXyzStage.Instance);
        }
        if (!empty)
            stages.Add(new IccMatrixStage(matrix!, offset));
        if (to == IccSignature.Lab)
            stages.Add(IccXyzToLabStage.Instance);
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
    private static void CompensateBlackPoint(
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
    private static (double X, double Y, double Z) MediaWhitePoint(IccProfileData data) =>
        data.MediaWhitePoint is { } white && !(data.MajorVersion < 4 && data.DeviceClass == IccSignature.DisplayClass)
            ? white
            : (IccPcs.D50X, IccPcs.D50Y, IccPcs.D50Z);

    // ColorProfile.RgbToXyz is adapted to D65; the connection space is D50.
    private static Matrix3 D50Colorants(ColorProfile profile) => Matrix3.BradfordD50ToD65.Inverse().Multiply(profile.RgbToXyz);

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
