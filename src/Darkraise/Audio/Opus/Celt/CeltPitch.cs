namespace Darkraise.Audio.Opus.Celt;

/// <summary>Finds the pitch and the colour of what was heard, to go on with it where a frame is missing.</summary>
internal static class CeltPitch
{
    internal const int Most = 720;
    private const int Least = 100;

    /// <summary>Finds after how many samples the sound repeats itself.</summary>
    internal static int Find(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        const int Order = 4;
        const float Share = .8f;
        int half = left.Length / 2;
        float[] low = new float[half];
        AddHalved(left, low);
        if (!right.IsEmpty)
            AddHalved(right, low);
        Span<float> similar = stackalloc float[Order + 1],
            filter = stackalloc float[Order];
        Compare(low, similar, []);
        similar[0] *= 1.0001f;
        for (int i = 1; i <= Order; i++)
            similar[i] -= similar[i] * (.008f * i) * (.008f * i);
        MakeFilter(similar, filter);
        float fall = 1;
        foreach (ref float tap in filter)
        {
            fall = .9f * fall;
            tap *= fall;
        }

        Span<float> taps =
        [
            filter[0] + Share,
            filter[1] + Share * filter[0],
            filter[2] + Share * filter[1],
            filter[3] + Share * filter[2],
            Share * filter[3],
        ];
        Flatten(low, taps);
        return Most - Search(low.AsSpan(Most / 2), low, left.Length - Most, Most - Least);
    }

    /// <summary>Compares samples with themselves later on.</summary>
    /// <param name="samples">The samples.</param>
    /// <param name="similar">Gets how similar they are after 0, 1 and more samples.</param>
    /// <param name="window">How they rise and fall at both ends; empty for not at all.</param>
    internal static void Compare(ReadOnlySpan<float> samples, Span<float> similar, ReadOnlySpan<float> window)
    {
        int count = samples.Length,
            last = similar.Length - 1;
        if (!window.IsEmpty)
        {
            float[] copy = samples.ToArray();
            for (int i = 0; i < window.Length; i++)
            {
                copy[i] = samples[i] * window[i];
                copy[count - i - 1] = samples[count - i - 1] * window[i];
            }

            samples = copy;
        }

        for (int k = 0; k <= last; k++)
        {
            similar[k] = CeltMath.Sum(samples[..(count - last)], samples[k..]);
            float rest = 0;
            for (int i = k + count - last; i < count; i++)
                rest += samples[i] * samples[i - k];
            similar[k] += rest;
        }
    }

    /// <summary>Makes the filter that tells a sample of those before.</summary>
    internal static void MakeFilter(ReadOnlySpan<float> similar, Span<float> filter)
    {
        float error = similar[0];
        filter.Clear();
        if (similar[0] <= 1e-10f)
            return;
        for (int i = 0; i < filter.Length; i++)
        {
            float sum = 0;
            for (int k = 0; k < i; k++)
                sum += filter[k] * similar[i - k];
            sum += similar[i + 1];
            float reflection = -(sum / error);
            filter[i] = reflection;
            for (int k = 0; k < (i + 1) >> 1; k++)
            {
                float first = filter[k],
                    second = filter[i - 1 - k];
                filter[k] = first + reflection * second;
                filter[i - 1 - k] = second + reflection * first;
            }

            error -= reflection * reflection * error;
            if (error <= .001f * similar[0])
                break;
        }
    }

    /// <summary>Takes from samples what those before tell of them.</summary>
    /// <param name="samples">Those before, as many as the filter is long, and the samples.</param>
    /// <param name="filter">The filter.</param>
    /// <param name="target">Gets what is left.</param>
    internal static void Remove(ReadOnlySpan<float> samples, ReadOnlySpan<float> filter, Span<float> target)
    {
        int order = filter.Length;
        for (int i = 0; i < target.Length; i++)
        {
            float sum = samples[order + i];
            for (int k = order; k > 0; k--)
                sum += filter[k - 1] * samples[order + i - k];
            target[i] = sum;
        }
    }

