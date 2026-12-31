namespace Darkraise.Audio.Opus.Celt;

/// <summary>Tells how a frame of 960 samples is best encoded, from what is heard in it.</summary>
internal static class CeltAnalysis
{
    private const int Bands = CeltBands.Count;
    private const int Size = 3;
    private const int Blocks = 1 << Size;

    /// <summary>For each band and one of two choices, how much finer it is in time or in pitch than the others.</summary>
    internal static ReadOnlySpan<sbyte> Changes => [0, -2, 0, -3, 3, 0, 1, -1];

    /// <summary>Tells whether the sound begins suddenly, so that short blocks are better.</summary>
    /// <param name="samples">Those of the frame and 120 before, one channel behind the other.</param>
    /// <param name="channels">How many channels.</param>
    /// <param name="strength">Gets how sudden, 0 to 1.</param>
    /// <param name="channel">Gets the channel where it is the most.</param>
    internal static bool IsSudden(ReadOnlySpan<float> samples, int channels, out float strength, out int channel)
    {
        const float Decay = .0625f;
        ReadOnlySpan<byte> weights =
        [
            // csharpier-ignore
            255,
            255,
            156,
            110,
            86,
            70,
            59,
            51,
            45,
            40,
            37,
            33,
            31,
            28,
            26,
            25,
            23,
            22,
            21,
            20,
            19,
            18,
            17,
            16,
            16,
            15,
            15,
            14,
            13,
            13,
            12,
            12,
            12,
            12,
            11,
            11,
            11,
            10,
            10,
            10,
            9,
            9,
            9,
            9,
            9,
            9,
            8,
            8,
            8,
            8,
            8,
            7,
            7,
            7,
            7,
            7,
            7,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            6,
            5,
            5,
            5,
            5,
            5,
            5,
            5,
            5,
            5,
            5,
            5,
            5,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            4,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            3,
            2,
        ];
        int length = samples.Length / channels,
            half = length / 2,
            most = 0;
        Span<float> high = stackalloc float[length];
        channel = 0;
        for (int c = 0; c < channels; c++)
        {
            ReadOnlySpan<float> own = samples.Slice(c * length, length);
            float first = 0,
                second = 0;
            for (int i = 0; i < length; i++)
            {
                float value = own[i],
                    before = first;
                high[i] = first + value;
                first = first - value + .5f * second;
                second = value - before;
            }

            high[..12].Clear();
            float mean = 0,
                level = 0,
                loudest = 0;
            for (int i = 0; i < half; i++)
            {
                float energy = high[2 * i] * high[2 * i] + high[2 * i + 1] * high[2 * i + 1];
                mean += energy;
                level = energy + (1f - Decay) * level;
                high[i] = Decay * level;
            }

            level = 0;
            for (int i = half - 1; i >= 0; i--)
            {
                level = high[i] + .875f * level;
                high[i] = .125f * level;
                loudest = Math.Max(loudest, .125f * level);
            }

            mean = (float)Math.Sqrt((double)(mean * loudest) * .5 * half);
            float scale = half / (CeltMath.Tiny + mean);
            int sum = 0;
            for (int i = 12; i < half - 5; i += 4)
                sum += weights[(int)Math.Max(0, Math.Min(127, Math.Floor(64 * scale * (high[i] + CeltMath.Tiny))))];
            sum = 64 * sum * 4 / (6 * (half - 17));
            if (sum > most)
                (channel, most) = (c, sum);
        }

        float rise = Math.Max(0, (float)Math.Sqrt(27 * most) - 42);
        strength = (float)Math.Sqrt(Math.Max(0, .0069f * Math.Min(163, rise) - .139));
        return most > 200;
    }

    /// <summary>Tells the same from how much louder the bands are than in the frame before.</summary>
    internal static bool IsRising(ReadOnlySpan<float> loudness, ReadOnlySpan<float> before, int end, int channels)
    {
        Span<float> spread = stackalloc float[Bands];
        for (int i = 0; i < end; i++)
        {
            float own = channels == 1 ? before[i] : Math.Max(before[i], before[Bands + i]);
            spread[i] = i == 0 ? own : Math.Max(spread[i - 1] - 1, own);
        }

        for (int i = end - 2; i >= 0; i--)
            spread[i] = Math.Max(spread[i], spread[i + 1] - 1);
        float rise = 0;
        for (int c = 0; c < channels; c++)
        {
            for (int i = 2; i < end - 1; i++)
                rise += Math.Max(0, Math.Max(0, loudness[c * Bands + i]) - Math.Max(0, spread[i]));
        }

        return rise / (channels * (end - 3)) > 1;
    }

