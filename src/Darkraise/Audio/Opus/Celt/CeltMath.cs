namespace Darkraise.Audio.Opus.Celt;

/// <summary>The arithmetic of CELT, whose rounding is part of the format where it is of whole numbers.</summary>
internal static class CeltMath
{
    internal const float Tiny = 1e-15f;

    internal static uint NextRandom(uint seed) => 1_664_525 * seed + 1_013_904_223;

    internal static float SquareRoot(float value) => (float)Math.Sqrt(value);

    internal static float InverseRoot(float value) => 1f / SquareRoot(value);

    internal static float PowerOfTwo(float value)
    {
        int whole = (int)MathF.Floor(value);
        if (whole < -50)
            return 0;
        float rest = value - whole;
        rest = 0.99992522f + rest * (0.69583354f + rest * (0.22606716f + 0.078024523f * rest));
        return BitConverter.UInt32BitsToSingle((BitConverter.SingleToUInt32Bits(rest) + ((uint)whole << 23)) & 0x7fff_ffff);
    }

    internal static int Multiply(int first, int second) => (16_384 + (short)first * (short)second) >> 15;

    /// <summary>A cosine, of which 16384 is a quarter of a circle.</summary>
    internal static int Cosine(int value)
    {
        int square = (4096 + value * value) >> 13;
        square = 32_767 - square + Multiply(square, -7651 + Multiply(square, 8277 + Multiply(-626, square)));
        return 1 + (short)square;
    }

    /// <summary>The logarithm of a tangent, told by sine and cosine.</summary>
    internal static int LogarithmOfTangent(int sine, int cosine)
    {
        int sineBits = CountBits(sine),
            cosineBits = CountBits(cosine);
        sine <<= 15 - sineBits;
        cosine <<= 15 - cosineBits;
        return ((sineBits - cosineBits) << 11)
            + Multiply(sine, Multiply(sine, -2597) + 7932)
            - Multiply(cosine, Multiply(cosine, -2597) + 7932);
    }

    internal static uint SquareRoot(uint value)
    {
        uint root = 0;
        int shift = (CountBits((int)value) - 1) >> 1;
        for (uint bit = 1u << shift; bit != 0; bit >>= 1, shift--)
        {
            uint square = ((root << 1) + bit) << shift;
            if (square > value)
                continue;
            root += bit;
            value -= square;
        }

        return root;
    }

    internal static float Sum(ReadOnlySpan<float> first, ReadOnlySpan<float> second)
    {
        float sum = 0;
        second = second[..first.Length];
        for (int i = 0; i < first.Length; i++)
            sum += first[i] * second[i];
        return sum;
    }

    /// <summary>Makes the energy of samples that of a gain.</summary>
    internal static void Normalize(Span<float> samples, float gain)
    {
        gain = InverseRoot(Tiny + Sum(samples, samples)) * gain;
        foreach (ref float sample in samples)
            sample = gain * sample;
    }

    private static int CountBits(int value) => 32 - int.LeadingZeroCount(value);
}
