// Origin: https://github.com/ARM-software/optimized-routines/blob/v26.07/math/exp.c (log.c, pow.c, pow_common.h, math_err.c)
// Version: optimized-routines v26.07, ported to C#.
// Licence: MIT, elected from its MIT OR Apache-2.0 WITH LLVM-exception (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using static Darkraise.Imaging.Codecs.WebP.WebPMathData;

namespace Darkraise.Imaging.Codecs.WebP;

// exp, log and pow as libwebp's encode reference links them: optimized-routines built for x86-64 without FMA
// (HAVE_FAST_FMA 0, TOINT_INTRINSICS 0, EXP_USE_TOINT_NARROW 0, EXP_POLY_ORDER 5, LOG_POLY_ORDER 6,
// LOG_POLY1_ORDER 12, POW_LOG_POLY_ORDER 8, WANT_ROUNDING 1, WANT_ERRNO 0), so every result is bit-identical to the
// reference's. Every expression keeps the C source's order of operations: a reordering or a fused multiply-add changes
// result bits. opt_barrier_double, force_eval_double, eval_as_double, check_oflow and check_uflow are identities here.
internal static class WebPMath
{
    private const int ExpN = 1 << ExpTableBits;
    private const int LogN = 1 << LogTableBits;
    private const int PowLogN = 1 << PowLogTableBits;

    private const ulong LogOff = 0x3fe6000000000000;
    private const ulong PowLogOff = 0x3fe6955500000000;

    // asuint64 (1.0 - 0x1p-4) and asuint64 (1.0 + 0x1.09p-4): log's near-1 interval under LOG_POLY1_ORDER 12.
    private const ulong LogLo = 0x3fee000000000000;
    private const ulong LogHi = 0x3ff1090000000000;

    private const ulong InfinityBits = 0x7ff0000000000000;
    private const ulong OneBits = 0x3ff0000000000000;
    private const ulong NegativeInfinityBits = 0xfff0000000000000;

    // top12 of 0x1p-54, 512.0, 1024.0 and INFINITY.
    private const uint Top12Tiny = 0x3c9;
    private const uint Top12Large = 0x408;
    private const uint Top12Overflow = 0x409;
    private const uint Top12Infinity = 0x7ff;

    private const uint SignBias = 0x800 << ExpTableBits;

    private static readonly double InvLn2N = AsDouble(ExpInvLn2N);
    private static readonly double NegLn2HiN = AsDouble(ExpNegLn2HiN);
    private static readonly double NegLn2LoN = AsDouble(ExpNegLn2LoN);
    private static readonly double Shift = AsDouble(ExpShift);
    private static readonly double C2 = AsDouble(ExpPoly[0]);
    private static readonly double C3 = AsDouble(ExpPoly[1]);
    private static readonly double C4 = AsDouble(ExpPoly[2]);
    private static readonly double C5 = AsDouble(ExpPoly[3]);

    private static readonly double TwoPow1009 = AsDouble(0x7f00000000000000);
    private static readonly double TwoPowMinus1022 = AsDouble(0x0010000000000000);
    private static readonly double TwoPowMinus60 = AsDouble(0x3c30000000000000);
    private static readonly double TwoPowMinus767 = AsDouble(0x1000000000000000);
    private static readonly double TwoPow769 = AsDouble(0x7000000000000000);
    private const double TwoPow52 = 4503599627370496.0;
    private const double TwoPow27 = 134217728.0;
    private const double TwoPow15 = 32768.0;

    /// <summary>exp.c's <c>exp</c>.</summary>
    internal static double Exp(double x)
    {
        uint abstop;
        ulong ki,
            idx,
            top,
            sbits;
        double kd,
            z,
            r,
            r2,
            scale,
            tail,
            tmp;

        abstop = Top12(x) & 0x7ff;
        if (abstop - Top12Tiny >= Top12Large - Top12Tiny)
        {
            if (abstop - Top12Tiny >= 0x80000000)
                return 1.0 + x;
            if (abstop >= Top12Overflow)
            {
                if (AsUInt64(x) == NegativeInfinityBits)
                    return 0.0;
                if (abstop >= Top12Infinity)
                    return 1.0 + x;
                if ((AsUInt64(x) >> 63) != 0)
                    return MathUflow(0);
                else
                    return MathOflow(0);
            }

            abstop = 0;
        }

        z = InvLn2N * x;
        kd = z + Shift;
        ki = AsUInt64(kd);
        kd -= Shift;
        r = x + kd * NegLn2HiN + kd * NegLn2LoN;
        idx = 2 * (ki % ExpN);
        top = ki << (52 - ExpTableBits);
        tail = AsDouble(ExpTable[(int)idx]);
        sbits = ExpTable[(int)idx + 1] + top;
        r2 = r * r;
        tmp = tail + r + r2 * (C2 + r * C3) + r2 * r2 * (C4 + r * C5);
        if (abstop == 0)
            return ExpSpecialCase(tmp, sbits, ki);
        scale = AsDouble(sbits);
        return scale + scale * tmp;
    }

