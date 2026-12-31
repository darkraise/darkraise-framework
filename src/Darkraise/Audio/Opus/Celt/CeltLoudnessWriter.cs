namespace Darkraise.Audio.Opus.Celt;

/// <summary>Writes how loud each band is, which <see cref="CeltLoudness"/> reads.</summary>
internal sealed class CeltLoudnessWriter
{
    private const int Bands = CeltBands.Count;

    // For frames of 960 samples.
    private const float Kept = 16_384 / 32_768f;
    private const float Fall = 6554 / 32_768f;
    private const float FallAlone = 4915 / 32_768f;
    private const int ModelLength = 42;

    private readonly OpusRangeEncoder _begun;
    private readonly OpusRangeEncoder _alone;
    private readonly float[] _loudnessAlone = new float[2 * Bands];
    private readonly float[] _errorAlone = new float[2 * Bands];

    internal CeltLoudnessWriter(int mostBytes) =>
        (_begun, _alone) = (new OpusRangeEncoder(mostBytes), new OpusRangeEncoder(mostBytes));

    /// <summary>What the finer steps have to make up for.</summary>
    internal float[] Error { get; } = new float[2 * Bands];

    /// <summary>Writes the whole steps, from the frame before or without it, whichever is shorter.</summary>
    /// <param name="range">The frame.</param>
    /// <param name="wanted">How loud the bands are.</param>
    /// <param name="loudness">What a decoder has for the frame before; gets that of this one.</param>
    /// <param name="end">The band behind the last.</param>
    /// <param name="channels">How many channels.</param>
    /// <param name="budget">The bits of the whole frame.</param>
    internal void WriteCoarse(
        OpusRangeEncoder range,
        ReadOnlySpan<float> wanted,
        Span<float> loudness,
        int end,
        int channels,
        int budget
    )
    {
        float most = end > 10 ? Math.Min(16, .125f * (budget / 8)) : 16;
        if (range.BitsUsed + 3 > budget)
        {
            WriteSteps(range, wanted, loudness, Error, end, channels, budget, false, most);
            return;
        }

        _begun.CopyFrom(range);
        loudness.CopyTo(_loudnessAlone);
        int missesAlone = WriteSteps(range, wanted, _loudnessAlone, _errorAlone, end, channels, budget, true, most),
            usedAlone = range.EighthsUsed;
        _alone.CopyFrom(range);
        range.CopyFrom(_begun);
        int misses = WriteSteps(range, wanted, loudness, Error, end, channels, budget, false, most);
        if (missesAlone < misses || missesAlone == misses && range.EighthsUsed > usedAlone)
        {
            range.CopyFrom(_alone);
            _loudnessAlone.AsSpan(0, loudness.Length).CopyTo(loudness);
            _errorAlone.CopyTo(Error, 0);
        }
    }

    internal void WriteFine(OpusRangeEncoder range, Span<float> loudness, int end, int channels, ReadOnlySpan<int> bits)
    {
        for (int i = 0; i < end; i++)
        {
            if (bits[i] <= 0)
                continue;
            int steps = 1 << bits[i];
            for (int c = 0; c < channels; c++)
            {
                ref float error = ref Error[c * Bands + i];
                int step = Math.Clamp((int)MathF.Floor((error + .5f) * steps), 0, steps - 1);
                range.WriteBits((uint)step, bits[i]);
                float offset = (step + .5f) * (1 << (14 - bits[i])) * (1f / 16_384) - .5f;
                loudness[c * Bands + i] += offset;
                error -= offset;
            }
        }
    }

    /// <summary>Uses the bits that are left for the bands that need them most.</summary>
    internal void WriteRest(
        OpusRangeEncoder range,
        Span<float> loudness,
        int end,
        int channels,
        ReadOnlySpan<int> bits,
        ReadOnlySpan<bool> isLater,
        int left
    )
    {
        const int MostFineBits = 8;
        for (int round = 0; round < 2; round++)
        {
            for (int i = 0; i < end && left >= channels; i++)
            {
                if (bits[i] >= MostFineBits || isLater[i] != (round == 1))
                    continue;
                for (int c = 0; c < channels; c++, left--)
                {
                    ref float error = ref Error[c * Bands + i];
                    int step = error < 0 ? 0 : 1;
                    range.WriteBits((uint)step, 1);
                    float offset = (step - .5f) * (1 << (14 - bits[i] - 1)) * (1f / 16_384);
                    loudness[c * Bands + i] += offset;
                    error -= offset;
                }
            }
        }
    }

