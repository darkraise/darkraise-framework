// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/cmspcs.c
// Version: Little CMS 2.19.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Color.Icc;

/// <summary>The connection-space constants and the Lab and XYZ conversions of LittleCMS's <c>cmspcs.c</c>.</summary>
internal static class IccPcs
{
    /// <summary>The largest XYZ value the 16-bit connection space holds: 1 + 32767/32768.</summary>
    public const double MaxXyz = 1.0 + (32767.0 / 32768.0);

    public const double D50X = 0.9642;
    public const double D50Y = 1.0;
    public const double D50Z = 0.8249;

    /// <summary>
    /// A <c>lut16Type</c> table stores Lab in the v2 encoding, where 0xFF00 is the top of the range; a pipeline
    /// carries the v4 encoding, where 0xFFFF is.
    /// </summary>
    public const double LabV2ToV4 = 65535.0 / 65280.0;

    public const double LabV4ToV2 = 65280.0 / 65535.0;

    public static (double X, double Y, double Z) LabToXyz(double l, double a, double b)
    {
        double y = (l + 16.0) / 116.0;
        double x = y + (0.002 * a);
        double z = y - (0.005 * b);
        return (InverseF(x) * D50X, InverseF(y) * D50Y, InverseF(z) * D50Z);
    }

    public static (double L, double A, double B) XyzToLab(double x, double y, double z)
    {
        double fx = F(x / D50X);
        double fy = F(y / D50Y);
        double fz = F(z / D50Z);
        return ((116.0 * fy) - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    private static double F(double t)
    {
        const double Limit = 24.0 / 116.0 * (24.0 / 116.0) * (24.0 / 116.0);
        return t <= Limit ? (841.0 / 108.0 * t) + (16.0 / 116.0) : Math.Pow(t, 1.0 / 3.0);
    }

    private static double InverseF(double t)
    {
        const double Limit = 24.0 / 116.0;
        return t <= Limit ? 108.0 / 841.0 * (t - (16.0 / 116.0)) : t * t * t;
    }
}
