namespace Darkraise.Audio.Aac;

/// <summary>Adds the high frequencies of a channel: copies those below, and gives them the levels that the frame tells.</summary>
internal sealed class SbrChannel
{
    /// <summary>How many steps in time a frame has.</summary>
    internal const int Steps = 32;

    /// <summary>For how many steps the frequencies of a frame are known: some of the next are too.</summary>
    internal const int KnownSteps = 38;

    // The copied frequencies are made of the step and the two before.
    private const int Before = 2,
        LowSteps = KnownSteps + Before,
        Kept = LowSteps - Steps,
        Low = SbrFilters.Bands,
        All = SbrFilters.AllBands,
        MostSmooth = 4;
    private const float Loudest = 32768;

    private static readonly float[] s_smooth =
    [
        0.33333333333333f,
        0.30150283239582f,
        0.21816949906249f,
        0.11516383427084f,
        0.03183050093751f,
    ];

    private readonly float[] _sound = new float[SbrFilters.Past + AacChannel.Length];
    private readonly float[] _lowReal = new float[LowSteps * Low];
    private readonly float[] _lowImaginary = new float[LowSteps * Low];
    private readonly float[] _highReal = new float[KnownSteps * All];
    private readonly float[] _highImaginary = new float[KnownSteps * All];
    private readonly float[] _chirps = new float[SbrBands.MostNoiseBands];
    private readonly int[] _pastModes = new int[SbrBands.MostNoiseBands];

    // By step: the last ones of the frame before come first.
    private readonly float[] _gains = new float[(MostSmooth + KnownSteps) * SbrBands.MostBands];
    private readonly float[] _noises = new float[(MostSmooth + KnownSteps) * SbrBands.MostBands];
    private readonly bool[] _hadTone = new bool[SbrBands.MostBands];

    // Of the time at hand, by frequency.
    private readonly float[] _wanted = new float[SbrBands.MostBands];
    private readonly float[] _found = new float[SbrBands.MostBands];
    private readonly float[] _noise = new float[SbrBands.MostBands];
    private readonly float[] _gain = new float[SbrBands.MostBands];
    private readonly float[] _noiseGain = new float[SbrBands.MostBands];
    private readonly float[] _tone = new float[SbrBands.MostBands];
    private readonly bool[] _hasTone = new bool[SbrBands.MostBands];
    private readonly bool[] _isNearTone = new bool[SbrBands.MostBands];

    private int _pastStart = Low;
    private int _pastCount;
    private int _pastEnd = Steps;
    private int _pastTimeCount;
    private int _pastSudden = -1;
    private int _noisePlace;

    /// <summary>What the frame says.</summary>
    internal SbrFrame Frame { get; } = new();

    /// <summary>The frequencies of the frame: 64 for each of the 38 steps, of which the last 6 have only the lowest.</summary>
    internal float[] Real { get; } = new float[KnownSteps * All];

    /// <summary>The same, a quarter of a wave later.</summary>
    internal float[] Imaginary { get; } = new float[KnownSteps * All];

    /// <summary>Makes the frequencies of a frame.</summary>
    /// <param name="sound">Its 1,024 samples without the high ones.</param>
    /// <param name="header">How to add them; null to add none.</param>
    /// <param name="bands">The bands.</param>
    /// <param name="isNew">Whether the bands are others than before.</param>
    internal void Run(ReadOnlySpan<float> sound, SbrHeader? header, SbrBands? bands, bool isNew)
    {
        Split(sound);
        int start = bands?.Start ?? Low,
            count = 0,
            end = Steps,
            seam = _pastEnd - Steps;
        foreach (float[] high in (float[][])[_highReal, _highImaginary])
        {
            // What the frame before made beyond its end.
            Array.Copy(high, Steps * All, high, 0, seam * All);
            Array.Clear(high, seam * All, (KnownSteps - seam) * All);
        }

        if (bands is not null && header is not null)
        {
            (count, end) = (bands.Count, 2 * Frame.Times[Frame.TimeCount]);
            Copy(bands);
            Shape(header, bands, isNew);
        }
        else
        {
            Frame.Forget();
            Array.Clear(_hadTone);
        }

        for (int i = 0; i < KnownSteps; i++)
        {
            (int lows, int highs) = i < seam ? (_pastStart, _pastCount) : (start, count);
            Join(_lowReal, _highReal, Real, i, lows, highs);
            Join(_lowImaginary, _highImaginary, Imaginary, i, lows, highs);
        }

        (_pastStart, _pastCount, _pastEnd) = (start, count, end);
        (_pastTimeCount, _pastSudden) = (Frame.TimeCount, Frame.Sudden);
    }

