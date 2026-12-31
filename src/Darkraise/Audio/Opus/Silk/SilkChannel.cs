namespace Darkraise.Audio.Opus.Silk;

/// <summary>How a frame of SILK depends on the one before.</summary>
internal enum SilkCoding
{
    /// <summary>Not at all.</summary>
    Alone,

    /// <summary>Not at all, and nothing is told of the loudness of the pitch.</summary>
    AloneWithoutScale,

    /// <summary>Loudness and pitch are told as steps.</summary>
    AfterAnother,
}

/// <summary>Decodes one channel of SILK.</summary>
internal sealed class SilkChannel
{
    internal const int Silent = 0;
    internal const int Voiced = 2;
    internal const int Taps = 5;
    internal const int MostParts = 4;
    internal const int MostRate = 16;
    internal const int MostLength = 20 * MostRate;
    internal const int MostOrder = SilkFilter.MostOrder;
    private const int MostPackets = 3;

    private readonly SilkLoss _loss = new();
    private readonly SilkNoise _noise = new();
    private readonly short[] _pulses = new short[MostLength];
    private readonly sbyte[] _gainSteps = new sbyte[MostParts];
    private readonly sbyte[] _spectrumSteps = new sbyte[MostOrder + 1];
    private readonly sbyte[] _filterSteps = new sbyte[MostParts];
    private readonly short[] _left = new short[MostLength];
    private readonly int[] _pitched = new int[2 * MostLength];
    private readonly int[] _residual = new int[MostLength / MostParts];
    private readonly int[] _working = new int[MostLength / MostParts + MostOrder];
    private int _lagStep;
    private int _contour;
    private int _filterSet;
    private int _scaleStep;
    private int _interpolation;
    private int _seed;
    private int _kind;
    private int _offsetKind;
    private int _toldKind;
    private int _toldLag;
    private int _gainBefore;

    internal SilkResampler Resampler { get; } = new();

    /// <summary>In thousands a second; 0 before the first frame.</summary>
    internal int Rate { get; private set; }

    internal int Order { get; private set; }

    /// <summary>Four parts of 5 ms, or two.</summary>
    internal int Parts { get; private set; }

    internal int PartLength { get; private set; }

    internal int Length { get; private set; }

    /// <summary>How much of what was heard is kept for the pitch.</summary>
    internal int MemoryLength { get; private set; }

    internal int Lost { get; private set; }

    internal int KindBefore { get; set; }

    internal int LagBefore { get; private set; }

    internal int GainStep { get; set; }

    internal bool IsFresh { get; private set; }

    internal int FramesPerPacket { get; private set; }

    internal int FramesDecoded { get; set; }

    internal bool[] IsActive { get; } = new bool[MostPackets];

    internal bool[] HasCopy { get; } = new bool[MostPackets];

    /// <summary>The pulses with 14 bits behind the point.</summary>
    internal int[] Excitation { get; } = new int[MostLength];

    /// <summary>The sound before.</summary>
    internal short[] Memory { get; } = new short[MostLength + MostLength / 2];

    /// <summary>The state of the filter.</summary>
    internal int[] State { get; } = new int[MostOrder];

    internal short[] Spectrum { get; } = new short[MostOrder];

    /// <summary>The filter of the first half, and that of the second.</summary>
    internal short[][] Filters { get; } = [new short[MostOrder], new short[MostOrder]];

    internal int[] Gains { get; } = new int[MostParts];

    internal int[] Lags { get; } = new int[MostParts];

    /// <summary>The filter of the pitch for each part.</summary>
    internal short[] PitchFilters { get; } = new short[MostParts * Taps];

    internal int PitchScale { get; private set; }

    internal SilkLoss Loss => _loss;

    /// <summary>The kind of the frame that was read last.</summary>
    internal int Kind => _kind;

    internal void Reset()
    {
        (Rate, Order, Parts, PartLength, Length, MemoryLength, Lost, KindBefore, LagBefore) = (0, 0, 0, 0, 0, 0, 0, 0, 0);
        (GainStep, FramesPerPacket, FramesDecoded, PitchScale) = (0, 0, 0, 0);
        (_toldKind, _toldLag, _interpolation, _kind) = (0, 0, 0, 0);
        IsFresh = true;
        _gainBefore = 1 << 16;
        Array.Clear(Excitation);
        Array.Clear(Memory);
        Array.Clear(State);
        Array.Clear(Spectrum);
        Array.Clear(IsActive);
        Array.Clear(HasCopy);
        _loss.Reset();
        _noise.Reset();
    }