    /// <summary>Adds to samples what those before tell of them.</summary>
    /// <param name="samples">Those before, as many as the filter is long, and the samples.</param>
    /// <param name="filter">The filter.</param>
    internal static void Add(Span<float> samples, ReadOnlySpan<float> filter)
    {
        // In fours as in libopus, whose order of adding the rounding depends on.
        int order = filter.Length;
        for (int i = 0; i < samples.Length - order; i++)
        {
            int late = i & 3;
            float sum = samples[order + i];
            for (int k = order; k > late; k--)
                sum -= filter[k - 1] * samples[order + i - k];
            for (int k = 1; k <= late; k++)
                sum -= filter[k - 1] * samples[order + i - k];
            samples[order + i] = sum;
        }
    }

    private static void AddHalved(ReadOnlySpan<float> samples, Span<float> target)
    {
        for (int i = 1; i < target.Length; i++)
            target[i] += .25f * samples[2 * i - 1] + .25f * samples[2 * i + 1] + .5f * samples[2 * i];
        target[0] += .25f * samples[1] + .5f * samples[0];
    }

    private static void Flatten(Span<float> samples, ReadOnlySpan<float> taps)
    {
        float first = 0,
            second = 0,
            third = 0,
            fourth = 0,
            fifth = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            float own = samples[i];
            samples[i] = own + taps[0] * first + taps[1] * second + taps[2] * third + taps[3] * fourth + taps[4] * fifth;
            (first, second, third, fourth, fifth) = (own, first, second, third, fourth);
        }
    }

    private static int Search(ReadOnlySpan<float> samples, ReadOnlySpan<float> before, int length, int most)
    {
        const float Share = .7f;
        int count = most / 2;
        float[] few = new float[length / 4],
            fewBefore = new float[(length + most) / 4],
            similar = new float[count];
        for (int i = 0; i < few.Length; i++)
            few[i] = samples[2 * i];
        for (int i = 0; i < fewBefore.Length; i++)
            fewBefore[i] = before[2 * i];
        for (int i = 0; i < most / 4; i++)
            similar[i] = CeltMath.Sum(few, fewBefore.AsSpan(i));
        (int best, int next) = FindBest(similar.AsSpan(0, most / 4), fewBefore, few.Length);
        for (int i = 0; i < count; i++)
        {
            similar[i] =
                Math.Abs(i - 2 * best) > 2 && Math.Abs(i - 2 * next) > 2
                    ? 0
                    : Math.Max(-1, CeltMath.Sum(samples[..(length / 2)], before[i..]));
        }

        (best, _) = FindBest(similar, before, length / 2);
        if (best <= 0 || best >= count - 1)
            return 2 * best;
        float earlier = similar[best - 1],
            own = similar[best],
            later = similar[best + 1];
        int offset =
            later - earlier > Share * (own - earlier) ? 1
            : earlier - later > Share * (own - later) ? -1
            : 0;
        return 2 * best - offset;
    }

    private static (int Best, int Next) FindBest(ReadOnlySpan<float> similar, ReadOnlySpan<float> samples, int length)
    {
        float energy = 1,
            bestSquare = -1,
            nextSquare = -1,
            bestEnergy = 0,
            nextEnergy = 0;
        int best = 0,
            next = 1;
        for (int i = 0; i < length; i++)
            energy += samples[i] * samples[i];
        for (int i = 0; i < similar.Length; i++)
        {
            if (similar[i] > 0)
            {
                float square = similar[i] * 1e-12f;
                square *= square;
                if (square * nextEnergy > nextSquare * energy)
                {
                    if (square * bestEnergy > bestSquare * energy)
                    {
                        (nextSquare, nextEnergy, next) = (bestSquare, bestEnergy, best);
                        (bestSquare, bestEnergy, best) = (square, energy, i);
                    }
                    else
                    {
                        (nextSquare, nextEnergy, next) = (square, energy, i);
                    }
                }
            }

            energy += samples[i + length] * samples[i + length] - samples[i] * samples[i];
            energy = Math.Max(1, energy);
        }

        return (best, next);
    }
}
