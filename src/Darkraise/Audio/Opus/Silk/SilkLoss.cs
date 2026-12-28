namespace Darkraise.Audio.Opus.Silk;

/// <summary>Makes up sound where a frame is missing, of what was heard before.</summary>
internal sealed class SilkLoss
{
    private const int RandomLength = 128;

    private readonly short[] _taps = new short[SilkChannel.Taps];
    private readonly short[] _filter = new short[SilkChannel.MostOrder];
    private readonly int[] _gains = new int[2];
    private readonly short[] _left = new short[SilkChannel.MostLength];
    private readonly int[] _working = new int[2 * SilkChannel.MostLength];
    private int _rate;
    private int _pitch;
    private int _randomScale;
    private int _seed;
    private int _pitchScale;
    private int _partLength;
    private int _parts;
    private int _energy;
    private int _energyShift;
    private bool _wasLost;

    /// <summary>How loud the noise in what was made up is, times how loud all of it is.</summary>
    internal int NoiseGain => SilkMath.Multiply((short)_randomScale, _gains[1]);

    internal void Reset()
    {
        Array.Clear(_taps);
        Array.Clear(_filter);
        (_rate, _randomScale, _seed, _pitchScale, _energy, _energyShift, _wasLost) = (0, 0, 0, 0, 0, 0, false);
        Begin(0);
    }

    /// <summary>Keeps what is needed of a frame that was decoded.</summary>
    internal void Update(SilkChannel channel)
    {
        const int LeastGain = 11_469,
            MostGain = 15_565,
            Taps = SilkChannel.Taps;
        Follow(channel);
        int parts = channel.Parts,
            most = 0;
        Array.Clear(_taps);
        if (channel.Kind == SilkChannel.Voiced)
        {
            for (int i = 0; i < parts && i * channel.PartLength < channel.Lags[parts - 1]; i++)
            {
                int gain = 0;
                foreach (short tap in channel.PitchFilters.AsSpan((parts - 1 - i) * Taps, Taps))
                    gain += tap;
                if (gain > most)
                    (most, _pitch) = (gain, channel.Lags[parts - 1 - i] << 8);
            }

            int middle = (short)most;
            if (most < LeastGain)
                middle = (short)middle * (short)((LeastGain << 10) / Math.Max(most, 1)) >> 10;
            else if (most > MostGain)
                middle = (short)middle * (short)((MostGain << 14) / Math.Max(most, 1)) >> 14;
            _taps[Taps / 2] = (short)middle;
        }
        else
        {
            _pitch = channel.Rate * 18 << 8;
        }

        channel.Filters[1].AsSpan(0, channel.Order).CopyTo(_filter);
        _pitchScale = channel.PitchScale;
        channel.Gains.AsSpan(parts - 2, 2).CopyTo(_gains);
        (_partLength, _parts) = (channel.PartLength, parts);
    }