    /// <summary>Forgets the sound before, which was not that of this channel.</summary>
    internal void Restart()
    {
        IsFresh = true;
        (LagBefore, GainStep, KindBefore) = (100, 10, Silent);
        Array.Clear(Memory);
        Array.Clear(State);
    }

    /// <summary>Sets what the next frames are like.</summary>
    /// <param name="rate">Thousands of samples a second: 8, 12 or 16.</param>
    /// <param name="duration">Milliseconds of a packet: 10, 20, 40 or 60.</param>
    internal void SetFormat(int rate, int duration)
    {
        const int FrameDuration = 20;
        FramesPerPacket = Math.Max(duration / FrameDuration, 1);
        Parts = duration < FrameDuration ? 2 : MostParts;
        PartLength = 5 * rate;
        if (Rate != rate)
        {
            Resampler.Begin(rate);
            MemoryLength = 20 * rate;
            Order = rate == MostRate ? MostOrder : 10;
            Rate = rate;
            Restart();
        }

        Length = Parts * PartLength;
    }

    /// <summary>Reads a frame that only repeats another, for when that is lost.</summary>
    internal void SkipCopy(OpusRangeDecoder range, SilkCoding coding)
    {
        ReadChoices(range, true, coding);
        SilkPulses.Read(range, _pulses, _kind, _offsetKind, Length);
    }

    /// <summary>Decodes a frame, or makes one up in its place.</summary>
    internal void Decode(OpusRangeDecoder? range, SilkCoding coding, Span<short> target)
    {
        PitchScale = 0;
        if (range is not null)
        {
            ReadChoices(range, IsActive[FramesDecoded], coding);
            SilkPulses.Read(range, _pulses, _kind, _offsetKind, Length);
            Prepare(coding);
            Synthesize(target);
            Remember(target);
            _loss.Update(this);
            Lost = 0;
            KindBefore = _kind;
            IsFresh = false;
        }
        else
        {
            _loss.Conceal(this, target);
            Lost++;
            Remember(target);
        }

        _noise.Run(this, target);
        _loss.Join(target, Lost > 0);
        LagBefore = Lags[Parts - 1];
    }

    private void Remember(ReadOnlySpan<short> target)
    {
        int kept = MemoryLength - Length;
        Memory.AsSpan(Length, kept).CopyTo(Memory);
        target.CopyTo(Memory.AsSpan(kept));
    }

    private void ReadChoices(OpusRangeDecoder range, bool isActive, SilkCoding coding)
    {
        ReadOnlySpan<byte> active = [232, 158, 10, 0],
            quiet = [230, 0],
            fine = [224, 192, 160, 128, 96, 64, 32, 0],
            interpolation = [243, 221, 192, 181, 0],
            scales = [128, 64, 0],
            seeds = [192, 128, 64, 0];
        int choice = isActive ? range.ReadChoice(active) + 2 : range.ReadChoice(quiet);
        (_kind, _offsetKind) = (choice >> 1, choice & 1);
        _gainSteps[0] = (sbyte)(
            coding == SilkCoding.AfterAnother
                ? range.ReadChoice(SilkTables.GainSteps)
                : (range.ReadChoice(SilkTables.Gains[(_kind * 8)..]) << 3) + range.ReadChoice(fine)
        );
        for (int i = 1; i < Parts; i++)
            _gainSteps[i] = (sbyte)range.ReadChoice(SilkTables.GainSteps);
        new SilkSpectrum(Order == MostOrder).Read(range, _kind == Voiced, _spectrumSteps);
        _interpolation = Parts == MostParts ? range.ReadChoice(interpolation) : 4;
        if (_kind == Voiced)
        {
            int step = coding == SilkCoding.AfterAnother && _toldKind == Voiced ? range.ReadChoice(SilkTables.LagSteps) : 0;
            _lagStep =
                step > 0
                    ? (short)(_toldLag + step - 9)
                    : range.ReadChoice(SilkTables.Lags) * (Rate >> 1)
                        + range.ReadChoice(
                            Rate switch
                            {
                                16 => fine,
                                12 => [213, 171, 128, 85, 43, 0],
                                _ => seeds,
                            }
                        );
            _toldLag = _lagStep;
            _contour = range.ReadChoice(
                (Rate == 8, Parts == MostParts) switch
                {
                    (true, true) => SilkTables.NarrowContours,
                    (true, false) => SilkTables.ShortNarrowContours,
                    (false, true) => SilkTables.Contours,
                    (false, false) => SilkTables.ShortContours,
                }
            );
            _filterSet = range.ReadChoice(SilkTables.Filters);
            for (int i = 0; i < Parts; i++)
                _filterSteps[i] = (sbyte)
                    range.ReadChoice(
                        _filterSet switch
                        {
                            0 => SilkTables.Filters0,
                            1 => SilkTables.Filters1,
                            _ => SilkTables.Filters2,
                        }
                    );
            _scaleStep = coding == SilkCoding.Alone ? range.ReadChoice(scales) : 0;
        }

        _toldKind = _kind;
        _seed = range.ReadChoice(seeds);
    }

