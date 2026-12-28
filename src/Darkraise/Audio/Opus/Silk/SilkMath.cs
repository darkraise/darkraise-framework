using System.Numerics;

namespace Darkraise.Audio.Opus.Silk;

/// <summary>SILK reckons in whole numbers, whose overflow and rounding all decoders have to share.</summary>
internal static class SilkMath
{
    /// <summary>A number times the lower half of another, over 65536.</summary>
    internal static int MultiplyLow(int a, int b) => (int)((long)a * (short)b >> 16);

    /// <summary>A number times another, over 65536.</summary>
    internal static int Multiply(int a, int b) => (int)((long)a * b >> 16);

    /// <summary>The upper half of a product.</summary>
    internal static int MultiplyHigh(int a, int b) => (int)((long)a * b >> 32);

    /// <summary>Shifts to the right and rounds.</summary>
    internal static int Round(int value, int shift) => shift == 1 ? (value >> 1) + (value & 1) : (value >> shift - 1) + 1 >> 1;

    internal static long Round(long value, int shift) => (value >> shift - 1) + 1 >> 1;

    internal static short Clamp16(int value) => (short)Math.Clamp(value, short.MinValue, short.MaxValue);

    internal static int AddClamped(int a, int b) => (int)Math.Clamp((long)a + b, int.MinValue, int.MaxValue);

    internal static int SubtractClamped(int a, int b) => (int)Math.Clamp((long)a - b, int.MinValue, int.MaxValue);

    internal static int ShiftClamped(int value, int shift) =>
        Math.Clamp(value, int.MinValue >> shift, int.MaxValue >> shift) << shift;

    internal static int NextRandom(int seed) => 907_633_515 + seed * 196_314_165;

    // The least number stays as it is.
    internal static int Absolute(int value) => value > 0 ? value : -value;

    internal static int LeadingZeros(int value) => BitOperations.LeadingZeroCount((uint)value);

    internal static int SquareRoot(int value)
    {
        if (value <= 0)
            return 0;
        int zeros = LeadingZeros(value),
            fraction = (int)BitOperations.RotateRight((uint)value, 24 - zeros) & 0x7F,
            root = ((zeros & 1) != 0 ? 32_768 : 46_214) >> (zeros >> 1);
        return root + MultiplyLow(root, 213 * fraction);
    }

    /// <summary>Two to the power of a number, which has 7 bits behind the point.</summary>
    internal static int PowerOfTwo(int log)
    {
        if (log < 0)
            return 0;
        if (log >= 3967)
            return int.MaxValue;
        int whole = 1 << (log >> 7),
            fraction = log & 0x7F,
            curve = fraction + MultiplyLow(fraction * (128 - fraction), -174);
        return log < 2048 ? whole + (whole * curve >> 7) : whole + (whole >> 7) * curve;
    }

    /// <summary>A quotient with so many bits behind the point.</summary>
    internal static int Divide(int a, int b, int bits)
    {
        int aRoom = LeadingZeros(Absolute(a)) - 1,
            bRoom = LeadingZeros(Absolute(b)) - 1,
            left = a << aRoom,
            divisor = b << bRoom,
            inverse = (int.MaxValue >> 2) / (divisor >> 16),
            result = MultiplyLow(left, inverse);
        left -= MultiplyHigh(divisor, result) << 3;
        result += MultiplyLow(left, inverse);
        return ShiftTo(result, 29 + aRoom - bRoom - bits);
    }

    /// <summary>One over a number with so many bits behind the point.</summary>
    internal static int Invert(int value, int bits)
    {
        int room = LeadingZeros(Absolute(value)) - 1,
            divisor = value << room,
            inverse = (int.MaxValue >> 2) / (divisor >> 16),
            result = inverse << 16,
            error = (1 << 29) - MultiplyLow(divisor, inverse) << 3;
        result += Multiply(error, inverse);
        return ShiftTo(result, 61 - room - bits);
    }

    /// <summary>The sum of squares, shifted as far as it needs to leave two bits free.</summary>
    internal static int Energy(ReadOnlySpan<short> samples, out int shift)
    {
        shift = 31 - LeadingZeros(samples.Length);
        int energy = Sum(samples, shift, samples.Length);
        shift = Math.Max(0, shift + 3 - LeadingZeros(energy));
        return Sum(samples, shift, 0);
    }

    private static int Sum(ReadOnlySpan<short> samples, int shift, int sum)
    {
        int i = 0;
        for (; i < samples.Length - 1; i += 2)
            sum = (int)((uint)sum + ((uint)(samples[i] * samples[i] + samples[i + 1] * samples[i + 1]) >> shift));
        if (i < samples.Length)
            sum = (int)((uint)sum + ((uint)(samples[i] * samples[i]) >> shift));
        return sum;
    }

    private static int ShiftTo(int value, int shift) =>
        shift <= 0 ? ShiftClamped(value, -shift)
        : shift < 32 ? value >> shift
        : 0;
}
