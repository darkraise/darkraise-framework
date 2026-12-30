namespace Darkraise.Audio.Aac;

/// <summary>The bands of added high frequencies, in 64ths of what the sound can hold.</summary>
internal sealed class SbrBands
{
    internal const int MostBands = 48,
        MostNoiseBands = 5;

    private const int MostPatches = 5;

    private readonly int[] _master;

    private SbrBands(int[] master, int first, int last, SbrBandChoice choice, int limiterBands, int rate)
    {
        _master = master;
        First = first;
        High = master[choice.Crossover..];
        Start = High[0];
        Count = High[^1] - Start;
        int odd = (High.Length - 1) & 1;
        Low = [Start, .. Enumerable.Range(1, High.Length / 2).Select(i => High[2 * i - odd])];
        Noise = NoiseBands(choice.Noise, last);
        Patches = FindPatches(rate);
        Limits = LimitBands(limiterBands);
    }

    /// <summary>The first frequency of all bands, below which nothing is taken from.</summary>
    internal int First { get; }

    /// <summary>The first frequency that is added.</summary>
    internal int Start { get; }

    /// <summary>How many are added.</summary>
    internal int Count { get; }

    /// <summary>The bands in fine steps: their starts, and the end of the last.</summary>
    internal int[] High { get; }

    /// <summary>The same in coarse steps.</summary>
    internal int[] Low { get; }

    /// <summary>The same for noise.</summary>
    internal int[] Noise { get; }

    /// <summary>The same for the limits of the gain.</summary>
    internal int[] Limits { get; }

    /// <summary>From where, and how many, frequencies are copied, one after the other.</summary>
    internal (int From, int Count)[] Patches { get; }

    /// <summary>Finds the bands for a sample rate, that with the added frequencies.</summary>
    /// <returns>Null when the header does not fit the rate or itself.</returns>
    internal static SbrBands? Create(SbrHeader header, int rate)
    {
        SbrBandChoice choice = header.Bands;
        ReadOnlySpan<sbyte> starts = rate switch
        {
            < 18783 => [-8, -7, -6, -5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7],
            < 23004 => [-5, -4, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 9, 11, 13],
            < 27713 => [-5, -3, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 9, 11, 13, 16],
            < 37566 => [-6, -4, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 9, 11, 13, 16],
            < 75132 => [-4, -2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 9, 11, 13, 16, 20],
            _ => [-2, -1, 0, 1, 2, 3, 4, 5, 6, 7, 9, 11, 13, 16, 20, 24],
        };
        int step = rate < 32000 ? 0
            : rate < 64000 ? 1
            : 2,
            first = Round(128.0 * (3000 + 1000 * step) / rate) + starts[choice.Start],
            lowest = Round(128.0 * (6000 + 2000 * step) / rate);
        if (first < 1 || lowest is < 1 or > 64)
            return null;
        int last = choice.Stop switch
        {
            15 => 3 * first,
            14 => 2 * first,
            _ => lowest + Steps(lowest, 64, 13).Take(choice.Stop).Sum(),
        };
        last = Math.Min(last, 64);
        if (
            last <= first
            || last - first
                > (
                    rate <= 32000 ? 48
                    : rate < 46009 ? 35
                    : 32
                )
        )
            return null;
        int[]? master = choice.Scale == 0 ? EvenBands(first, last, choice.IsAltered) : GrowingBands(first, last, choice);
        if (master is null || master.Length < 2 || choice.Crossover >= master.Length - 1 || master[choice.Crossover] > 32)
            return null;
        if (master[^1] > 64 || master[^1] - master[choice.Crossover] > MostBands)
            return null;
        var bands = new SbrBands(master, first, last, choice, header.LimiterBands, rate);
        return bands.Patches.Length is > 0 and <= MostPatches && bands.Noise.Length - 1 <= MostNoiseBands ? bands : null;
    }

    private static int Round(double value) => (int)Math.Floor(value + 0.5);

    // The sizes of bands that grow evenly from one frequency to another, the smallest first.
    private static int[] Steps(int from, int to, int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(i =>
                    Round(from * Math.Pow((double)to / from, (i + 1.0) / count))
                    - Round(from * Math.Pow((double)to / from, (double)i / count))
                )
                .Order(),
        ];

