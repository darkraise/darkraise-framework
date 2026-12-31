namespace Darkraise.Audio.Opus.Silk;

/// <summary>Fills silence that was made up with the noise that was heard behind the voice.</summary>
internal sealed class SilkNoise
{
    private const int Most = SilkChannel.MostOrder;

    private readonly int[] _samples = new int[SilkChannel.MostLength];
    private readonly short[] _spectrum = new short[Most];
    private readonly int[] _state = new int[Most];
    private readonly int[] _working = new int[SilkChannel.MostLength + Most];
    private int _rate;
    private int _gain;
    private int _seed;

    internal void Reset()
    {
        Array.Clear(_samples);
        Array.Clear(_state);
        _rate = 0;
        Begin(0);
    }

    internal void Run(SilkChannel channel, Span<short> target)
    {
        if (channel.Rate != _rate)
        {
            Begin(channel.Order);
            _rate = channel.Rate;
        }

        if (channel.Lost > 0)
        {
            Add(channel, target);
            return;
        }

        if (channel.KindBefore == SilkChannel.Silent)
            Listen(channel);
        _state.AsSpan(0, channel.Order).Clear();
    }

    private void Begin(int order)
    {
        int step = short.MaxValue / (order + 1);
        for (int i = 0; i < order; i++)
            _spectrum[i] = (short)((i + 1) * step);
        (_gain, _seed) = (0, 3_176_576);
    }

    private void Listen(SilkChannel channel)
    {
        const int Smooth = 16_348,
            SmoothGain = 4634,
            Threshold = 46_396;
        for (int i = 0; i < channel.Order; i++)
            _spectrum[i] += (short)SilkMath.MultiplyLow(channel.Spectrum[i] - _spectrum[i], Smooth);
        int loudest = 0,
            length = channel.PartLength;
        for (int i = 1; i < channel.Parts; i++)
            loudest = channel.Gains[i] > channel.Gains[loudest] ? i : loudest;
        _samples.AsSpan(0, (channel.Parts - 1) * length).CopyTo(_samples.AsSpan(length));
        channel.Excitation.AsSpan(loudest * length, length).CopyTo(_samples);
        for (int i = 0; i < channel.Parts; i++)
        {
            int gain = channel.Gains[i];
            _gain += SilkMath.MultiplyLow(gain - _gain, SmoothGain);
            if (SilkMath.Multiply(_gain, Threshold) > gain)
                _gain = gain;
        }
    }

    private void Add(SilkChannel channel, Span<short> target)
    {
        int gain = channel.Loss.NoiseGain;
        if (gain >= 1 << 21 || _gain > 1 << 23)
        {
            gain = (_gain >> 16) * (_gain >> 16) - ((gain >> 16) * (gain >> 16) << 5);
            gain = SilkMath.SquareRoot(gain) << 16;
        }
        else
        {
            gain = SilkMath.Multiply(_gain, _gain) - (SilkMath.Multiply(gain, gain) << 5);
            gain = SilkMath.SquareRoot(gain) << 8;
        }

        gain >>= 6;
        int mask = 255;
        while (mask > target.Length)
            mask >>= 1;
        Span<short> filter = stackalloc short[Most];
        SilkFilter.FromSpectrum(_spectrum.AsSpan(0, channel.Order), filter);
        filter = filter[..channel.Order];
        _state.CopyTo(_working, 0);
        for (int i = 0; i < target.Length; i++)
        {
            _seed = SilkMath.NextRandom(_seed);
            int value = SilkMath.AddClamped(
                _samples[_seed >> 24 & mask],
                SilkFilter.Predict(_working.AsSpan(Most + i - filter.Length, filter.Length), filter)
            );
            _working[Most + i] = value;
            target[i] = SilkMath.Clamp16(target[i] + SilkMath.Clamp16(SilkMath.Round(SilkMath.Multiply(value, gain), 8)));
        }

        _working.AsSpan(target.Length, Most).CopyTo(_state);
    }
}
