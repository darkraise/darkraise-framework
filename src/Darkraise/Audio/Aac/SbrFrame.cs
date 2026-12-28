using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>What a frame says about the added high frequencies of a channel.</summary>
internal sealed class SbrFrame
{
    internal const int MostTimes = 5;

    private const int Slots = 16;

    private readonly bool[] _byTime = new bool[MostTimes];
    private readonly bool[] _noiseByTime = new bool[2];
    private readonly int[] _last = new int[SbrBands.MostBands];
    private readonly int[] _lastNoise = new int[SbrBands.MostNoiseBands];
    private bool _isLastFine;

    /// <summary>How many times of the frame have levels of their own.</summary>
    internal int TimeCount { get; private set; }

    /// <summary>Where they begin, and the end of the last, in 16ths of a frame.</summary>
    internal int[] Times { get; } = new int[MostTimes + 1];

    /// <summary>Whether the levels of a time are those of fine bands.</summary>
    internal bool[] IsFine { get; } = new bool[MostTimes];

    /// <summary>How many times have noise of their own.</summary>
    internal int NoiseTimeCount { get; private set; }

    /// <summary>Where they begin, and the end of the last.</summary>
    internal int[] NoiseTimes { get; } = new int[3];

    /// <summary>The time that begins with a sudden sound; -1 for none.</summary>
    internal int Sudden { get; private set; } = -1;

    /// <summary>Whether levels are in steps of 3 dB.</summary>
    internal bool IsCoarse { get; private set; }

    /// <summary>How much each band of noise is freed of its tones.</summary>
    internal int[] Modes { get; } = new int[SbrBands.MostNoiseBands];

    /// <summary>The levels in steps, by time and band.</summary>
    internal int[][] Steps { get; } = [.. Enumerable.Range(0, MostTimes).Select(_ => new int[SbrBands.MostBands])];

    /// <summary>The levels of the noise in steps, by time and band.</summary>
    internal int[][] NoiseSteps { get; } = [.. Enumerable.Range(0, 2).Select(_ => new int[SbrBands.MostNoiseBands])];

    /// <summary>The energies, by time and band.</summary>
    internal float[][] Levels { get; } = [.. Enumerable.Range(0, MostTimes).Select(_ => new float[SbrBands.MostBands])];

    /// <summary>The noise against the energies, by time and band.</summary>
    internal float[][] NoiseLevels { get; } = [.. Enumerable.Range(0, 2).Select(_ => new float[SbrBands.MostNoiseBands])];

    /// <summary>The fine bands that a tone is added to.</summary>
    internal bool[] HasTone { get; } = new bool[SbrBands.MostBands];

    internal bool TryReadTimes(ref MpegBits bits, bool isCoarse)
    {
        const int Fixed = 0,
            FixedStart = 1,
            FixedEnd = 2;
        int kind = bits.Read(2);
        IsCoarse = isCoarse;
        Sudden = -1;
        if (kind == Fixed)
        {
            int count = 1 << bits.Read(2);
            if (count > 4)
                return false;
            TimeCount = count;
            if (count == 1)
                IsCoarse = false;
            IsFine.AsSpan().Fill(bits.Read(1) != 0);
            for (int i = 0; i <= count; i++)
                Times[i] = i * Slots / count;
            SetNoiseTimes(count / 2);
            return true;
        }

        int start = kind == FixedStart ? 0 : bits.Read(2),
            end = Slots + (kind == FixedEnd ? 0 : bits.Read(2)),
            starts = kind == FixedStart ? 0 : bits.Read(2),
            ends = kind == FixedEnd ? 0 : bits.Read(2);
        TimeCount = starts + ends + 1;
        if (TimeCount > MostTimes)
            return false;
        Times[0] = start;
        for (int i = 1; i <= starts; i++)
            Times[i] = Times[i - 1] + 2 * bits.Read(2) + 2;
        Times[TimeCount] = end;
        for (int i = TimeCount - 1; i > starts; i--)
            Times[i] = Times[i + 1] - 2 * bits.Read(2) - 2;
        for (int i = 0; i < TimeCount; i++)
        {
            if (Times[i] >= Times[i + 1])
                return false;
        }

        int place = bits.Read(
            TimeCount < 2 ? 1
            : TimeCount < 4 ? 2
            : 3
        );
        if (place > TimeCount + 1)
            return false;
        for (int i = 0; i < TimeCount; i++)
            IsFine[kind == FixedStart ? TimeCount - 1 - i : i] = bits.Read(1) != 0;
        if (kind == FixedEnd)
        {
            Sudden = place > 1 ? place - 1 : -1;
            SetNoiseTimes(
                place switch
                {
                    0 => 1,
                    1 => TimeCount - 1,
                    _ => place - 1,
                }
            );
            return true;
        }

        Sudden = place == 0 ? -1 : TimeCount + 1 - place;
        SetNoiseTimes(place < 2 ? TimeCount - 1 : TimeCount + 1 - place);
        return true;
    }