    private static int[]? EvenBands(int first, int last, bool isAltered)
    {
        int size = isAltered ? 2 : 1,
            count = isAltered ? (last - first + 2) / 4 * 2 : (last - first) / 2 * 2;
        if (count <= 0)
            return null;
        int[] sizes = new int[count];
        Array.Fill(sizes, size);
        int left = last - first - count * size,
            change = Math.Sign(left);
        for (int i = left < 0 ? 0 : count - 1; left != 0; i -= change, left -= change)
        {
            if (i < 0 || i >= count)
                return null;
            sizes[i] += change;
        }

        return Sum(first, sizes);
    }

    private static int[]? GrowingBands(int first, int last, SbrBandChoice choice)
    {
        int perOctave = choice.Scale switch
        {
            1 => 12,
            2 => 10,
            _ => 8,
        };
        bool isTwo = (double)last / first > 2.2449;
        int middle = isTwo ? 2 * first : last;
        int count = 2 * Round(perOctave * Math.Log2((double)middle / first) / 2);
        if (count <= 0)
            return null;
        int[] sizes = Steps(first, middle, count);
        if (sizes[0] <= 0)
            return null;
        if (!isTwo)
            return Sum(first, sizes);
        int more = 2 * Round(perOctave * Math.Log2((double)last / middle) / (choice.IsAltered ? 2.6 : 2));
        if (more <= 0)
            return Sum(first, sizes);
        int[] upper = Steps(middle, last, more);
        if (upper[0] < sizes[^1])
        {
            int change = Math.Min(sizes[^1] - upper[0], (upper[^1] - upper[0]) / 2);
            upper[0] += change;
            upper[^1] -= change;
            Array.Sort(upper);
        }

        return upper[0] <= 0 ? null : Sum(first, [.. sizes, .. upper]);
    }

    private static int[] Sum(int start, int[] sizes)
    {
        int[] starts = new int[sizes.Length + 1];
        starts[0] = start;
        for (int i = 0; i < sizes.Length; i++)
            starts[i + 1] = starts[i] + sizes[i];
        return starts;
    }

    private int[] NoiseBands(int perOctave, int last)
    {
        int count = Math.Max(1, Round(perOctave * Math.Log2((double)last / Start))),
            lows = Low.Length - 1,
            at = 0;
        int[] starts = new int[count + 1];
        starts[0] = Low[0];
        for (int i = 1; i <= count; i++)
        {
            at += (lows - at) / (count + 1 - i);
            starts[i] = Low[at];
        }

        return starts;
    }

    private (int From, int Count)[] FindPatches(int rate)
    {
        var patches = new List<(int From, int Count)>();
        int goal = Round(2.048e6 / rate),
            end = Start + Count,
            most = First,
            filled = Start,
            at = _master.Length - 1;
        if (goal < end)
            at = Array.FindIndex(_master, place => place >= goal);
        for (int tries = 0; tries < 64; tries++)
        {
            int next,
                odd,
                place = at + 1;
            do
            {
                place--;
                next = _master[place];
                odd = (next - 2 + First) & 1;
            } while (place > 0 && next > First - 1 + most - odd);
            int count = Math.Max(next - filled, 0);
            if (count > 0)
            {
                int from = First - odd - count;
                if (from < 0)
                    return [];
                patches.Add((from, count));
                (filled, most) = (next, next);
            }
            else
            {
                most = Start;
            }

            if (_master[at] - next < 3)
                at = _master.Length - 1;
            if (next != end)
                continue;
            if (patches.Count > 1 && patches[^1].Count < 3)
                patches.RemoveAt(patches.Count - 1);
            return [.. patches];
        }

        return [];
    }

    private int[] LimitBands(int choice)
    {
        if (choice == 0)
            return [Low[0], Low[^1]];
        double perOctave = choice switch
        {
            1 => 1.2,
            2 => 2,
            _ => 3,
        };
        var borders = new List<int> { Start };
        foreach ((_, int count) in Patches)
            borders.Add(borders[^1] + count);
        List<int> starts = [.. Low, .. borders.Skip(1).SkipLast(1)];
        starts.Sort();
        for (int i = 1; i < starts.Count; )
        {
            if (Math.Log2((double)starts[i] / starts[i - 1]) * perOctave >= 0.49)
                i++;
            else if (starts[i] == starts[i - 1] || !borders.Contains(starts[i]))
                starts.RemoveAt(i);
            else if (!borders.Contains(starts[i - 1]))
                starts.RemoveAt(i - 1);
            else
                i++;
        }

        return [.. starts];
    }
}
