namespace Darkraise.Audio.Opus.Celt;

/// <summary>Reads how loud each band is, first in whole steps of 6 decibels and then finer.</summary>
internal static class CeltLoudness
{
    private const int Bands = CeltBands.Count;
    private const int MostFineBits = 8;

    /// <summary>Reads the whole steps from what the bands before let expect.</summary>
    /// <param name="range">The frame.</param>
    /// <param name="loudness">For 21 bands of each channel, that of the frame before.</param>
    /// <param name="start">The first band.</param>
    /// <param name="end">The band behind the last.</param>
    /// <param name="channels">How many channels.</param>
    /// <param name="size">0 for 120 samples, 1 for 240 and so on.</param>
    /// <param name="isAlone">Whether the frame before counts for nothing.</param>
    internal static void ReadCoarse(
        OpusRangeDecoder range,
        Span<float> loudness,
        int start,
        int end,
        int channels,
        int size,
        bool isAlone
    )
    {
        ReadOnlySpan<float> kept = [29_440 / 32_768f, 26_112 / 32_768f, 21_248 / 32_768f, 16_384 / 32_768f],
            falls = [30_147 / 32_768f, 22_282 / 32_768f, 12_124 / 32_768f, 6554 / 32_768f];
        ReadOnlySpan<byte> few = [2, 1, 0],
            model = CeltTables.LoudnessModel.Slice((2 * size + (isAlone ? 1 : 0)) * 42, 42);
        float share = isAlone ? 0 : kept[size],
            fall = isAlone ? 4915 / 32_768f : falls[size];
        Span<float> before = stackalloc float[2];
        before.Clear();
        int budget = range.Length * 8;
        for (int i = start; i < end; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                int left = budget - range.BitsUsed,
                    step;
                if (left >= 15)
                {
                    int at = 2 * Math.Min(i, 20);
                    step = ReadStep(range, (uint)model[at] << 7, model[at + 1] << 6);
                }
                else if (left >= 2)
                {
                    step = range.ReadChoice(few, 2);
                    step = (step >> 1) ^ -(step & 1);
                }
                else
                {
                    step = left < 1 || range.ReadBit(1) ? -1 : 0;
                }

                ref float own = ref loudness[c * Bands + i];
                own = share * Math.Max(-9f, own) + before[c] + step;
                before[c] = before[c] + step - fall * step;
            }
        }
    }

    internal static void ReadFine(
        OpusRangeDecoder range,
        Span<float> loudness,
        int start,
        int end,
        int channels,
        ReadOnlySpan<int> bits
    )
    {
        for (int i = start; i < end; i++)
        {
            if (bits[i] <= 0)
                continue;
            for (int c = 0; c < channels; c++)
                loudness[c * Bands + i] += (range.ReadBits(bits[i]) + .5f) * (1 << (14 - bits[i])) * (1f / 16_384) - .5f;
        }
    }

    /// <summary>Uses the bits that are left for the bands that need them most.</summary>
    internal static void ReadRest(
        OpusRangeDecoder range,
        Span<float> loudness,
        int start,
        int end,
        int channels,
        ReadOnlySpan<int> bits,
        ReadOnlySpan<bool> isLater
    )
    {
        int left = range.Length * 8 - range.BitsUsed;
        for (int round = 0; round < 2; round++)
        {
            for (int i = start; i < end && left >= channels; i++)
            {
                if (bits[i] >= MostFineBits || isLater[i] != (round == 1))
                    continue;
                for (int c = 0; c < channels; c++, left--)
                    loudness[c * Bands + i] += (range.ReadBits(1) - .5f) * (1 << (14 - bits[i] - 1)) * (1f / 16_384);
            }
        }
    }

    // Steps are the rarer the bigger they are.
    private static int ReadStep(OpusRangeDecoder range, uint likelihood, int fall)
    {
        const uint Total = 1 << 15;
        uint place = range.PeekBits(15),
            low = 0;
        int value = 0;
        if (place >= likelihood)
        {
            value++;
            low = likelihood;
            likelihood = ((Total - 32 - likelihood) * (uint)(16_384 - fall) >> 15) + 1;
            while (likelihood > 1 && place >= low + 2 * likelihood)
            {
                likelihood *= 2;
                low += likelihood;
                likelihood = ((likelihood - 2) * (uint)fall >> 15) + 1;
                value++;
            }

            if (likelihood <= 1)
            {
                uint more = (place - low) >> 1;
                value += (int)more;
                low += 2 * more;
            }

            if (place < low + likelihood)
                value = -value;
            else
                low += likelihood;
        }

        range.Take(low, Math.Min(low + likelihood, Total), Total);
        return value;
    }
}