    /// <summary>log.c's <c>log</c>.</summary>
    internal static double Log(double x)
    {
        double w,
            z,
            r,
            r2,
            r3,
            y,
            invc,
            logc,
            kd,
            hi,
            lo;
        ulong ix,
            iz,
            tmp;
        uint top;
        int k,
            i;

        ix = AsUInt64(x);
        top = (uint)(AsUInt64(x) >> 48);

        if (ix - LogLo < LogHi - LogLo)
        {
            if (ix == OneBits)
                return 0;
            r = x - 1.0;
            r2 = r * r;
            r3 = r * r2;
            y =
                r3
                * (
                    LogB(1)
                    + r * LogB(2)
                    + r2 * LogB(3)
                    + r3 * (LogB(4) + r * LogB(5) + r2 * LogB(6) + r3 * (LogB(7) + r * LogB(8) + r2 * LogB(9) + r3 * LogB(10)))
                );
            w = r * TwoPow27;
            double rhi = r + w - w;
            double rlo = r - rhi;
            w = rhi * rhi * LogB(0);
            hi = r + w;
            lo = r - hi + w;
            lo += LogB(0) * rlo * (rhi + r);
            y += lo;
            y += hi;
            return y;
        }

        if (top - 0x0010 >= 0x7ff0 - 0x0010)
        {
            if (ix * 2 == 0)
                return MathDivZero(1);
            if (ix == InfinityBits)
                return x;
            if ((top & 0x8000) != 0 || (top & 0x7ff0) == 0x7ff0)
                return MathInvalid(x);
            ix = AsUInt64(x * TwoPow52);
            ix -= 52UL << 52;
        }

        tmp = ix - LogOff;
        i = (int)((tmp >> (52 - LogTableBits)) % LogN);
        k = (int)((long)tmp >> 52);
        iz = ix - (tmp & 0xfffUL << 52);
        invc = AsDouble(LogTable[2 * i]);
        logc = AsDouble(LogTable[2 * i + 1]);
        z = AsDouble(iz);

        r = (z - AsDouble(LogTable2[2 * i]) - AsDouble(LogTable2[2 * i + 1])) * invc;
        kd = k;

        w = kd * AsDouble(LogLn2Hi) + logc;
        hi = w + r;
        lo = w - hi + r + kd * AsDouble(LogLn2Lo);

        r2 = r * r;
        y = lo + r2 * LogA(0) + r * r2 * (LogA(1) + r * LogA(2) + r2 * (LogA(3) + r * LogA(4))) + hi;
        return y;
    }

    /// <summary>pow.c's <c>pow</c>.</summary>
    internal static double Pow(double x, double y)
    {
        uint signBias = 0;
        ulong ix,
            iy;
        uint topx,
            topy;

        ix = AsUInt64(x);
        iy = AsUInt64(y);
        topx = Top12(x);
        topy = Top12(y);
        if (topx - 0x001 >= 0x7ff - 0x001 || (topy & 0x7ff) - 0x3be >= 0x43e - 0x3be)
        {
            if (ZeroInfNan(iy))
            {
                if (2 * iy == 0)
                    return IsSignaling(x) ? x + y : 1.0;
                if (ix == OneBits)
                    return IsSignaling(y) ? x + y : 1.0;
                if (2 * ix > 2 * InfinityBits || 2 * iy > 2 * InfinityBits)
                    return x + y;
                if (2 * ix == 2 * OneBits)
                    return 1.0;
                if ((2 * ix < 2 * OneBits) == ((iy >> 63) == 0))
                    return 0.0;
                return y * y;
            }

            if (ZeroInfNan(ix))
            {
                double x2 = x * x;
                if ((ix >> 63) != 0 && CheckInt(iy) == 1)
                {
                    x2 = -x2;
                    signBias = 1;
                }

                return (iy >> 63) != 0 ? 1 / x2 : x2;
            }

            if ((ix >> 63) != 0)
            {
                int yint = CheckInt(iy);
                if (yint == 0)
                    return MathInvalid(x);
                if (yint == 1)
                    signBias = SignBias;
                ix &= 0x7fffffffffffffff;
                topx &= 0x7ff;
            }

            if ((topy & 0x7ff) - 0x3be >= 0x43e - 0x3be)
            {
                if (ix == OneBits)
                    return 1.0;
                if ((topy & 0x7ff) < 0x3be)
                    return ix > OneBits ? 1.0 + y : 1.0 - y;
                return (ix > OneBits) == (topy < 0x800) ? MathOflow(0) : MathUflow(0);
            }

            if (topx == 0)
            {
                ix = AsUInt64(x * TwoPow52);
                ix &= 0x7fffffffffffffff;
                ix -= 52UL << 52;
            }
        }

        double hi = PowLogInline(ix, out double lo);
        double ehi,
            elo;
        double yhi = AsDouble(iy & ulong.MaxValue << 27);
        double ylo = y - yhi;
        double lhi = AsDouble(AsUInt64(hi) & ulong.MaxValue << 27);
        double llo = hi - lhi + lo;
        ehi = yhi * lhi;
        elo = ylo * lhi + y * llo;
        return PowExpInline(ehi, elo, signBias);
    }