    internal void Forget()
    {
        foreach (
            float[] values in (float[][])[_sound, _lowReal, _lowImaginary, _highReal, _highImaginary, _chirps, _gains, _noises]
        )
            Array.Clear(values);
        Array.Clear(_pastModes);
        Array.Clear(_hadTone);
        (_pastStart, _pastCount, _pastEnd, _pastTimeCount, _pastSudden) = (Low, 0, Steps, 0, -1);
        _noisePlace = 0;
        Frame.Forget();
    }

    private static void Join(float[] low, float[] high, float[] all, int step, int lows, int highs)
    {
        Span<float> to = all.AsSpan(step * All, All);
        to.Clear();
        low.AsSpan((step + Before) * Low, lows).CopyTo(to);
        high.AsSpan(step * All + lows, highs).CopyTo(to[lows..]);
    }

    private void Split(ReadOnlySpan<float> sound)
    {
        Array.Copy(_sound, sound.Length, _sound, 0, SbrFilters.Past);
        for (int i = 0; i < sound.Length; i++)
            _sound[SbrFilters.Past + i] = sound[i] * Loudest;
        Array.Copy(_lowReal, Steps * Low, _lowReal, 0, Kept * Low);
        Array.Copy(_lowImaginary, Steps * Low, _lowImaginary, 0, Kept * Low);
        for (int i = 0; i < Steps; i++)
        {
            SbrFilters.Split(
                _sound.AsSpan(i * Low),
                _lowReal.AsSpan((Kept + i) * Low, Low),
                _lowImaginary.AsSpan((Kept + i) * Low, Low)
            );
        }
    }

    // Copies frequencies up, and takes the tones out of them as far as the frame wants it.
    private void Copy(SbrBands bands)
    {
        Span<float> filters = stackalloc float[4 * Low];
        for (int k = 0; k < bands.First; k++)
            FindFilter(k, filters.Slice(4 * k, 4));
        for (int i = 0; i < bands.Noise.Length - 1; i++)
        {
            float wanted = (Frame.Modes[i], _pastModes[i]) switch
            {
                (0, 1) => 0.6f,
                (0, _) => 0,
                (1, 0) => 0.6f,
                (1, _) => 0.75f,
                (2, _) => 0.9f,
                _ => 0.98f,
            };
            float chirp = wanted < _chirps[i] ? 0.75f * wanted + 0.25f * _chirps[i] : 0.90625f * wanted + 0.09375f * _chirps[i];
            _chirps[i] = chirp < 0.015625f ? 0 : Math.Min(chirp, 0.99609375f);
            _pastModes[i] = Frame.Modes[i];
        }

        int first = 2 * Frame.Times[0],
            last = 2 * Frame.Times[Frame.TimeCount],
            to = bands.Start,
            band = 0;
        foreach ((int from, int count) in bands.Patches)
        {
            for (int k = from; k < from + count && to < bands.Start + bands.Count; k++, to++)
            {
                while (band < bands.Noise.Length - 2 && to >= bands.Noise[band + 1])
                    band++;
                float chirp = _chirps[band];
                (float oneReal, float oneImaginary) = (filters[4 * k] * chirp, filters[4 * k + 1] * chirp);
                (float twoReal, float twoImaginary) = (filters[4 * k + 2] * chirp * chirp, filters[4 * k + 3] * chirp * chirp);
                for (int i = first; i < last; i++)
                {
                    int at = (i + Before) * Low + k;
                    (float real, float imaginary) = (_lowReal[at], _lowImaginary[at]);
                    (float real1, float imaginary1) = (_lowReal[at - Low], _lowImaginary[at - Low]);
                    (float real2, float imaginary2) = (_lowReal[at - 2 * Low], _lowImaginary[at - 2 * Low]);
                    _highReal[i * All + to] =
                        real + real1 * oneReal - imaginary1 * oneImaginary + real2 * twoReal - imaginary2 * twoImaginary;
                    _highImaginary[i * All + to] =
                        imaginary + imaginary1 * oneReal + real1 * oneImaginary + imaginary2 * twoReal + real2 * twoImaginary;
                }
            }
        }
    }

