// Origin: https://aomedia.googlesource.com/aom/+/refs/tags/v3.14.1 av1/encoder/rd.c, av1/encoder/rd.h
// Version: libaom 3.14.1, ported to C#.
// Licence: BSD 2-Clause with the Alliance for Open Media Patent License 1.0 (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Codecs.Avif.Av1.Rd;

// The encoder's rate-distortion arithmetic, and the only code under Codecs/Avif that may take a square root (spec 6.4,
// AvifDeterminismGuardTests). libaom's log, exp and pow results depend on the platform's math library, so every call
// the ported speed-6 and speed-9 paths reach goes through a form here whose result is the same on every system; the
// site table in tools/conformance/av1_vectors.py lists them and why the others are not reached. Square roots are
// IEEE-exact, so Sqrt wraps Math.Sqrt and MathF.Sqrt.
internal static class Av1Math
{
    private const int ProbCostShift = 9;
    private const int MaxXsqQ10 = 245727;

    private const double Sqrt2 = 1.4142135623730951;

    // ln 2 split so that k * Ln2Hi is exact for |k| < 2^20.
    private const double Ln2Hi = 6.93147180369123816490e-01;
    private const double Ln2Lo = 1.90821492927058770002e-10;

    // Below this, 1 + x is not exact in double for a float x, and log1p(x) = x - x^2 / 2 to well within a double ulp.
    private const double SmallLog1P = 1.0 / (1 << 29);

    // av1_compute_rd_mult for a key frame (KF_UPDATE, not a stat-consumption stage) at tune=psnr, from the frame's dc
    // step av1_dc_quant_QTX(qindex, 0, depth); def_kf_rd_multiplier takes the step, as libaom passes it.
    public static int RdMult(int dcStep, int bitDepth)
    {
        long rdmult = (long)dcStep * dcStep;
        rdmult = (long)(rdmult * (3.3 + (0.0015 * dcStep)));
        rdmult = bitDepth switch
        {
            8 => rdmult,
            10 => RoundPowerOfTwo(rdmult, 4),
            12 => RoundPowerOfTwo(rdmult, 8),
            _ => throw new ArgumentOutOfRangeException(nameof(bitDepth), bitDepth, "The bit depth is 8, 10 or 12."),
        };
        return rdmult > 0 ? (int)Math.Min(rdmult, int.MaxValue) : 1;
    }

    // av1_model_rd_from_var_lapndz: the rate (in 1/512 bits) and distortion of a Laplacian source of the given variance,
    // summed over 2^log2Pixels pixels, under a uniform quantizer of step qstep.
    public static (int Rate, long Distortion) ModelRdFromVarLapndz(long variance, int log2Pixels, int qstep)
    {
        if (variance == 0)
            return (0, 0);
        ulong xsq64 = ((((ulong)qstep * (ulong)qstep) << (log2Pixels + 10)) + (ulong)(variance >> 1)) / (ulong)variance;
        int xsq = (int)Math.Min(xsq64, MaxXsqQ10);
        (int rateQ10, int distortionQ10) = ModelRdNorm(xsq);
        int rate = (int)RoundPowerOfTwo((long)rateQ10 << log2Pixels, 10 - ProbCostShift);
        long distortion = ((variance * distortionQ10) + 512) >> 10;
        return (rate, distortion);
    }

    // log1pf for finite x > -1: log(1 + x) in double, rounded once to float. For |x| >= 2^-29, 1 + x is exact in
    // double, and Log's error of about one double ulp changes the float only when log(1 + x) lies within 2^-52 relative
    // of a float rounding boundary.
    public static float Log1P(float x)
    {
        double wide = x;
        if (Math.Abs(wide) < SmallLog1P)
            return (float)(wide - (wide * wide * 0.5));
        return (float)Log(1.0 + wide);
    }

    // log1p in double for x = n / 16 with n a non-negative integer below 2^48, where 1 + x is exact.
    public static double Log1P(double x) => x == 0 ? 0 : Log(1.0 + x);

    public static double Sqrt(double x) => Math.Sqrt(x);

    public static float Sqrt(float x) => MathF.Sqrt(x);

    // log(u) for a positive normal u: u = 2^k * m with m in [sqrt(2)/2, sqrt(2)], exactly; then with f = m - 1
    // (exact) and s = f / (2 + f), log(m) = 2 atanh(s) = f - s * (f - R), R = sum over n >= 1 of 2 s^2n / (2n + 1),
    // whose terms past n = 11 are below 2^-55 of the result because s^2 <= 0.0295.
    private static double Log(double u)
    {
        long bits = BitConverter.DoubleToInt64Bits(u);
        int k = (int)(bits >> 52) - 1023;
        double m = BitConverter.Int64BitsToDouble((bits & 0x000F_FFFF_FFFF_FFFFL) | 0x3FF0_0000_0000_0000L);
        if (m > Sqrt2)
        {
            m *= 0.5;
            k++;
        }

        double f = m - 1.0;
        double s = f / (2.0 + f);
        double z = s * s;
        double sum = LogSeries[^1];
        for (int n = LogSeries.Length - 2; n >= 0; n--)
            sum = LogSeries[n] + (z * sum);
        double r = z * sum;
        return (k * Ln2Hi) + (f - ((s * (f - r)) - (k * Ln2Lo)));
    }