    /// <summary>Makes a frame up.</summary>
    internal void Conceal(SilkChannel channel, Span<short> target)
    {
        const int Dampen = 64_881,
            Drift = 655,
            Taps = SilkChannel.Taps,
            Most = SilkChannel.MostOrder;
        ReadOnlySpan<short> pitchFalls = [32_440, 31_130],
            voicedFalls = [31_130, 26_214],
            otherFalls = [32_440, 29_491];
        Follow(channel);
        int memory = channel.MemoryLength,
            order = channel.Order,
            times = Math.Min(channel.Lost, 1),
            firstGain = _gains[0] >> 6,
            lastGain = _gains[1] >> 6;
        if (channel.IsFresh)
            Array.Clear(_filter);
        bool isVoiced = channel.KindBefore == SilkChannel.Voiced;
        ReadOnlySpan<int> noise = FindNoise(channel, firstGain, lastGain);
        int fall = isVoiced ? voicedFalls[times] : otherFalls[times],
            scale = _randomScale;
        Span<short> filter = _filter.AsSpan(0, order);
        SilkFilter.Dampen(filter, Dampen);
        if (channel.Lost == 0)
        {
            scale = 1 << 14;
            if (isVoiced)
            {
                foreach (short tap in _taps)
                    scale = (short)(scale - tap);
                scale = Math.Max(3277, scale) * _pitchScale >> 14;
            }
            else
            {
                int inverse = Math.Clamp(SilkFilter.InverseGain(filter), 1 << 22, 1 << 27) << 3;
                fall = SilkMath.MultiplyLow(inverse, fall) >> 14;
            }
        }

        int seed = _seed,
            lag = SilkMath.Round(_pitch, 8),
            start = memory - lag - order - Taps / 2,
            gain = Math.Min(SilkMath.Invert(_gains[1], 46), int.MaxValue >> 1);
        SilkFilter.Remove(channel.Memory.AsSpan(start, memory - start), filter, _left.AsSpan(start));
        for (int i = start + order; i < memory; i++)
            _working[i] = SilkMath.MultiplyLow(gain, _left[i]);
        int at = memory;
        for (int part = 0; part < channel.Parts; part++)
        {
            for (int i = 0; i < channel.PartLength; i++, at++)
            {
                int predicted = SilkChannel.PredictPitch(_working, at - lag + Taps / 2, _taps);
                seed = SilkMath.NextRandom(seed);
                _working[at] = predicted + SilkMath.MultiplyLow(noise[seed >> 25 & RandomLength - 1], scale) << 2;
            }

            foreach (ref short tap in _taps.AsSpan())
                tap = (short)(pitchFalls[times] * tap >> 15);
            scale = (short)scale * (short)fall >> 15;
            _pitch = Math.Min(_pitch + SilkMath.MultiplyLow(_pitch, Drift), 18 * channel.Rate << 8);
            lag = SilkMath.Round(_pitch, 8);
        }

        Span<int> state = _working.AsSpan(memory - Most);
        channel.State.CopyTo(state);
        for (int i = 0; i < channel.Length; i++)
        {
            int value = SilkMath.AddClamped(state[Most + i], SilkFilter.Predict(state.Slice(Most + i - order, order), filter));
            state[Most + i] = value;
            target[i] = SilkMath.Clamp16(SilkMath.Round(SilkMath.Multiply(value, lastGain), 8));
        }

        state.Slice(channel.Length, Most).CopyTo(channel.State);
        (_seed, _randomScale) = (seed, scale);
        Array.Fill(channel.Lags, lag);
    }

    /// <summary>Lets the first frame behind those that were made up begin no louder than they were.</summary>
    internal void Join(Span<short> target, bool isLost)
    {
        if (isLost)
        {
            _energy = SilkMath.Energy(target, out _energyShift);
            _wasLost = true;
            return;
        }

        if (!_wasLost)
            return;
        _wasLost = false;
        int energy = SilkMath.Energy(target, out int shift);
        if (shift > _energyShift)
            _energy >>= shift - _energyShift;
        else
            energy >>= _energyShift - shift;
        if (energy <= _energy)
            return;
        int zeros = SilkMath.LeadingZeros(_energy) - 1;
        _energy <<= zeros;
        energy >>= Math.Max(24 - zeros, 0);
        int gain = SilkMath.SquareRoot(_energy / Math.Max(energy, 1)) << 4,
            step = ((1 << 16) - gain) / target.Length << 2;
        for (int i = 0; i < target.Length; i++)
        {
            target[i] = (short)SilkMath.MultiplyLow(gain, target[i]);
            gain += step;
            if (gain > 1 << 16)
                break;
        }
    }

    // The quieter of the last two parts sounds less like a voice.
    private ReadOnlySpan<int> FindNoise(SilkChannel channel, int firstGain, int lastGain)
    {
        int first = Measure(channel.Parts - 2, firstGain, out int firstShift),
            last = Measure(channel.Parts - 1, lastGain, out int lastShift),
            end = first >> lastShift < last >> firstShift ? _parts - 1 : _parts;
        return channel.Excitation.AsSpan(Math.Max(0, end * _partLength - RandomLength), RandomLength);

        int Measure(int part, int gain, out int shift)
        {
            Span<short> samples = stackalloc short[SilkChannel.MostLength / SilkChannel.MostParts];
            samples = samples[..channel.PartLength];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = SilkMath.Clamp16(SilkMath.Multiply(channel.Excitation[part * channel.PartLength + i], gain) >> 8);
            return SilkMath.Energy(samples, out shift);
        }
    }

    private void Follow(SilkChannel channel)
    {
        if (channel.Rate == _rate)
            return;
        Begin(channel.Length);
        _rate = channel.Rate;
    }

    private void Begin(int length)
    {
        _pitch = length << 7;
        Array.Fill(_gains, 1 << 16);
        (_partLength, _parts) = (20, 2);
    }
}