    // Makes of what was read the numbers the sound is made with.
    private void Prepare(SilkCoding coding)
    {
        const int DampenAfterLoss = 63_570;
        SetGains(coding == SilkCoding.AfterAnother);
        Span<short> spectrum = stackalloc short[MostOrder];
        spectrum = spectrum[..Order];
        new SilkSpectrum(Order == MostOrder).Decode(_spectrumSteps, spectrum);
        SilkFilter.FromSpectrum(spectrum, Filters[1]);
        if (IsFresh)
            _interpolation = 4;
        if (_interpolation < 4)
        {
            Span<short> between = stackalloc short[MostOrder];
            for (int i = 0; i < Order; i++)
                between[i] = (short)(Spectrum[i] + (_interpolation * (spectrum[i] - Spectrum[i]) >> 2));
            SilkFilter.FromSpectrum(between[..Order], Filters[0]);
        }
        else
        {
            Filters[1].CopyTo(Filters[0], 0);
        }

        spectrum.CopyTo(Spectrum);
        if (Lost > 0)
        {
            foreach (short[] filter in Filters)
                SilkFilter.Dampen(filter.AsSpan(0, Order), DampenAfterLoss);
        }

        if (_kind == Voiced)
        {
            SetPitch();
        }
        else
        {
            Array.Clear(Lags);
            Array.Clear(PitchFilters);
            PitchScale = 0;
        }
    }

    private void SetGains(bool isAfterAnother)
    {
        const int Offset = 2090,
            Scale = 1_907_825,
            MostStep = 63;
        for (int i = 0; i < Parts; i++)
        {
            int step = _gainSteps[i];
            if (i == 0 && !isAfterAnother)
            {
                GainStep = Math.Max(step, GainStep - 16);
            }
            else
            {
                step -= 4;
                int twice = 8 + GainStep;
                GainStep += step > twice ? (step << 1) - twice : step;
            }

            GainStep = Math.Clamp(GainStep, 0, MostStep);
            Gains[i] = SilkMath.PowerOfTwo(Math.Min(SilkMath.MultiplyLow(Scale, GainStep) + Offset, 3967));
        }
    }

    private void SetPitch()
    {
        ReadOnlySpan<short> scales = [15_565, 12_288, 8192];
        bool isLong = Parts == MostParts;
        ReadOnlySpan<sbyte> lags = (Rate == 8, isLong) switch
        {
            (true, true) => SilkTables.NarrowContourLags,
            (true, false) => SilkTables.ShortNarrowContourLags,
            (false, true) => SilkTables.ContourLags,
            (false, false) => SilkTables.ShortContourLags,
        };
        int row = lags.Length / Parts,
            least = 2 * Rate,
            most = 18 * Rate,
            filtersAt = _filterSet switch
            {
                0 => 0,
                1 => 8,
                _ => 24,
            };
        for (int i = 0; i < Parts; i++)
        {
            Lags[i] = Math.Clamp(least + _lagStep + lags[i * row + _contour], least, most);
            ReadOnlySpan<sbyte> taps = SilkTables.FilterTaps.Slice((filtersAt + _filterSteps[i]) * Taps, Taps);
            for (int k = 0; k < Taps; k++)
                PitchFilters[i * Taps + k] = (short)(taps[k] << 7);
        }

        PitchScale = scales[_scaleStep];
    }

