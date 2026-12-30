// Origin: https://gitlab.freedesktop.org/freetype/freetype/-/blob/VER-2-15-0/src/base/ftcalc.c
// Version: FreeType 2.15.0, ported to C#.
// Licence: FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Text.Fonts.TrueType.Hinting;

// FreeType's fixed-point arithmetic, to the last bit. What does not fit in 32 bits wraps around, as on its 32-bit builds.
internal static class HintMath
{
    // a·b for a number with 16 fraction bits, rounded away from zero at the half.
    public static int MulFix(int a, int b)
    {
        long product = (long)a * b;
        return (int)((product + 0x8000 + (product >> 63)) >> 16);
    }

    // a / b with 16 fraction bits.
    public static int DivFix(int a, int b)
    {
        ulong divisor = Magnitude(b);
        ulong quotient = divisor > 0 ? ((Magnitude(a) << 16) + (divisor >> 1)) / divisor : int.MaxValue;
        return Signed(quotient, (a ^ b) < 0);
    }

    // a·b / c, rounded.
    public static int MulDiv(int a, int b, int c)
    {
        ulong divisor = Magnitude(c);
        ulong quotient = divisor > 0 ? ((Magnitude(a) * Magnitude(b)) + (divisor >> 1)) / divisor : int.MaxValue;
        return Signed(quotient, (a ^ b ^ c) < 0);
    }

    // a·b / c, cut off.
    public static int MulDivTruncated(int a, int b, int c)
    {
        ulong divisor = Magnitude(c);
        ulong quotient = divisor > 0 ? Magnitude(a) * Magnitude(b) / divisor : int.MaxValue;
        return Signed(quotient, (a ^ b ^ c) < 0);
    }

    // a·b for a number with 14 fraction bits.
    public static int MulFix14(int a, int b)
    {
        long product = (long)a * b;
        return (int)((product + 0x2000 + (product >> 63)) >> 14);
    }

    // The length of (ax, ay) along the unit vector (bx, by), which has 14 fraction bits.
    public static int DotFix14(int ax, int ay, int bx, int by)
    {
        long product = ((long)ax * bx) + ((long)ay * by);
        return (int)((product + 0x2000 + (product >> 63)) >> 14);
    }

    public static int Floor(int value) => value & -64;

    public static int Round(int value) => (value + 32) & -64;

    public static int Ceiling(int value) => (value + 63) & -64;

    // The vector of length 1 in the direction of (x, y), with 14 fraction bits.
    public static (int X, int Y) Normalize(int x, int y)
    {
        uint u = (uint)Magnitude(x);
        uint v = (uint)Magnitude(y);
        if (u == 0 || v == 0)
        {
            return (Math.Sign(x) * 0x4000, Math.Sign(y) * 0x4000);
        }

        uint length = u > v ? u + (v >> 1) : v + (u >> 1);
        int shift = BitOperations.LeadingZeroCount(length);
        shift -= 15 + (length >= 0xAAAAAAAA >> shift ? 1 : 0);
        if (shift > 0)
        {
            u <<= shift;
            v <<= shift;
            length = u > v ? u + (v >> 1) : v + (u >> 1);
        }
        else
        {
            u >>= -shift;
            v >>= -shift;
            length >>= -shift;
        }

        // Newton's steps for the reciprocal of the length, less one.
        int less = 0x10000 - (int)length;
        int step;
        uint unitX;
        uint unitY;
        do
        {
            unitX = (uint)((int)u + (((int)u * less) >> 16));
            unitY = (uint)((int)v + (((int)v * less) >> 16));
            step = -(int)((unitX * unitX) + (unitY * unitY)) / 0x200;
            step = step * ((0x10000 + less) >> 8) / 0x10000;
            less += step;
        } while (step > 0);

        return (Math.Sign(x) * (int)unitX / 4, Math.Sign(y) * (int)unitY / 4);
    }

    private static ulong Magnitude(int value) => (ulong)Math.Abs((long)value);

    private static int Signed(ulong magnitude, bool isNegative) => isNegative ? -(int)magnitude : (int)magnitude;
}