    // exp.c's specialcase.
    private static double ExpSpecialCase(double tmp, ulong sbits, ulong ki)
    {
        double scale,
            y;

        if ((ki & 0x80000000) == 0)
        {
            sbits -= 1009UL << 52;
            scale = AsDouble(sbits);
            y = TwoPow1009 * (scale + scale * tmp);
            return y;
        }

        sbits += 1022UL << 52;
        scale = AsDouble(sbits);
        y = scale + scale * tmp;
        if (y < 1.0)
        {
            double hi,
                lo;
            lo = scale - y + scale * tmp;
            hi = 1.0 + y;
            lo = 1.0 - hi + y + lo;
            y = hi + lo - 1.0;
            if (y == 0.0)
                y = 0.0;
        }

        y = TwoPowMinus1022 * y;
        return y;
    }

    // pow.c's log_inline.
    private static double PowLogInline(ulong ix, out double tail)
    {
        double z,
            r,
            y,
            invc,
            logc,
            logctail,
            kd,
            hi,
            t1,
            t2,
            lo,
            lo1,
            lo2,
            p;
        ulong iz,
            tmp;
        int k,
            i;

        tmp = ix - PowLogOff;
        i = (int)((tmp >> (52 - PowLogTableBits)) % PowLogN);
        k = (int)((long)tmp >> 52);
        iz = ix - (tmp & 0xfffUL << 52);
        z = AsDouble(iz);
        kd = k;

        invc = AsDouble(PowLogTable[3 * i]);
        logc = AsDouble(PowLogTable[3 * i + 1]);
        logctail = AsDouble(PowLogTable[3 * i + 2]);

        double zhi = AsDouble((iz + (1UL << 31)) & ulong.MaxValue << 32);
        double zlo = z - zhi;
        double rhi = zhi * invc - 1.0;
        double rlo = zlo * invc;
        r = rhi + rlo;

        t1 = kd * AsDouble(PowLn2Hi) + logc;
        t2 = t1 + r;
        lo1 = kd * AsDouble(PowLn2Lo) + logctail;
        lo2 = t1 - t2 + r;

        double ar,
            ar2,
            ar3,
            lo3,
            lo4;
        ar = PowA(0) * r;
        ar2 = r * ar;
        ar3 = r * ar2;
        double arhi = PowA(0) * rhi;
        double arhi2 = rhi * arhi;
        hi = t2 + arhi2;
        lo3 = rlo * (ar + arhi);
        lo4 = t2 - hi + arhi2;
        p = ar3 * (PowA(1) + r * PowA(2) + ar2 * (PowA(3) + r * PowA(4) + ar2 * (PowA(5) + r * PowA(6))));
        lo = lo1 + lo2 + lo3 + lo4 + p;
        y = hi + lo;
        tail = hi - y + lo;
        return y;
    }