    // What foretells a step from the two before.
    private void FindFilter(int k, Span<float> filter)
    {
        double r01 = 0,
            i01 = 0,
            r02 = 0,
            i02 = 0,
            r12 = 0,
            i12 = 0,
            e1 = 0,
            e2 = 0;
        for (int i = Before; i < LowSteps; i++)
        {
            int at = i * Low + k;
            double real = _lowReal[at],
                imaginary = _lowImaginary[at],
                real1 = _lowReal[at - Low],
                imaginary1 = _lowImaginary[at - Low],
                real2 = _lowReal[at - 2 * Low],
                imaginary2 = _lowImaginary[at - 2 * Low];
            r01 += real * real1 + imaginary * imaginary1;
            i01 += imaginary * real1 - real * imaginary1;
            r02 += real * real2 + imaginary * imaginary2;
            i02 += imaginary * real2 - real * imaginary2;
            r12 += real1 * real2 + imaginary1 * imaginary2;
            i12 += imaginary1 * real2 - real1 * imaginary2;
            e1 += real1 * real1 + imaginary1 * imaginary1;
            e2 += real2 * real2 + imaginary2 * imaginary2;
        }

        double divisor = e2 * e1 - (r12 * r12 + i12 * i12) / (1 + 1e-6),
            twoReal = 0,
            twoImaginary = 0,
            oneReal = 0,
            oneImaginary = 0;
        if (divisor != 0)
        {
            twoReal = (r01 * r12 - i01 * i12 - r02 * e1) / divisor;
            twoImaginary = (r01 * i12 + i01 * r12 - i02 * e1) / divisor;
        }

        if (e1 != 0)
        {
            oneReal = -(r01 + twoReal * r12 + twoImaginary * i12) / e1;
            oneImaginary = -(i01 + twoImaginary * r12 - twoReal * i12) / e1;
        }

        bool isWild =
            !(oneReal * oneReal + oneImaginary * oneImaginary < 16) || !(twoReal * twoReal + twoImaginary * twoImaginary < 16);
        filter.Clear();
        if (!isWild)
            (filter[0], filter[1], filter[2], filter[3]) = (
                (float)oneReal,
                (float)oneImaginary,
                (float)twoReal,
                (float)twoImaginary
            );
    }

    private void Shape(SbrHeader header, SbrBands bands, bool isNew)
    {
        int first = 2 * Frame.Times[0],
            count = bands.Count,
            smooth = header.IsSmoothInTime ? MostSmooth : 0,
            pastSudden = _pastSudden >= 0 && _pastSudden == _pastTimeCount ? 0 : -1;
        if (isNew)
            _noisePlace = 0;
        foreach (float[] gains in (float[][])[_gains, _noises])
            Array.Copy(gains, _pastEnd * SbrBands.MostBands, gains, first * SbrBands.MostBands, MostSmooth * SbrBands.MostBands);
        Span<bool> hadTone = stackalloc bool[SbrBands.MostBands];
        _hadTone.CopyTo(hadTone);
        for (int time = 0; time < Frame.TimeCount; time++)
        {
            bool isSudden = time == Frame.Sudden || time == pastSudden;
            int from = 2 * Frame.Times[time],
                to = 2 * Frame.Times[time + 1];
            Array.Clear(_hasTone);
            for (int i = 0; i < bands.High.Length - 1; i++)
            {
                int middle = (bands.High[i] + bands.High[i + 1]) / 2 - bands.Start;
                _hasTone[middle] = Frame.HasTone[i] && (time >= Frame.Sudden || hadTone[middle]);
            }

            Measure(header, bands, time, from, to);
            FindGains(bands, isSudden, header.LimiterGain);
            for (int i = from; i < to; i++)
            {
                _gain.AsSpan(0, count).CopyTo(_gains.AsSpan((MostSmooth + i) * SbrBands.MostBands));
                _noiseGain.AsSpan(0, count).CopyTo(_noises.AsSpan((MostSmooth + i) * SbrBands.MostBands));
            }

            if (isNew && time == 0)
            {
                for (int i = first; i < first + MostSmooth; i++)
                {
                    _gain.AsSpan(0, count).CopyTo(_gains.AsSpan(i * SbrBands.MostBands));
                    _noiseGain.AsSpan(0, count).CopyTo(_noises.AsSpan(i * SbrBands.MostBands));
                }
            }

            for (int i = from; i < to; i++)
                Apply(bands, i, isSudden ? 0 : smooth, isSudden);
            _hasTone.CopyTo(_hadTone, 0);
        }
    }