    /// <summary>Finds the bands that stand out and get more bits.</summary>
    /// <param name="loudness">How loud the bands are.</param>
    /// <param name="wholeLoudness">The same without short blocks.</param>
    /// <param name="end">The band behind the last.</param>
    /// <param name="channels">How many channels.</param>
    /// <param name="bytes">How long the frame is to be.</param>
    /// <param name="boosts">Gets how many steps more a band gets.</param>
    /// <param name="importance">Gets how much the choice of time or pitch counts in a band.</param>
    /// <param name="weights">Gets how much a band counts that others may hide.</param>
    /// <param name="depth">Gets how far the loudest band is above what is never heard.</param>
    /// <returns>All that the bands get, in eighths of a bit.</returns>
    internal static int FindBoosts(
        ReadOnlySpan<float> loudness,
        ReadOnlySpan<float> wholeLoudness,
        int end,
        int channels,
        int bytes,
        Span<int> boosts,
        Span<int> importance,
        Span<int> weights,
        out float depth
    )
    {
        const int SampleBits = 24;
        ReadOnlySpan<int> edges = CeltTables.Edges;
        Span<float> floor = stackalloc float[Bands],
            follower = stackalloc float[2 * Bands];
        depth = -31.9f;
        for (int i = 0; i < end; i++)
        {
            floor[i] =
                .0625f * CeltTables.Widths[i] + .5f + (9 - SampleBits) - CeltTables.Means[i] + .0062f * ((i + 5) * (i + 5));
        }

        for (int c = 0; c < channels; c++)
        {
            for (int i = 0; i < end; i++)
                depth = Math.Max(depth, loudness[c * Bands + i] - floor[i]);
        }

        FindWeights(loudness, floor, end, channels, depth, weights);
        boosts.Clear();
        if (bytes < 30 + 5 * Size)
        {
            importance.Fill(13);
            return 0;
        }

        int last = 0;
        for (int c = 0; c < channels; c++)
            Follow(wholeLoudness.Slice(c * Bands, end), floor, follower[(c * Bands)..], ref last);
        for (int i = 0; i < end; i++)
        {
            ref float own = ref follower[i];
            if (channels == 2)
            {
                ref float other = ref follower[Bands + i];
                other = Math.Max(other, own - 4);
                own = Math.Max(own, other - 4);
                own = .5f * (Math.Max(0, loudness[i] - own) + Math.Max(0, loudness[Bands + i] - other));
            }
            else
            {
                own = Math.Max(0, loudness[i] - own);
            }

            importance[i] = (int)MathF.Floor(.5f + 13 * CeltMath.PowerOfTwo(Math.Min(own, 4)));
        }

        int total = 0;
        for (int i = 0; i < end; i++)
        {
            float own = follower[i];
            if (i < 8)
                own *= 2;
            if (i >= 12)
                own = .5f * own;
            own = Math.Min(own, 4);
            int width = (channels * (edges[i + 1] - edges[i])) << Size;
            if (width > 48)
            {
                boosts[i] = (int)(own * 8);
                total += (boosts[i] * width << 3) / 8;
            }
            else
            {
                boosts[i] = (int)(own * width / 6);
                total += boosts[i] * 6 << 3;
            }
        }

        return total;
    }

    private static void FindWeights(
        ReadOnlySpan<float> loudness,
        ReadOnlySpan<float> floor,
        int end,
        int channels,
        float depth,
        Span<int> weights
    )
    {
        Span<float> signal = stackalloc float[Bands],
            mask = stackalloc float[Bands];
        for (int i = 0; i < end; i++)
        {
            signal[i] = loudness[i] - floor[i];
            if (channels == 2)
                signal[i] = Math.Max(signal[i], loudness[Bands + i] - floor[i]);
        }

        signal.CopyTo(mask);
        for (int i = 1; i < end; i++)
            mask[i] = Math.Max(mask[i], mask[i - 1] - 2);
        for (int i = end - 2; i >= 0; i--)
            mask[i] = Math.Max(mask[i], mask[i + 1] - 3);
        for (int i = 0; i < end; i++)
        {
            float above = signal[i] - Math.Max(Math.Max(0, depth - 12), mask[i]);
            weights[i] = 32 >> Math.Clamp(-(int)MathF.Floor(.5f + above), 0, 5);
        }
    }

