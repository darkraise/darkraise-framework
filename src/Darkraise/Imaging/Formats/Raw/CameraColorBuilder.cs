// Origin: https://dechifro.org/dcraw/dcraw.c (cam_xyz_coeff, pseudoinverse)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>Turns a camera's matrix and neutral into the numbers the develop pipeline takes.</summary>
internal static class CameraColorBuilder
{
    // Below this the normalised matrix maps two of its primaries to the same colour for any use.
    private const double SmallestDeterminant = 1e-9;

    // LibRaw's, not dcraw's own: dcraw rounds to six digits, which moves the result by up to 5e-4.
    private static ReadOnlySpan<double> LinearSrgbToXyz =>
        [0.4124564, 0.3575761, 0.1804375, 0.2126729, 0.7151522, 0.0721750, 0.0193339, 0.1191920, 0.9503041];

    /// <summary>
    /// The colour facts of a camera, in LibRaw's convention: <see cref="RawCameraColor.RgbCam"/> from the row-normalised
    /// inverse of the camera's sRGB response, <see cref="RawCameraColor.PreMul"/> the reciprocals of its row sums.
    /// </summary>
    /// <param name="xyzToCamera">The matrix from XYZ (D65) to the camera's red, green and blue: nine numbers, row by row.</param>
    /// <param name="asShotGains">The as-shot gains of red, green and blue, or empty when the file does not state them.</param>
    /// <param name="make">The make as the file names it.</param>
    /// <param name="model">The model as the file names it.</param>
    /// <exception cref="MalformedFileException">The matrix is not finite or has no inverse.</exception>
    public static RawCameraColor Create(
        ReadOnlySpan<double> xyzToCamera,
        ReadOnlySpan<double> asShotGains,
        string make,
        string model
    )
    {
        Span<double> camera = stackalloc double[9];
        Multiply(xyzToCamera, LinearSrgbToXyz, camera);

        float[] daylightGains = new float[4];
        for (int row = 0; row < 3; row++)
        {
            Span<double> response = camera.Slice(row * 3, 3);
            double sum = response[0] + response[1] + response[2];
            foreach (ref double value in response)
                value /= sum;
            daylightGains[row] = (float)(1 / sum);
        }

        // A NaN fails the comparison too.
        if (!(Math.Abs(Determinant(camera)) > SmallestDeterminant))
            throw new MalformedFileException("The camera's colour matrix has no inverse.");

        Span<double> inverse = stackalloc double[9];
        PseudoInverse(camera, inverse);
        float[] cameraToRgb = new float[12];
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
                cameraToRgb[row * 4 + column] = (float)inverse[column * 3 + row];
        }

        if (cameraToRgb.Any(value => !float.IsFinite(value)) || daylightGains.Any(value => !float.IsFinite(value)))
            throw new MalformedFileException("The camera's colour matrix is not finite.");

        return new RawCameraColor(Gains(asShotGains), daylightGains, cameraToRgb, make, model);
    }

    /// <summary>
    /// The facts of a file that states no matrix: a unit matrix and unit <see cref="RawCameraColor.PreMul"/>, as LibRaw gives.
    /// </summary>
    public static RawCameraColor WithoutMatrix(ReadOnlySpan<double> asShotGains, string make, string model) =>
        new(Gains(asShotGains), [1, 1, 1, 0], [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0], make, model);

    /// <summary>The product of two matrices of three rows and columns.</summary>
    public static void Multiply(ReadOnlySpan<double> left, ReadOnlySpan<double> right, Span<double> product)
    {
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                double sum = 0;
                for (int k = 0; k < 3; k++)
                    sum += left[row * 3 + k] * right[k * 3 + column];
                product[row * 3 + column] = sum;
            }
        }
    }

    // Zeros, not LibRaw's 0, 1, 0, 0, for a file that states no balance: the develop pipeline takes a green gain of 0 for
    // "not recorded", and would multiply red and blue by LibRaw's zeros.
    private static float[] Gains(ReadOnlySpan<double> asShot) =>
        asShot.IsEmpty ? [0, 0, 0, 0] : [(float)asShot[0], (float)asShot[1], (float)asShot[2], 0];

    // Row i of the result is what dcraw calls out[i]: the inverse, transposed.
    private static void PseudoInverse(ReadOnlySpan<double> matrix, Span<double> inverse)
    {
        Span<double> work = stackalloc double[18];
        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 6; j++)
                work[i * 6 + j] = j == i + 3 ? 1 : 0;
            for (int j = 0; j < 3; j++)
            {
                for (int k = 0; k < 3; k++)
                    work[i * 6 + j] += matrix[k * 3 + i] * matrix[k * 3 + j];
            }
        }

        for (int i = 0; i < 3; i++)
        {
            double pivot = work[i * 6 + i];
            for (int j = 0; j < 6; j++)
                work[i * 6 + j] /= pivot;
            for (int k = 0; k < 3; k++)
            {
                if (k == i)
                    continue;

                double factor = work[k * 6 + i];
                for (int j = 0; j < 6; j++)
                    work[k * 6 + j] -= work[i * 6 + j] * factor;
            }
        }

        for (int i = 0; i < 3; i++)
        {
            for (int j = 0; j < 3; j++)
            {
                double sum = 0;
                for (int k = 0; k < 3; k++)
                    sum += work[j * 6 + k + 3] * matrix[i * 3 + k];
                inverse[i * 3 + j] = sum;
            }
        }
    }

    private static double Determinant(ReadOnlySpan<double> m) =>
        m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
}