    // How loud each frequency is to be, and how loud it is.
    private void Measure(SbrHeader header, SbrBands bands, int time, int from, int to)
    {
        int[] places = Frame.IsFine[time] ? bands.High : bands.Low;
        for (int band = 0; band < places.Length - 1; band++)
        {
            (int start, int end) = (places[band] - bands.Start, places[band + 1] - bands.Start);
            _wanted.AsSpan(start, end - start).Fill(Frame.Levels[time][band]);
            _isNearTone.AsSpan(start, end - start).Fill(_hasTone.AsSpan(start, end - start).Contains(true));
            float all = 0;
            for (int m = start; m < end; m++)
            {
                float sum = 0;
                for (int i = from; i < to; i++)
                {
                    int at = i * All + bands.Start + m;
                    sum += _highReal[at] * _highReal[at] + _highImaginary[at] * _highImaginary[at];
                }

                _found[m] = sum / (to - from);
                all += sum;
            }

            if (!header.IsSmoothInFrequency)
                _found.AsSpan(start, end - start).Fill(all / ((to - from) * (end - start)));
        }

        float[] noise = Frame.NoiseLevels[Frame.NoiseTimeCount > 1 && Frame.Times[time] >= Frame.NoiseTimes[1] ? 1 : 0];
        for (int band = 0; band < bands.Noise.Length - 1; band++)
            _noise.AsSpan((bands.Noise[band] - bands.Start)..(bands.Noise[band + 1] - bands.Start)).Fill(noise[band]);
    }

    private void FindGains(SbrBands bands, bool isSudden, int limiterGain)
    {
        const float Tiny = 1e-12f,
            MostGain = 1e5f,
            MostBoost = 1.584893192f;
        float limit = limiterGain switch
        {
            0 => 0.70795f,
            1 => 1,
            2 => 1.41254f,
            _ => 1e10f,
        };
        for (int m = 0; m < bands.Count; m++)
        {
            float share = _noise[m] / (1 + _noise[m]);
            _noiseGain[m] = MathF.Sqrt(_wanted[m] * share);
            _tone[m] = _hasTone[m] ? MathF.Sqrt(_wanted[m] / (1 + _noise[m])) : 0;
            _gain[m] = MathF.Sqrt(
                _wanted[m]
                    / (1 + _found[m])
                    * (
                        _isNearTone[m] ? share
                        : isSudden ? 1
                        : 1 / (1 + _noise[m])
                    )
            );
        }

        for (int band = 0; band < bands.Limits.Length - 1; band++)
        {
            (int start, int end) = (bands.Limits[band] - bands.Start, bands.Limits[band + 1] - bands.Start);
            float wanted = Tiny,
                found = Tiny,
                made = Tiny;
            for (int m = start; m < end; m++)
            {
                wanted += _wanted[m];
                found += _found[m];
            }

            float most = Math.Min(limit * MathF.Sqrt(wanted / found), MostGain);
            for (int m = start; m < end; m++)
            {
                if (_gain[m] > most)
                {
                    _noiseGain[m] *= most / _gain[m];
                    _gain[m] = most;
                }

                made += _found[m] * _gain[m] * _gain[m] + _tone[m] * _tone[m];
                if (_tone[m] == 0 && !isSudden)
                    made += _noiseGain[m] * _noiseGain[m];
            }

            float boost = Math.Min(MathF.Sqrt(wanted / made), MostBoost);
            for (int m = start; m < end; m++)
            {
                _gain[m] *= boost;
                _noiseGain[m] *= boost;
                _tone[m] *= boost;
            }
        }
    }

    private void Apply(SbrBands bands, int step, int smooth, bool isSudden)
    {
        ReadOnlySpan<float> random = SbrTables.Noise;
        int row = (MostSmooth + step) * SbrBands.MostBands,
            to = step * All + bands.Start;
        for (int m = 0; m < bands.Count; m++)
        {
            float gain = _gains[row + m],
                noise = _noises[row + m];
            if (smooth > 0)
            {
                (gain, noise) = (0, 0);
                for (int i = 0; i <= smooth; i++)
                {
                    gain += _gains[row + m - i * SbrBands.MostBands] * s_smooth[i];
                    noise += _noises[row + m - i * SbrBands.MostBands] * s_smooth[i];
                }
            }

            float real = _highReal[to + m] * gain,
                imaginary = _highImaginary[to + m] * gain;
            if (_tone[m] != 0)
            {
                // By the step and not by a count, so that it is the same after a seek.
                float tone = (step & 2) == 0 ? _tone[m] : -_tone[m];
                if ((step & 1) == 0)
                    real += tone;
                else
                    imaginary += ((bands.Start + m) & 1) == 0 ? tone : -tone;
            }
            else if (!isSudden)
            {
                int at = 2 * ((_noisePlace + m + 1) & 511);
                real += noise * random[at];
                imaginary += noise * random[at + 1];
            }

            _highReal[to + m] = real;
            _highImaginary[to + m] = imaginary;
        }

        _noisePlace = (_noisePlace + bands.Count) & 511;
    }
}