    // Draws a smooth line below the bands; those above it stand out.
    private static void Follow(ReadOnlySpan<float> loudness, ReadOnlySpan<float> floor, Span<float> line, ref int last)
    {
        int end = loudness.Length;
        line[0] = loudness[0];
        for (int i = 1; i < end; i++)
        {
            if (loudness[i] > loudness[i - 1] + .5f)
                last = i;
            line[i] = Math.Min(line[i - 1] + 1.5f, loudness[i]);
        }

        for (int i = last - 1; i >= 0; i--)
            line[i] = Math.Min(line[i], Math.Min(line[i + 1] + 2, loudness[i]));
        for (int i = 2; i < end - 2; i++)
            line[i] = Math.Max(line[i], MiddleOf(loudness.Slice(i - 2, 5)) - 1);
        float edge = MiddleOf(loudness[..3]) - 1;
        line[0] = Math.Max(line[0], edge);
        line[1] = Math.Max(line[1], edge);
        edge = MiddleOf(loudness[(end - 3)..]) - 1;
        line[end - 2] = Math.Max(line[end - 2], edge);
        line[end - 1] = Math.Max(line[end - 1], edge);
        for (int i = 0; i < end; i++)
            line[i] = Math.Max(line[i], floor[i]);
    }

    private static float MiddleOf(ReadOnlySpan<float> values)
    {
        Span<float> sorted = stackalloc float[5];
        sorted = sorted[..values.Length];
        values.CopyTo(sorted);
        sorted.Sort();
        return sorted[values.Length / 2];
    }

    /// <summary>Chooses for each band whether it is finer in time or in pitch than the others.</summary>
    /// <param name="shapes">The shapes of one channel.</param>
    /// <param name="isShort">Whether the frame is made of short blocks.</param>
    /// <param name="strength">How sudden the sound begins.</param>
    /// <param name="cost">What a change from one band to the next costs.</param>
    /// <param name="importance">How much each band counts.</param>
    /// <param name="choices">Gets 0 or 1 for each band.</param>
    /// <returns>Which of two pairs the choices are of.</returns>
    internal static int ChooseChanges(
        ReadOnlySpan<float> shapes,
        bool isShort,
        float strength,
        int cost,
        ReadOnlySpan<int> importance,
        Span<int> choices
    )
    {
        const int MostWidth = 22 << Size;
        ReadOnlySpan<int> edges = CeltTables.Edges;
        float bias = .04f * Math.Max(-.25f, .5f - strength);
        int end = choices.Length;
        Span<int> wanted = stackalloc int[end];
        Span<float> copy = stackalloc float[MostWidth],
            finer = stackalloc float[MostWidth];
        for (int i = 0; i < end; i++)
        {
            int length = (edges[i + 1] - edges[i]) << Size,
                level = 0;
            bool isNarrow = edges[i + 1] - edges[i] == 1;
            Span<float> own = copy[..length];
            shapes.Slice(edges[i] << Size, length).CopyTo(own);
            float least = Measure(own, isShort ? Size : 0, bias);
            if (isShort && !isNarrow)
            {
                own.CopyTo(finer);
                CeltBands.Exchange(finer, length >> Size, Blocks);
                float measure = Measure(finer[..length], Size + 1, bias);
                if (measure < least)
                    (least, level) = (measure, -1);
            }

            for (int k = 0; k < Size + (isShort || isNarrow ? 0 : 1); k++)
            {
                CeltBands.Exchange(own, length >> k, 1 << k);
                float measure = Measure(own, isShort ? Size - k - 1 : k + 1, bias);
                if (measure < least)
                    (least, level) = (measure, k + 1);
            }

            wanted[i] = isShort ? 2 * level : -2 * level;
            if (isNarrow && (wanted[i] == 0 || wanted[i] == -2 * Size))
                wanted[i]--;
        }

        ReadOnlySpan<sbyte> table = Changes[(isShort ? 4 : 0)..];
        int selection =
            isShort
            && FindPath(wanted, importance, table[2..], isShort, cost, [])
                < FindPath(wanted, importance, table, isShort, cost, [])
                ? 1
                : 0;
        FindPath(wanted, importance, table[(2 * selection)..], isShort, cost, choices);
        return selection;
    }

    // The fewer big numbers a band has, the better it is encoded.
    private static float Measure(ReadOnlySpan<float> samples, int level, float bias)
    {
        float sum = 0;
        foreach (float sample in samples)
            sum += Math.Abs(sample);
        return sum + level * bias * sum;
    }

