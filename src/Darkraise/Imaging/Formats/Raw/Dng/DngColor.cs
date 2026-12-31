namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>Reads a DNG's colour tags, all of which are in the first directory.</summary>
internal static class DngColor
{
    private const double D65Kelvin = 6504;

    // Also taken for an illuminant that is unknown, custom or not stated: the middle of the usual ones, so any daylight a
    // file does name comes before it and tungsten after it.
    private const double D50Kelvin = 5003;

    // Of two at the same distance the first here is taken: writers put daylight second.
    private static readonly (ushort Matrix, ushort Calibration, ushort Illuminant)[] s_calibrations =
    [
        (DngTags.ColorMatrix2, DngTags.CameraCalibration2, DngTags.CalibrationIlluminant2),
        (DngTags.ColorMatrix1, DngTags.CameraCalibration1, DngTags.CalibrationIlluminant1),
        (DngTags.ColorMatrix3, DngTags.CameraCalibration3, DngTags.CalibrationIlluminant3),
    ];

    /// <param name="first">The file's first directory.</param>
    /// <param name="hasColor">Whether the raw picture has colours; one of grey takes no matrix and no gains.</param>
    /// <exception cref="UnsupportedFormatException">The matrix is one of another count of colours than three.</exception>
    /// <exception cref="MalformedFileException">A calibration is not finite, or the camera's matrix has no inverse.</exception>
    public static RawCameraColor Read(DngDirectory first, bool hasColor)
    {
        string make = first.Text(DngTags.Make);
        string model = first.Text(DngTags.Model);
        if (model.Length == 0)
            model = first.Text(DngTags.UniqueCameraModel);
        if (!hasColor)
            return CameraColorBuilder.WithoutMatrix([], make, model);

        double[] neutral = Numbers(first, DngTags.AsShotNeutral, 3, asFloats: true);
        if (XyzToCamera(first) is not { } matrix)
            return CameraColorBuilder.WithoutMatrix(Reciprocals(neutral), make, model);

        if (!first.Has(DngTags.AsShotNeutral))
            neutral = NeutralOfWhite(matrix, first.Numbers(DngTags.AsShotWhiteXY, 2));
        return CameraColorBuilder.Create(matrix, Reciprocals(neutral), make, model);
    }

    // The matrix calibrated nearest daylight, times the camera's own calibration and the analog balance; null without one.
    private static double[]? XyzToCamera(DngDirectory first)
    {
        double nearest = double.PositiveInfinity;
        (ushort Matrix, ushort Calibration, ushort Illuminant)? chosen = null;
        foreach (var calibration in s_calibrations)
        {
            double distance = Math.Abs(1e6 / Kelvin(first.Integer(calibration.Illuminant) ?? 0) - 1e6 / D65Kelvin);
            if (first.Has(calibration.Matrix) && distance < nearest)
                (chosen, nearest) = (calibration, distance);
        }

        if (chosen is not var (matrixTag, calibrationTag, _))
            return null;
        if (first.Count(matrixTag) != 9)
        {
            throw new UnsupportedFormatException(
                $"A colour matrix of {first.Count(matrixTag)} numbers is not supported, only one of three colours."
            );
        }

        bool asFloats = first.Has(DngTags.ColorMatrix2);
        double[] matrix = Numbers(first, matrixTag, 9, asFloats);
        if (first.Has(calibrationTag) && SameReferenceCamera(first))
        {
            double[] calibration = Numbers(first, calibrationTag, 9, asFloats);
            if (calibration.Length != 9)
                throw new MalformedFileException($"The camera calibration in tag {calibrationTag} is not of three colours.");

            double[] product = new double[9];
            CameraColorBuilder.Multiply(calibration, matrix, product);
            matrix = product;
        }

        Balance(first, matrix, asFloats);
        return matrix;
    }

    // Chapter 6: the calibration was measured against the reference camera of the profile, or it is not used.
    private static bool SameReferenceCamera(DngDirectory first) =>
        first.Text(DngTags.CameraCalibrationSignature) == first.Text(DngTags.ProfileCalibrationSignature);

    private static void Balance(DngDirectory first, double[] matrix, bool asFloats)
    {
        if (!first.Has(DngTags.AnalogBalance))
            return;

        double[] balance = Numbers(first, DngTags.AnalogBalance, 3, asFloats);
        if (balance.Length != 3 || !balance.All(gain => gain > 0 && double.IsFinite(gain)))
            throw new MalformedFileException($"The analog balance {string.Join(", ", balance)} is not three gains.");

        for (int i = 0; i < matrix.Length; i++)
            matrix[i] *= balance[i / 3];
    }

    // LibRaw keeps the neutral in floats, and the matrices too where a file has two calibrations. The X-Trans interpolation
    // compares sums made with the result, so its last bit decides whole samples.
    private static double[] Numbers(DngDirectory first, ushort tag, int most, bool asFloats)
    {
        double[] values = first.Numbers(tag, most);
        return asFloats ? Array.ConvertAll(values, value => (double)(float)value) : values;
    }

    // The camera's answer to a white of luminance 1 at the chromaticity.
    private static double[] NeutralOfWhite(double[] matrix, double[] white)
    {
        if (white is not [var x, var y])
            return [];

        double[] neutral = new double[3];
        for (int row = 0; row < 3; row++)
            neutral[row] = (matrix[row * 3] * x + matrix[row * 3 + 1] * y + matrix[row * 3 + 2] * (1 - x - y)) / y;
        return neutral;
    }

    // Cameras write zeros where they have no white balance; that counts as none stated.
    private static double[] Reciprocals(double[] neutral)
    {
        double[] gains = Array.ConvertAll(neutral, value => 1 / value);
        return gains.Length == 3 && gains.All(gain => (float)gain is > 0 and < float.PositiveInfinity) ? gains : [];
    }

    // EXIF's LightSource codes; the fluorescent ones in the middle of the range EXIF gives.
    private static double Kelvin(long lightSource) =>
        lightSource switch
        {
            1 or 4 or 9 => 5500,
            2 or 14 => 4150,
            3 => 2850,
            10 => 6500,
            11 or 22 => 7504,
            12 => 6400,
            13 => 5050,
            15 => 3525,
            16 => 2925,
            17 => 2856,
            18 => 4874,
            19 => 6774,
            20 => 5503,
            21 => D65Kelvin,
            24 => 3200,
            _ => D50Kelvin,
        };
}
