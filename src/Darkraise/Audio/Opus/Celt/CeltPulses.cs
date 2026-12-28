namespace Darkraise.Audio.Opus.Celt;

/// <summary>Reads and writes the shape of a band: pulses whose place among all ways they could lie is one number.</summary>
internal static class CeltPulses
{
    private const int MostLength = 176;

    private static ReadOnlySpan<short> RowAt =>
        [0, 176, 351, 525, 698, 870, 1041, 1131, 1178, 1207, 1226, 1240, 1248, 1254, 1257];

    /// <summary>Reads one.</summary>
    /// <returns>Which of the blocks in it have pulses, a bit for each.</returns>
    internal static uint Read(OpusRangeDecoder range, Span<float> target, int count, int spread, int blocks, float gain)
    {
        Span<int> pulses = stackalloc int[MostLength];
        pulses = pulses[..target.Length];
        int length = target.Length;
        float energy = Decode(range.ReadNumber(CountWays(length, count) + CountWays(length, count + 1)), pulses, count);
        gain = CeltMath.InverseRoot(energy) * gain;
        for (int i = 0; i < length; i++)
            target[i] = gain * pulses[i];
        Spread(target, blocks, count, spread, false);
        if (blocks <= 1)
            return 1;
        uint mask = 0;
        int each = length / blocks;
        for (int i = 0; i < blocks; i++)
        {
            if (pulses.Slice(i * each, each).ContainsAnyExcept(0))
                mask |= 1u << i;
        }

        return mask;
    }

    /// <summary>Writes the pulses that are most like a shape.</summary>
    /// <param name="range">The frame.</param>
    /// <param name="shape">The shape, which is changed.</param>
    /// <param name="count">How many pulses.</param>
    /// <param name="spread">How far few pulses are spread, 0 to 3.</param>
    /// <param name="blocks">How many blocks are in the band.</param>
    internal static void Write(OpusRangeEncoder range, Span<float> shape, int count, int spread, int blocks)
    {
        Span<int> pulses = stackalloc int[MostLength];
        pulses = pulses[..shape.Length];
        Spread(shape, blocks, count, spread, true);
        Search(shape, pulses, count);
        int at = shape.Length - 1,
            sum = Math.Abs(pulses[at]);
        uint place = pulses[at] < 0 ? 1u : 0;
        while (--at >= 0)
        {
            int length = shape.Length - at;
            place += CountWays(length, sum);
            sum += Math.Abs(pulses[at]);
            if (pulses[at] < 0)
                place += CountWays(length, sum + 1);
        }

        range.WriteNumber(place, CountWays(shape.Length, count) + CountWays(shape.Length, count + 1));
    }

    // Puts one pulse after the other where it makes the direction most like that of the shape.
    private static void Search(Span<float> shape, Span<int> pulses, int count)
    {
        Span<float> doubled = stackalloc float[MostLength];
        Span<bool> isNegative = stackalloc bool[MostLength];
        doubled = doubled[..shape.Length];
        doubled.Clear();
        pulses.Clear();
        for (int i = 0; i < shape.Length; i++)
        {
            isNegative[i] = shape[i] < 0;
            shape[i] = Math.Abs(shape[i]);
        }

        float likeness = 0,
            energy = 0;
        int left = count;
        if (count > shape.Length >> 1)
        {
            float sum = 0;
            foreach (float value in shape)
                sum += value;
            if (!(sum > CeltMath.Tiny && sum < 64))
            {
                shape.Clear();
                shape[0] = sum = 1;
            }

            float scale = (count + .8f) * (1f / sum);
            for (int i = 0; i < shape.Length; i++)
            {
                int own = (int)MathF.Floor(scale * shape[i]);
                pulses[i] = own;
                energy += (float)own * own;
                likeness += shape[i] * own;
                doubled[i] = 2f * own;
                left -= own;
            }
        }

        if (left > shape.Length + 3)
        {
            energy += (float)left * left;
            energy += left * doubled[0];
            pulses[0] += left;
            left = 0;
        }

        for (; left > 0; left--)
        {
            energy += 1;
            int best = FindPlace(shape, doubled, likeness, energy);
            likeness += shape[best];
            energy += doubled[best];
            doubled[best] += 2;
            pulses[best]++;
        }

        for (int i = 0; i < shape.Length; i++)
        {
            if (isNegative[i])
                pulses[i] = -pulses[i];
        }
    }