    // The cheapest way through all bands, of those that change and those that do not.
    private static int FindPath(
        ReadOnlySpan<int> wanted,
        ReadOnlySpan<int> importance,
        ReadOnlySpan<sbyte> table,
        bool isShort,
        int cost,
        Span<int> choices
    )
    {
        Span<bool> fromOne = stackalloc bool[2 * Bands];
        int zero = importance[0] * Math.Abs(wanted[0] - 2 * table[0]),
            one = importance[0] * Math.Abs(wanted[0] - 2 * table[1]) + (isShort ? 0 : cost);
        for (int i = 1; i < wanted.Length; i++)
        {
            fromOne[i] = zero >= one + cost;
            fromOne[Bands + i] = zero + cost >= one;
            (zero, one) = (
                Math.Min(zero, one + cost) + importance[i] * Math.Abs(wanted[i] - 2 * table[0]),
                Math.Min(zero + cost, one) + importance[i] * Math.Abs(wanted[i] - 2 * table[1])
            );
        }

        if (choices.IsEmpty)
            return Math.Min(zero, one);
        choices[^1] = zero < one ? 0 : 1;
        for (int i = choices.Length - 2; i >= 0; i--)
            choices[i] = fromOne[choices[i + 1] * Bands + i + 1] ? 1 : 0;
        return Math.Min(zero, one);
    }

    /// <summary>Tells whether low or high bands get more bits, 0 to 10.</summary>
    internal static int FindTrim(
        ReadOnlySpan<float> shapes,
        ReadOnlySpan<float> loudness,
        int end,
        int channels,
        float strength,
        int joint,
        int rate,
        ref float saving
    )
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        float trim =
            rate < 64_000 ? 4
            : rate < 80_000 ? 4 + 1f / 16 * ((rate - 64_000) >> 10)
            : 5;
        if (channels == 2)
        {
            int length = shapes.Length / 2;
            float sum = 0;
            for (int i = 0; i < 8; i++)
                sum += LikenessOf(shapes, length, edges[i], edges[i + 1]);
            sum = Math.Min(1, Math.Abs(1f / 8 * sum));
            float least = sum;
            for (int i = 8; i < joint; i++)
                least = Math.Min(least, Math.Abs(LikenessOf(shapes, length, edges[i], edges[i + 1])));
            least = Math.Min(1, Math.Abs(least));
            float low = CeltMath.Logarithm(1.001f - sum * sum),
                all = Math.Max(.5f * low, CeltMath.Logarithm(1.001f - least * least));
            trim += Math.Max(-4, .75f * low);
            saving = Math.Min(saving + .25f, -(.5f * all));
        }

        float tilt = 0;
        for (int c = 0; c < channels; c++)
        {
            for (int i = 0; i < end - 1; i++)
                tilt += loudness[c * Bands + i] * (2 + 2 * i - end);
        }

        tilt /= channels * (end - 1);
        trim -= Math.Max(-2, Math.Min(2, (tilt + 1) / 6));
        trim -= 2 * strength;
        return Math.Clamp((int)MathF.Floor(.5f + trim), 0, 10);
    }

    private static float LikenessOf(ReadOnlySpan<float> shapes, int length, int from, int to)
    {
        int at = from << Size,
            count = (to - from) << Size;
        return CeltMath.Sum(shapes.Slice(at, count), shapes[(length + at)..]);
    }

    /// <summary>Tells whether left and right are smaller than their middle and side.</summary>
    internal static bool IsDual(ReadOnlySpan<float> shapes)
    {
        const int Last = 13,
            Angles = 13;
        int length = shapes.Length / 2,
            width = CeltTables.Edges[Last];
        float apart = CeltMath.Tiny,
            joined = CeltMath.Tiny;
        for (int i = 0; i < width << Size; i++)
        {
            float left = shapes[i],
                right = shapes[length + i];
            apart += Math.Abs(left) + Math.Abs(right);
            joined += Math.Abs(left + right) + Math.Abs(left - right);
        }

        joined = .707107f * joined;
        return ((width << (Size + 1)) + Angles) * joined > (width << (Size + 1)) * apart;
    }

    /// <summary>Tells from which band on both channels have one shape; it only changes when the rate clearly does.</summary>
    internal static int FindJoint(int rate, int before)
    {
        ReadOnlySpan<byte> edges = [1, 2, 3, 4, 5, 6, 7, 8, 16, 24, 36, 44, 50, 56, 62, 67, 72, 79, 88, 106, 134],
            margins = [1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 3, 3, 4, 5, 6, 8, 8];
        int value = rate / 1000,
            joint = 0;
        while (joint < edges.Length && value >= edges[joint])
            joint++;
        bool isHeld =
            joint > before && value < edges[before] + margins[before]
            || joint < before && value > edges[before - 1] - margins[before - 1];
        return isHeld ? before : joint;
    }
}
