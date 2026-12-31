namespace Darkraise.Audio.Opus.Silk;

/// <summary>The filter that gives a voice its sound: how it is told, and what keeps it from growing without end.</summary>
internal static class SilkFilter
{
    internal const int MostOrder = 16;

    private static ReadOnlySpan<byte> WideOrder => [0, 15, 8, 7, 4, 11, 12, 3, 2, 13, 10, 5, 6, 9, 14, 1];

    private static ReadOnlySpan<byte> NarrowOrder => [0, 9, 6, 3, 4, 5, 8, 1, 2, 7];

    /// <summary>Makes the numbers of the filter, with 12 bits behind the point, of the places in the spectrum.</summary>
    internal static void FromSpectrum(ReadOnlySpan<short> spectrum, Span<short> filter)
    {
        const int Bits = 16,
            MostTries = 16;
        int order = spectrum.Length,
            half = order / 2;
        Span<int> cosines = stackalloc int[MostOrder],
            even = stackalloc int[MostOrder / 2 + 1],
            odd = stackalloc int[MostOrder / 2 + 1],
            exact = stackalloc int[MostOrder];
        exact = exact[..order];
        ReadOnlySpan<byte> places = order == MostOrder ? WideOrder : NarrowOrder;
        for (int i = 0; i < order; i++)
        {
            int whole = spectrum[i] >> 8,
                fraction = spectrum[i] - (whole << 8),
                cosine = SilkTables.Cosines[whole],
                step = SilkTables.Cosines[whole + 1] - cosine;
            cosines[places[i]] = SilkMath.Round((cosine << 8) + step * fraction, 20 - Bits);
        }

        Expand(cosines, half, even);
        Expand(cosines[1..], half, odd);
        for (int i = 0; i < half; i++)
        {
            int sum = even[i + 1] + even[i],
                difference = odd[i + 1] - odd[i];
            exact[i] = -difference - sum;
            exact[order - i - 1] = difference - sum;
        }

        Fit(exact, filter, Bits + 1 - 12);
        for (int i = 0; i < MostTries && InverseGain(filter[..order]) == 0; i++)
        {
            Dampen(exact, 65_536 - (2 << i));
            for (int k = 0; k < order; k++)
                filter[k] = (short)SilkMath.Round(exact[k], Bits + 1 - 12);
        }
    }

    /// <summary>One over what the filter makes louder at most, with 30 bits behind the point; 0 when it is not stable.</summary>
    internal static int InverseGain(ReadOnlySpan<short> filter)
    {
        const int Bits = 24,
            Limit = 16_773_022,
            Least = 107_374;
        Span<int> own = stackalloc int[MostOrder];
        int sum = 0;
        for (int i = 0; i < filter.Length; i++)
        {
            sum += filter[i];
            own[i] = filter[i] << Bits - 12;
        }

        if (sum >= 4096)
            return 0;
        int gain = 1 << 30;
        for (int k = filter.Length - 1; ; k--)
        {
            if (own[k] is > Limit or < -Limit)
                return 0;
            int reflection = -(own[k] << 31 - Bits),
                rest = (1 << 30) - SilkMath.MultiplyHigh(reflection, reflection);
            gain = SilkMath.MultiplyHigh(gain, rest) << 2;
            if (gain < Least)
                return 0;
            if (k == 0)
                return gain;
            int bits = 32 - SilkMath.LeadingZeros(SilkMath.Absolute(rest)),
                inverse = SilkMath.Invert(rest, bits + 30);
            for (int n = 0; n < (k + 1) >> 1; n++)
            {
                int first = own[n],
                    second = own[k - n - 1];
                if (!TryStep(first, second, out own[n]) || !TryStep(second, first, out own[k - n - 1]))
                    return 0;
            }

            bool TryStep(int value, int other, out int result)
            {
                long next = SilkMath.Round(
                    (long)SilkMath.SubtractClamped(value, (int)SilkMath.Round((long)other * reflection, 31)) * inverse,
                    bits
                );
                result = (int)next;
                return next == result;
            }
        }
    }

    /// <summary>Draws the filter in.</summary>
    internal static void Dampen(Span<short> filter, int factor)
    {
        int step = factor - 65_536;
        for (int i = 0; i < filter.Length - 1; i++)
        {
            filter[i] = (short)SilkMath.Round(factor * filter[i], 16);
            factor += SilkMath.Round(factor * step, 16);
        }

        filter[^1] = (short)SilkMath.Round(factor * filter[^1], 16);
    }

    /// <summary>What is left of a sound when the filter is taken from it; the first samples have none before and are 0.</summary>
    internal static void Remove(ReadOnlySpan<short> input, ReadOnlySpan<short> filter, Span<short> target)
    {
        target[..filter.Length].Clear();
        for (int i = filter.Length; i < input.Length; i++)
        {
            int sum = 0;
            for (int k = 0; k < filter.Length; k++)
                sum += input[i - 1 - k] * filter[k];
            target[i] = SilkMath.Clamp16(SilkMath.Round((input[i] << 12) - sum, 12));
        }
    }

    /// <summary>What the filter says of the next sample.</summary>
    /// <param name="before">As many samples as the filter has numbers, the newest at the end.</param>
    /// <param name="filter">The filter.</param>
    internal static int Predict(ReadOnlySpan<int> before, ReadOnlySpan<short> filter)
    {
        int sum = filter.Length >> 1;
        for (int i = 0; i < filter.Length; i++)
            sum += SilkMath.MultiplyLow(before[before.Length - 1 - i], filter[i]);
        return SilkMath.ShiftClamped(sum, 4);
    }

    private static void Expand(ReadOnlySpan<int> cosines, int count, Span<int> target)
    {
        target[0] = 1 << 16;
        target[1] = -cosines[0];
        for (int k = 1; k < count; k++)
        {
            int factor = cosines[2 * k];
            target[k + 1] = (target[k - 1] << 1) - (int)SilkMath.Round((long)factor * target[k], 16);
            for (int n = k; n > 1; n--)
                target[n] += target[n - 2] - (int)SilkMath.Round((long)factor * target[n - 1], 16);
            target[1] -= factor;
        }
    }

    private static void Fit(Span<int> exact, Span<short> filter, int shift)
    {
        const int MostTries = 10,
            Nearly = 65_470;
        for (int i = 0; i < MostTries; i++)
        {
            int most = 0,
                at = 0;
            for (int k = 0; k < exact.Length; k++)
            {
                int value = SilkMath.Absolute(exact[k]);
                if (value > most)
                    (most, at) = (value, k);
            }

            most = SilkMath.Round(most, shift);
            if (most <= short.MaxValue)
            {
                for (int k = 0; k < exact.Length; k++)
                    filter[k] = (short)SilkMath.Round(exact[k], shift);
                return;
            }

            most = Math.Min(most, 163_838);
            Dampen(exact, Nearly - (most - short.MaxValue << 14) / (most * (at + 1) >> 2));
        }

        for (int k = 0; k < exact.Length; k++)
        {
            filter[k] = SilkMath.Clamp16(SilkMath.Round(exact[k], shift));
            exact[k] = filter[k] << shift;
        }
    }

    private static void Dampen(Span<int> filter, int factor)
    {
        int step = factor - 65_536;
        for (int i = 0; i < filter.Length - 1; i++)
        {
            filter[i] = SilkMath.Multiply(factor, filter[i]);
            factor += SilkMath.Round(factor * step, 16);
        }

        filter[^1] = SilkMath.Multiply(factor, filter[^1]);
    }
}