    private static int FindPlace(ReadOnlySpan<float> shape, ReadOnlySpan<float> doubled, float likeness, float energy)
    {
        int best = 0;
        float bestLikeness = likeness + shape[0],
            bestEnergy = energy + doubled[0];
        bestLikeness *= bestLikeness;
        doubled = doubled[..shape.Length];
        for (int i = 1; i < shape.Length; i++)
        {
            float own = likeness + shape[i],
                ownEnergy = energy + doubled[i];
            own *= own;
            if (bestEnergy * own > ownEnergy * bestLikeness)
                (bestEnergy, bestLikeness, best) = (ownEnergy, own, i);
        }

        return best;
    }

    private static uint CountWays(int length, int count) =>
        CeltTables.PulseWays[RowAt[Math.Min(length, count)] + Math.Max(length, count)];

    private static float Decode(uint place, Span<int> pulses, int left)
    {
        float energy = 0;
        int at = 0,
            before,
            value;
        bool isNegative;
        uint ways;
        for (int length = pulses.Length; length > 2; length--)
        {
            ways = CountWays(length, left + 1);
            if (left < length)
            {
                uint own = CountWays(length, left);
                if (own <= place && place < ways)
                {
                    place -= own;
                    pulses[at++] = 0;
                    continue;
                }
            }

            isNegative = place >= ways;
            if (isNegative)
                place -= ways;
            before = left;
            while ((ways = CountWays(length, left)) > place)
                left--;
            place -= ways;
            value = isNegative ? left - before : before - left;
            pulses[at++] = value;
            energy += (float)value * value;
        }

        ways = 2 * (uint)left + 1;
        isNegative = place >= ways;
        if (isNegative)
            place -= ways;
        before = left;
        left = (int)((place + 1) >> 1);
        if (left > 0)
            place -= 2 * (uint)left - 1;
        value = before - left;
        value = isNegative ? -value : value;
        pulses[at++] = value;
        energy += (float)value * value;
        value = place != 0 ? -left : left;
        pulses[at] = value;
        return energy + (float)value * value;
    }

    // Few pulses would sound like single tones, so they are turned into their neighbours.
    private static void Spread(Span<float> samples, int blocks, int count, int spread, bool isBack)
    {
        const float Quarter = .5f * 3.141592653f;
        if (2 * count >= samples.Length || spread == 0)
            return;
        int factor = spread switch
            {
                1 => 15,
                2 => 10,
                _ => 5,
            },
            far = 0;
        float gain = (float)samples.Length / (samples.Length + factor * count),
            angle = .5f * (gain * gain),
            cosine = (float)Math.Cos(Quarter * angle),
            sine = (float)Math.Cos(Quarter * (1f - angle));
        if (samples.Length >= 8 * blocks)
        {
            far = 1;
            while ((far * far + far) * blocks + (blocks >> 2) < samples.Length)
                far++;
        }

        int length = samples.Length / blocks;
        for (int i = 0; i < blocks; i++)
        {
            Span<float> own = samples.Slice(i * length, length);
            if (isBack)
                Turn(own, 1, cosine, -sine);
            if (far > 0)
                Turn(own, far, sine, isBack ? -cosine : cosine);
            if (!isBack)
                Turn(own, 1, cosine, sine);
        }
    }

    private static void Turn(Span<float> samples, int distance, float cosine, float sine)
    {
        for (int i = 0; i < samples.Length - distance; i++)
            TurnPair(samples, i, distance, cosine, sine);
        for (int i = samples.Length - 2 * distance - 1; i >= 0; i--)
            TurnPair(samples, i, distance, cosine, sine);
    }

    private static void TurnPair(Span<float> samples, int at, int distance, float cosine, float sine)
    {
        float first = samples[at],
            second = samples[at + distance];
        samples[at + distance] = cosine * second + sine * first;
        samples[at] = cosine * first + -sine * second;
    }
}