    // pow.c's specialcase, with its __FP_FAST_FMA-undefined DBL_MAX branch (never taken in round-to-nearest).
    private static double PowSpecialCase(double tmp, ulong sbits, ulong ki)
    {
        double scale,
            y;

        if ((ki & 0x80000000) == 0)
        {
            sbits -= 1009UL << 52;
            scale = AsDouble(sbits);
            y = scale + scale * tmp;
            if (y == TwoPow15 && (1.0 + TwoPowMinus60) != 1.0)
                return double.MaxValue;
            return y * TwoPow1009;
        }

        sbits += 1022UL << 52;
        scale = AsDouble(sbits);
        y = scale + scale * tmp;
        if (Math.Abs(y) < 1.0)
        {
            double hi,
                lo,
                one = 1.0;
            if (y < 0.0)
                one = -1.0;
            lo = scale - y + scale * tmp;
            hi = one + y;
            lo = one - hi + y + lo;
            y = hi + lo - one;
            if (y == 0.0)
                y = AsDouble(sbits & 0x8000000000000000);
        }

        y = TwoPowMinus1022 * y;
        return y;
    }

    // pow.c's exp_inline: sign_bias is SignBias or 0 and sets the sign to -1 or 1.
    private static double PowExpInline(double x, double xtail, uint signBias)
    {
        uint abstop;
        ulong ki,
            idx,
            top,
            sbits;
        double kd,
            z,
            r,
            r2,
            scale,
            tail,
            tmp;

        abstop = Top12(x) & 0x7ff;
        if (abstop - Top12Tiny >= Top12Large - Top12Tiny)
        {
            if (abstop - Top12Tiny >= 0x80000000)
            {
                double one = 1.0 + x;
                return signBias != 0 ? -one : one;
            }

            if (abstop >= Top12Overflow)
            {
                if ((AsUInt64(x) >> 63) != 0)
                    return MathUflow(signBias);
                else
                    return MathOflow(signBias);
            }

            abstop = 0;
        }

        z = InvLn2N * x;
        kd = z + Shift;
        ki = AsUInt64(kd);
        kd -= Shift;
        r = x + kd * NegLn2HiN + kd * NegLn2LoN;
        r += xtail;
        idx = 2 * (ki % ExpN);
        top = (ki + signBias) << (52 - ExpTableBits);
        tail = AsDouble(ExpTable[(int)idx]);
        sbits = ExpTable[(int)idx + 1] + top;
        r2 = r * r;
        tmp = tail + r + r2 * (C2 + r * C3) + r2 * r2 * (C4 + r * C5);
        if (abstop == 0)
            return PowSpecialCase(tmp, sbits, ki);
        scale = AsDouble(sbits);
        return scale + scale * tmp;
    }

    // pow_common.h's checkint: 0 if not an integer, 1 if odd, 2 if even; iy is a non-zero finite value's bits.
    private static int CheckInt(ulong iy)
    {
        int e = (int)(iy >> 52 & 0x7ff);
        if (e < 0x3ff)
            return 0;
        if (e > 0x3ff + 52)
            return 2;
        if ((iy & ((1UL << (0x3ff + 52 - e)) - 1)) != 0)
            return 0;
        if ((iy & (1UL << (0x3ff + 52 - e))) != 0)
            return 1;
        return 2;
    }

    // pow_common.h's zeroinfnan.
    private static bool ZeroInfNan(ulong i) => 2 * i - 1 >= 2 * InfinityBits - 1;

    // math_config.h's issignaling_inline under IEEE_754_2008_SNAN 1.
    private static bool IsSignaling(double x)
    {
        ulong ix = AsUInt64(x);
        return 2 * (ix ^ 0x0008000000000000) > 2 * 0x7ff8000000000000UL;
    }

    // math_err.c's __math_uflow, __math_oflow (through xflow), __math_divzero and __math_invalid without errno.
    private static double MathUflow(uint sign) => XFlow(sign, TwoPowMinus767);

    private static double MathOflow(uint sign) => XFlow(sign, TwoPow769);

    private static double XFlow(uint sign, double y) => (sign != 0 ? -y : y) * y;

    private static double MathDivZero(uint sign) => (sign != 0 ? -1.0 : 1.0) / 0.0;

    private static double MathInvalid(double x) => (x - x) / (x - x);

    private static uint Top12(double x) => (uint)(AsUInt64(x) >> 52);

    private static double LogA(int index) => AsDouble(LogPoly[index]);

    private static double LogB(int index) => AsDouble(LogPoly1[index]);

    private static double PowA(int index) => AsDouble(PowLogPoly[index]);

    private static double AsDouble(ulong bits) => BitConverter.UInt64BitsToDouble(bits);

    private static ulong AsUInt64(double x) => BitConverter.DoubleToUInt64Bits(x);
}