    /// <summary>Takes over the times of the other channel.</summary>
    internal void CopyTimes(SbrFrame other)
    {
        (TimeCount, NoiseTimeCount, Sudden, IsCoarse) = (other.TimeCount, other.NoiseTimeCount, other.Sudden, other.IsCoarse);
        other.Times.CopyTo(Times, 0);
        other.NoiseTimes.CopyTo(NoiseTimes, 0);
        other.IsFine.CopyTo(IsFine, 0);
    }

    internal void ReadDirections(ref MpegBits bits)
    {
        for (int i = 0; i < TimeCount; i++)
            _byTime[i] = bits.Read(1) != 0;
        for (int i = 0; i < NoiseTimeCount; i++)
            _noiseByTime[i] = bits.Read(1) != 0;
    }

    internal void ReadModes(ref MpegBits bits, SbrBands bands)
    {
        for (int i = 0; i < bands.Noise.Length - 1; i++)
            Modes[i] = bits.Read(2);
    }

    /// <summary>Reads the levels.</summary>
    /// <param name="bits">Where.</param>
    /// <param name="bands">The bands.</param>
    /// <param name="isBalance">Whether they are the balance of two channels.</param>
    internal bool TryReadLevels(ref MpegBits bits, SbrBands bands, bool isBalance)
    {
        ReadOnlySpan<sbyte> time = (isBalance, IsCoarse) switch
            {
                (false, false) => SbrTables.EnvelopeTime,
                (false, true) => SbrTables.CoarseTime,
                (true, false) => SbrTables.EnvelopeTimeBalance,
                _ => SbrTables.CoarseTimeBalance,
            },
            frequency = (isBalance, IsCoarse) switch
            {
                (false, false) => SbrTables.EnvelopeFrequency,
                (false, true) => SbrTables.CoarseFrequency,
                (true, false) => SbrTables.EnvelopeFrequencyBalance,
                _ => SbrTables.CoarseFrequencyBalance,
            };
        int first = 7 - (isBalance ? 1 : 0) - (IsCoarse ? 1 : 0),
            scale = isBalance ? 2 : 1;
        for (int i = 0; i < TimeCount; i++)
        {
            int[] steps = Steps[i],
                places = IsFine[i] ? bands.High : bands.Low,
                pastPlaces = _isLastFine ? bands.High : bands.Low;
            int count = places.Length - 1;
            if (!_byTime[i])
            {
                steps[0] = scale * bits.Read(first);
                for (int j = 1; j < count; j++)
                    steps[j] = steps[j - 1] + scale * ReadCode(ref bits, frequency);
            }
            else
            {
                for (int j = 0, past = 0; j < count; j++)
                {
                    while (past < pastPlaces.Length - 2 && pastPlaces[past + 1] <= places[j])
                        past++;
                    steps[j] = _last[past] + scale * ReadCode(ref bits, time);
                }
            }

            if (!AreWithin(steps.AsSpan(0, count), 127) || bits.IsOver)
                return false;
            steps.CopyTo(_last, 0);
            _isLastFine = IsFine[i];
        }

        return true;
    }