    private static int WriteSteps(
        OpusRangeEncoder range,
        ReadOnlySpan<float> wanted,
        Span<float> loudness,
        Span<float> errors,
        int end,
        int channels,
        int budget,
        bool isAlone,
        float mostFall
    )
    {
        ReadOnlySpan<byte> few = [2, 1, 0],
            model = CeltTables.LoudnessModel.Slice((6 + (isAlone ? 1 : 0)) * ModelLength, ModelLength);
        float share = isAlone ? 0 : Kept,
            fall = isAlone ? FallAlone : Fall;
        Span<float> before = stackalloc float[2];
        before.Clear();
        int misses = 0;
        if (range.BitsUsed + 3 <= budget)
            range.WriteBit(isAlone, 3);
        for (int i = 0; i < end; i++)
        {
            for (int c = 0; c < channels; c++)
            {
                float own = wanted[c * Bands + i],
                    last = loudness[c * Bands + i],
                    old = Math.Max(-9f, last),
                    exact = own - share * old - before[c],
                    lowest = Math.Max(-28f, last) - mostFall;
                int step = (int)MathF.Floor(.5f + exact);
                // The loudness is not to fall faster than a frame that is lost would let it.
                if (step < 0 && own < lowest)
                    step = Math.Min(0, step + (int)(lowest - own));
                int first = step,
                    left = budget - range.BitsUsed,
                    spare = left - 3 * channels * (end - i);
                if (i != 0 && spare < 30)
                {
                    if (spare < 24)
                        step = Math.Min(1, step);
                    if (spare < 16)
                        step = Math.Max(-1, step);
                }

                if (left >= 15)
                {
                    int at = 2 * Math.Min(i, 20);
                    step = WriteStep(range, step, (uint)model[at] << 7, model[at + 1] << 6);
                }
                else if (left >= 2)
                {
                    step = Math.Clamp(step, -1, 1);
                    range.WriteChoice(2 * step ^ -(step < 0 ? 1 : 0), few, 2);
                }
                else if (left >= 1)
                {
                    step = Math.Min(0, step);
                    range.WriteBit(step != 0, 1);
                }
                else
                {
                    step = -1;
                }

                errors[c * Bands + i] = exact - step;
                misses += Math.Abs(first - step);
                loudness[c * Bands + i] = share * old + before[c] + step;
                before[c] = before[c] + step - fall * step;
            }
        }

        return misses;
    }

    // Steps are the rarer the bigger they are; those that are too big are made smaller.
    private static int WriteStep(OpusRangeEncoder range, int step, uint likelihood, int fall)
    {
        const uint Total = 1 << 15;
        uint low = 0;
        if (step != 0)
        {
            int sign = step < 0 ? -1 : 0,
                size = Math.Abs(step),
                i = 1;
            low = likelihood;
            likelihood = (Total - 32 - likelihood) * (uint)(16_384 - fall) >> 15;
            for (; likelihood > 0 && i < size; i++)
            {
                likelihood *= 2;
                low += likelihood + 2;
                likelihood = likelihood * (uint)fall >> 15;
            }

            if (likelihood == 0)
            {
                int most = (int)(Total - low);
                most = (most - sign) >> 1;
                int more = Math.Min(size - i, most - 1);
                low += (uint)(2 * more + 1 + sign);
                likelihood = Math.Min(1, Total - low);
                step = (i + more + sign) ^ sign;
            }
            else
            {
                likelihood++;
                if (sign == 0)
                    low += likelihood;
            }
        }

        range.WriteOf(low, low + likelihood, 15);
        return step;
    }
}
