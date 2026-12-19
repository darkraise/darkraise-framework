// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/cms/transfer_functions.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Color;

// BT.2100-2's HLG and PQ (TF_HLG_Base and TF_PQ_Base). "Display" is linear light normalised to [0, 1], "encoded" the
// nonlinear signal. Negative inputs are mirrored, f(-x) = -f(x).
internal static class JxlTransferFunctions
{
    private const double HlgA = 0.17883277;
    private const double HlgRa = 1.0 / HlgA;
    private const double HlgB = 1 - (4 * HlgA);
    private const double HlgC = 0.5599107295;
    private const double HlgDiv12 = 1.0 / 12;

    private const double PqM1 = 2610.0 / 16384;
    private const double PqM2 = 2523.0 / 4096 * 128;
    private const double PqC1 = 3424.0 / 4096;
    private const double PqC2 = 2413.0 / 4096 * 32;
    private const double PqC3 = 2392.0 / 4096 * 32;

    // HLG's EOTF; the OOTF is the identity (system gamma 1 at 334 nits).
    public static double HlgDisplayFromEncoded(double e) => HlgInvOetf(e);

    public static double HlgEncodedFromDisplay(double d) => HlgOetf(d);

    public static double PqDisplayFromEncoded(float displayIntensityTarget, double e)
    {
        if (e == 0.0)
            return 0.0;
        double originalSign = e;
        e = Math.Abs(e);
        double xp = Math.Pow(e, 1.0 / PqM2);
        double num = Math.Max(xp - PqC1, 0.0);
        double den = PqC2 - (PqC3 * xp);
        double d = Math.Pow(num / den, 1.0 / PqM1);
        return CopySignF(d * (10000.0f / displayIntensityTarget), originalSign);
    }

    public static double PqEncodedFromDisplay(float displayIntensityTarget, double d)
    {
        if (d == 0.0)
            return 0.0;
        double originalSign = d;
        d = Math.Abs(d);
        double xp = Math.Pow(d * (displayIntensityTarget * (1.0f / 10000.0f)), PqM1);
        double num = PqC1 + (xp * PqC2);
        double den = 1.0 + (xp * PqC3);
        double e = Math.Pow(num / den, PqM2);
        return CopySignF(e, originalSign);
    }

    private static double HlgOetf(double s)
    {
        if (s == 0.0)
            return 0.0;
        double originalSign = s;
        s = Math.Abs(s);
        if (s <= HlgDiv12)
            return CopySignF(Math.Sqrt(3.0 * s), originalSign);
        double e = (HlgA * Math.Log((12 * s) - HlgB)) + HlgC;
        return CopySignF(e, originalSign);
    }

    private static double HlgInvOetf(double e)
    {
        if (e == 0.0)
            return 0.0;
        double originalSign = e;
        e = Math.Abs(e);
        if (e <= 0.5)
            return CopySignF(e * e * (1.0 / 3), originalSign);
        double s = (Math.Exp((e - HlgC) * HlgRa) + HlgB) * HlgDiv12;
        return CopySignF(s, originalSign);
    }

    // libjxl calls copysignf on these doubles, so every result is rounded to float.
    private static double CopySignF(double magnitude, double sign) => MathF.CopySign((float)magnitude, (float)sign);
}