    /// <summary>Reads the levels of the noise.</summary>
    /// <param name="bits">Where.</param>
    /// <param name="bands">The bands.</param>
    /// <param name="isBalance">Whether they are the balance of two channels.</param>
    internal bool TryReadNoise(ref MpegBits bits, SbrBands bands, bool isBalance)
    {
        ReadOnlySpan<sbyte> time = isBalance ? SbrTables.NoiseTimeBalance : SbrTables.NoiseTime,
            frequency = isBalance ? SbrTables.CoarseFrequencyBalance : SbrTables.CoarseFrequency;
        int scale = isBalance ? 2 : 1,
            count = bands.Noise.Length - 1;
        for (int i = 0; i < NoiseTimeCount; i++)
        {
            int[] steps = NoiseSteps[i];
            for (int j = 0; j < count; j++)
            {
                steps[j] =
                    _noiseByTime[i] ? _lastNoise[j] + scale * ReadCode(ref bits, time)
                    : j == 0 ? scale * bits.Read(5)
                    : steps[j - 1] + scale * ReadCode(ref bits, frequency);
            }

            if (!AreWithin(steps.AsSpan(0, count), 30) || bits.IsOver)
                return false;
            steps.CopyTo(_lastNoise, 0);
        }

        return true;
    }

    internal void ReadTones(ref MpegBits bits, SbrBands bands)
    {
        Array.Clear(HasTone);
        if (bits.Read(1) == 0)
            return;
        for (int i = 0; i < bands.High.Length - 1; i++)
            HasTone[i] = bits.Read(1) != 0;
    }

    /// <summary>Makes energies of the steps of a channel on its own.</summary>
    // The loudest that can be told in fine steps. Twice that would be no number in what is reckoned from it.
    private const double MostPower = 70;

    internal void Scale()
    {
        double size = IsCoarse ? 1 : 0.5;
        for (int i = 0; i < TimeCount; i++)
        {
            for (int j = 0; j < SbrBands.MostBands; j++)
                Levels[i][j] = (float)Math.Pow(2, Math.Min(Steps[i][j] * size + 6, MostPower));
        }

        for (int i = 0; i < NoiseTimeCount; i++)
        {
            for (int j = 0; j < SbrBands.MostNoiseBands; j++)
                NoiseLevels[i][j] = (float)Math.Pow(2, 6 - NoiseSteps[i][j]);
        }
    }

    /// <summary>Makes energies of the steps of two channels, of which the second has the balance.</summary>
    internal static void Scale(SbrFrame left, SbrFrame right)
    {
        double size = left.IsCoarse ? 1 : 0.5;
        int middle = left.IsCoarse ? 12 : 24;
        for (int i = 0; i < left.TimeCount; i++)
        {
            for (int j = 0; j < SbrBands.MostBands; j++)
            {
                (left.Levels[i][j], right.Levels[i][j]) = Share(left.Steps[i][j] * size + 7, (middle - right.Steps[i][j]) * size);
            }
        }

        for (int i = 0; i < left.NoiseTimeCount; i++)
        {
            for (int j = 0; j < SbrBands.MostNoiseBands; j++)
                (left.NoiseLevels[i][j], right.NoiseLevels[i][j]) = Share(7 - left.NoiseSteps[i][j], 12 - right.NoiseSteps[i][j]);
        }

        static (float, float) Share(double both, double balance)
        {
            double share = Math.Pow(2, Math.Min(both, MostPower)) / (1 + Math.Pow(2, balance));
            return ((float)share, (float)(share * Math.Pow(2, balance)));
        }
    }

    internal void Forget()
    {
        Array.Clear(_last);
        Array.Clear(_lastNoise);
        Array.Clear(HasTone);
        _isLastFine = false;
        (TimeCount, NoiseTimeCount, Sudden) = (0, 0, -1);
    }

    private void SetNoiseTimes(int middle)
    {
        NoiseTimeCount = TimeCount > 1 ? 2 : 1;
        NoiseTimes[0] = Times[0];
        NoiseTimes[1] = Times[TimeCount > 1 ? middle : 1];
        NoiseTimes[2] = Times[TimeCount];
    }

    private static bool AreWithin(ReadOnlySpan<int> steps, int most) => !steps.ContainsAnyExceptInRange(0, most);

    internal static int ReadCode(ref MpegBits bits, ReadOnlySpan<sbyte> tree)
    {
        int place = 0;
        while (true)
        {
            place = tree[2 * place + bits.Read(1)];
            if (place < 0)
                return place + 64;
        }
    }
}