    // model_rd_norm: rate_tab_q10 and dist_tab_q10, sampled at the four most significant bits of x^2 + 8 / 256 and
    // interpolated linearly.
    private static (int Rate, int Distortion) ModelRdNorm(int xsqQ10)
    {
        int tmp = (xsqQ10 >> 2) + 8;
        int k = BitOperations.Log2((uint)tmp) - 3;
        int xq = (k << 3) + ((tmp >> k) & 0x7);
        const int OneQ10 = 1 << 10;
        int aQ10 = ((xsqQ10 - XsqIqQ10[xq]) << 10) >> (2 + k);
        int bQ10 = OneQ10 - aQ10;
        return (
            ((RateTabQ10[xq] * bQ10) + (RateTabQ10[xq + 1] * aQ10)) >> 10,
            ((DistTabQ10[xq] * bQ10) + (DistTabQ10[xq + 1] * aQ10)) >> 10
        );
    }

    private static long RoundPowerOfTwo(long value, int n) => (value + ((1L << n) >> 1)) >> n;

    // 2 / (2n + 1) for n = 1 to 11: the atanh series of Log.
    private static ReadOnlySpan<double> LogSeries =>
        [2.0 / 3, 2.0 / 5, 2.0 / 7, 2.0 / 9, 2.0 / 11, 2.0 / 13, 2.0 / 15, 2.0 / 17, 2.0 / 19, 2.0 / 21, 2.0 / 23];

    // csharpier-ignore-start
    private static ReadOnlySpan<int> RateTabQ10 =>
    [
        65536, 6086, 5574, 5275, 5063, 4899, 4764, 4651, 4553, 4389, 4255, 4142,
        4044,  3958, 3881, 3811, 3748, 3635, 3538, 3453, 3376, 3307, 3244, 3186,
        3133,  3037, 2952, 2877, 2809, 2747, 2690, 2638, 2589, 2501, 2423, 2353,
        2290,  2232, 2179, 2130, 2084, 2001, 1928, 1862, 1802, 1748, 1698, 1651,
        1608,  1530, 1460, 1398, 1342, 1290, 1243, 1199, 1159, 1086, 1021, 963,
        911,   864,  821,  781,  745,  680,  623,  574,  530,  490,  455,  424,
        395,   345,  304,  269,  239,  213,  190,  171,  154,  126,  104,  87,
        73,    61,   52,   44,   38,   28,   21,   16,   12,   10,   8,    6,
        5,     3,    2,    1,    1,    1,    0,    0,
    ];

    private static ReadOnlySpan<int> DistTabQ10 =>
    [
        0,    0,    1,    1,    1,    2,    2,    2,    3,    3,    4,    5,
        5,    6,    7,    7,    8,    9,    11,   12,   13,   15,   16,   17,
        18,   21,   24,   26,   29,   31,   34,   36,   39,   44,   49,   54,
        59,   64,   69,   73,   78,   88,   97,   106,  115,  124,  133,  142,
        151,  167,  184,  200,  215,  231,  245,  260,  274,  301,  327,  351,
        375,  397,  418,  439,  458,  495,  528,  559,  587,  613,  637,  659,
        680,  717,  749,  777,  801,  823,  842,  859,  874,  899,  919,  936,
        949,  960,  969,  977,  983,  994,  1001, 1006, 1010, 1013, 1015, 1017,
        1018, 1020, 1022, 1022, 1023, 1023, 1023, 1024,
    ];

    private static ReadOnlySpan<int> XsqIqQ10 =>
    [
        0,      4,      8,      12,     16,     20,     24,     28,     32,
        40,     48,     56,     64,     72,     80,     88,     96,     112,
        128,    144,    160,    176,    192,    208,    224,    256,    288,
        320,    352,    384,    416,    448,    480,    544,    608,    672,
        736,    800,    864,    928,    992,    1120,   1248,   1376,   1504,
        1632,   1760,   1888,   2016,   2272,   2528,   2784,   3040,   3296,
        3552,   3808,   4064,   4576,   5088,   5600,   6112,   6624,   7136,
        7648,   8160,   9184,   10208,  11232,  12256,  13280,  14304,  15328,
        16352,  18400,  20448,  22496,  24544,  26592,  28640,  30688,  32736,
        36832,  40928,  45024,  49120,  53216,  57312,  61408,  65504,  73696,
        81888,  90080,  98272,  106464, 114656, 122848, 131040, 147424, 163808,
        180192, 196576, 212960, 229344, 245728,
    ];
    // csharpier-ignore-end
}