    private void Synthesize(Span<short> target)
    {
        const int One = 1 << 16;
        SetExcitation();
        State.CopyTo(_working, 0);
        int at = MemoryLength;
        for (int part = 0; part < Parts; part++)
        {
            ReadOnlySpan<short> filter = Filters[part >> 1].AsSpan(0, Order);
            Span<short> taps = PitchFilters.AsSpan(part * Taps, Taps);
            Span<short> own = target.Slice(part * PartLength, PartLength);
            ReadOnlySpan<int> pulses = Excitation.AsSpan(part * PartLength, PartLength);
            int kind = _kind,
                gain = Gains[part],
                inverse = SilkMath.Invert(gain, 47),
                change = One;
            if (gain != _gainBefore)
            {
                change = SilkMath.Divide(_gainBefore, gain, 16);
                foreach (ref int value in _working.AsSpan(0, MostOrder))
                    value = SilkMath.Multiply(change, value);
            }

            _gainBefore = gain;
            // Leaves a voice that was made up gently.
            if (Lost > 0 && KindBefore == Voiced && _kind != Voiced && part < MostParts / 2)
            {
                taps.Clear();
                taps[Taps / 2] = 1 << 12;
                kind = Voiced;
                Lags[part] = LagBefore;
            }

            if (kind == Voiced)
            {
                AddPitch(target, part, at, inverse, change);
                at += PartLength;
                pulses = _residual;
            }

            for (int i = 0; i < own.Length; i++)
            {
                int value = SilkMath.AddClamped(
                    pulses[i],
                    SilkFilter.Predict(_working.AsSpan(i + MostOrder - filter.Length, filter.Length), filter)
                );
                _working[MostOrder + i] = value;
                own[i] = SilkMath.Clamp16(SilkMath.Round(SilkMath.Multiply(value, gain >> 6), 8));
            }

            _working.AsSpan(PartLength, MostOrder).CopyTo(_working);
        }

        _working.AsSpan(0, MostOrder).CopyTo(State);
    }

    private void SetExcitation()
    {
        const int Level = 80 << 4;
        ReadOnlySpan<short> offsets = [100, 240, 32, 100];
        int seed = _seed,
            offset = offsets[(_kind >> 1) * 2 + _offsetKind] << 4;
        for (int i = 0; i < Length; i++)
        {
            seed = SilkMath.NextRandom(seed);
            int value = (_pulses[i] << 14) + offset;
            value -= Math.Sign(_pulses[i]) * Level;
            Excitation[i] = seed < 0 ? -value : value;
            seed += _pulses[i];
        }
    }

    // Adds to the pulses of a part what was heard one pitch before.
    private void AddPitch(ReadOnlySpan<short> target, int part, int at, int inverse, int change)
    {
        const int One = 1 << 16;
        int lag = Lags[part],
            reach = lag + Taps / 2;
        ReadOnlySpan<short> taps = PitchFilters.AsSpan(part * Taps, Taps);
        if (part == 0 || part == 2 && _interpolation < 4)
        {
            // The filter is a new one, so what is before is filtered again.
            int start = MemoryLength - lag - Order - Taps / 2;
            if (part == 2)
                target[..(2 * PartLength)].CopyTo(Memory.AsSpan(MemoryLength));
            SilkFilter.Remove(
                Memory.AsSpan(start + part * PartLength, MemoryLength - start),
                Filters[part >> 1].AsSpan(0, Order),
                _left.AsSpan(start)
            );
            if (part == 0)
                inverse = SilkMath.MultiplyLow(inverse, PitchScale) << 2;
            for (int i = 1; i <= reach; i++)
                _pitched[at - i] = SilkMath.MultiplyLow(inverse, _left[MemoryLength - i]);
        }
        else if (change != One)
        {
            foreach (ref int value in _pitched.AsSpan(at - reach, reach))
                value = SilkMath.Multiply(change, value);
        }

        ReadOnlySpan<int> pulses = Excitation.AsSpan(part * PartLength, PartLength);
        for (int i = 0; i < pulses.Length; i++, at++)
        {
            int predicted = PredictPitch(_pitched, at - lag + Taps / 2, taps);
            _residual[i] = pulses[i] + (predicted << 1);
            _pitched[at] = _residual[i] << 1;
        }
    }

    /// <summary>What a filter of five numbers says, of which the first is for the newest sample.</summary>
    internal static int PredictPitch(ReadOnlySpan<int> samples, int newest, ReadOnlySpan<short> taps)
    {
        int sum = 2;
        for (int k = 0; k < Taps; k++)
            sum += SilkMath.MultiplyLow(samples[newest - k], taps[k]);
        return sum;
    }
}
