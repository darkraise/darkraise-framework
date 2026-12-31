// Origin: https://github.com/Kalpanika/x3f (src/x3f_process.c, src/x3f_meta.c, src/x3f_matrix.c)
// Version: commit e8b48cac0de92c1f0e694ac87a9e0fc31d65cbe3, ported to C#.
// Licence: BSD 3-clause, Copyright 2015 Roland Karlsson, Erik Karlsson and Mark Roden (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Formats.Raw.Sigma;

/// <summary>The colours of a Foveon sensor, whose settings hold a matrix and three gains for each white balance.</summary>
internal static class X3fColor
{
    private const string Automatic = "Auto";

    private static ReadOnlySpan<double> SrgbToXyz => [0.4124, 0.3576, 0.1805, 0.2126, 0.7152, 0.0722, 0.0193, 0.1192, 0.9505];
    private static ReadOnlySpan<double> D65 => [0.95047, 1, 1.08883];

    // The origin does not know the last one, of the sd Quattro H: 4, 4 and 2 at its lowest speed. Without it that camera's
    // pictures are twice as blue as its own previews.
    private static readonly string[] s_factors =
    [
        "SensorAdjustmentGainFact",
        "TempGainFact",
        "FNumberGainFact",
        "DigitalISOGain",
    ];

    /// <summary>
    /// The camera's facts under the as-shot balance: its gains, its matrix, and the gains for daylight. When the settings hold
    /// no numbers for that balance, those of the automatic one, and without them the unit matrix.
    /// </summary>
    /// <param name="camf">The settings.</param>
    /// <param name="balance">The balance's name in the file's header; the settings' own number for it comes first.</param>
    /// <param name="make">The maker's name.</param>
    /// <param name="model">The model.</param>
    /// <exception cref="MalformedFileException">The settings are damaged, or the matrix has no inverse.</exception>
    public static RawCameraColor Read(X3fCamf camf, string balance, string make, string model)
    {
        balance = camf.Unsigned("WhiteBalance") is { } number ? NameOf(number) : balance;
        // The Quattros' lists do not hold a balance by a colour temperature, 11.
        if (Gains(camf, balance).Length == 0)
            balance = Automatic;
        double[] gains = Gains(camf, balance);
        double[] matrix = BalancedToXyz(camf, balance);
        if (gains.Length == 0 || matrix.Length == 0)
            return CameraColorBuilder.WithoutMatrix(gains, make, model);

        // A balance has a matrix of its own, from channels that are equal for white. One matrix from XYZ to the unbalanced
        // channels stands for both here, so what a channel answers to daylight comes from the gains for that.
        double[] daylight = Gains(camf, "Daylight") is { Length: not 0 } stated ? stated : gains;
        double[] xyzToCamera = Inverse(matrix);
        for (int i = 0; i < xyzToCamera.Length; i++)
            xyzToCamera[i] /= daylight[i / 3];
        return CameraColorBuilder.Create(xyzToCamera, gains, make, model);
    }

    // As the lists spell them, which the origin does not do for 3 and 6.
    private static string NameOf(uint balance) =>
        balance switch
        {
            2 => "Sunlight",
            3 => "Shade",
            4 => "Overcast",
            5 => "Incandescent",
            6 => "Fluorescent",
            7 => "Flash",
            8 => "Custom",
            12 => "AutoLSP",
            _ => Automatic,
        };

    // Empty when there are none, or not three gains above 0.
    private static double[] Gains(X3fCamf camf, string balance)
    {
        double[] gains = ForBalance(camf, "WhiteBalanceGains", balance, 3);
        if (gains.Length == 0)
            gains = ForBalance(camf, "DP1_WhiteBalanceGains", balance, 3);
        if (gains.Length == 0 && RawToXyz(camf, balance) is { Length: not 0 } rawToXyz)
            gains = Array.ConvertAll(Neutral(rawToXyz), response => 1 / response);
        if (gains.Length == 0)
            return [];

        foreach (string name in s_factors)
        {
            double[] factors = camf.Numbers(name, X3fNumber.Float, 3);
            for (int i = 0; i < factors.Length; i++)
                gains[i] *= factors[i];
        }

        return Array.TrueForAll(gains, gain => gain > 0 && float.IsNormal((float)gain)) ? gains : [];
    }

    // From the raw channels after their gains to XYZ; empty when there is none.
    private static double[] BalancedToXyz(X3fCamf camf, string balance)
    {
        double[] toSrgb = ForBalance(camf, "WhiteBalanceColorCorrections", balance, 3, 3);
        if (toSrgb.Length == 0)
            toSrgb = ForBalance(camf, "DP1_WhiteBalanceColorCorrections", balance, 3, 3);
        if (toSrgb.Length != 0)
            return Product(SrgbToXyz, toSrgb);

        double[] matrix = RawToXyz(camf, balance);
        if (matrix.Length == 0)
            return [];
        double[] neutral = Neutral(matrix);
        for (int i = 0; i < matrix.Length; i++)
            matrix[i] *= neutral[i % 3];
        return matrix;
    }

    private static double[] RawToXyz(X3fCamf camf, string balance)
    {
        double[] cameraToXyz = ForBalance(camf, "WhiteBalanceIlluminants", balance, 3, 3);
        double[] correction = ForBalance(camf, "WhiteBalanceCorrections", balance, 3, 3);
        return cameraToXyz.Length == 0 || correction.Length == 0 ? [] : Product(correction, cameraToXyz);
    }

    // What the channels answer to white.
    private static double[] Neutral(ReadOnlySpan<double> rawToXyz)
    {
        double[] inverse = Inverse(rawToXyz);
        double[] neutral = new double[3];
        for (int i = 0; i < inverse.Length; i++)
            neutral[i / 3] += inverse[i] * D65[i % 3];
        return neutral;
    }

    // The SD1 calls the balance "Daylight" in its header and "Sunlight" in its lists.
    private static double[] ForBalance(X3fCamf camf, string list, string balance, params ReadOnlySpan<int> sizes)
    {
        string? name = camf.Look(list, balance);
        if (name is null && balance == "Daylight")
            name = camf.Look(list, "Sunlight");
        return name is null ? [] : camf.Numbers(name, X3fNumber.Float, sizes);
    }

    private static double[] Product(ReadOnlySpan<double> left, ReadOnlySpan<double> right)
    {
        double[] product = new double[9];
        CameraColorBuilder.Multiply(left, right, product);
        return product;
    }

    // Not finite when the matrix has none, which the caller of CameraColorBuilder hears of.
    private static double[] Inverse(ReadOnlySpan<double> m)
    {
        double a = m[4] * m[8] - m[5] * m[7];
        double b = m[5] * m[6] - m[3] * m[8];
        double c = m[3] * m[7] - m[4] * m[6];
        double determinant = m[0] * a + m[1] * b + m[2] * c;
        double[] inverse =
        [
            a,
            m[2] * m[7] - m[1] * m[8],
            m[1] * m[5] - m[2] * m[4],
            b,
            m[0] * m[8] - m[2] * m[6],
            m[2] * m[3] - m[0] * m[5],
            c,
            m[1] * m[6] - m[0] * m[7],
            m[0] * m[4] - m[1] * m[3],
        ];
        for (int i = 0; i < inverse.Length; i++)
            inverse[i] /= determinant;
        return inverse;
    }
}
