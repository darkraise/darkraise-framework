namespace Darkraise.Audio.Opus.Celt;

/// <summary>Decodes the part of Opus that was made for music, with the arithmetic of libopus.</summary>
internal sealed class CeltDecoder
{
    private const int Bands = CeltBands.Count;
    private const int MemoryLength = 2048;
    private const int Overlap = CeltTransform.Overlap;
    private const int MostLength = 960;
    private const int Order = 24;
    private const int MostPeriod = 1024;
    private const int LeastPeriod = 15;
    private const float Silence = -28;

    private readonly int _channels;
    private readonly float[][] _memory;
    private readonly float[][] _filters;
    private readonly float[] _emphasis = new float[2];
    private readonly float[] _loudness = new float[2 * Bands];
    private readonly float[] _before = new float[2 * Bands];
    private readonly float[] _earlier = new float[2 * Bands];
    private readonly float[] _background = new float[2 * Bands];
    private readonly float[] _shapes = new float[2 * MostLength];
    private readonly float[] _spectrum = new float[MostLength];
    private readonly float[] _second = new float[MostLength];
    private readonly float[] _excitation = new float[MostPeriod + Order];
    private readonly float[] _left = new float[MostPeriod];
    private readonly CeltBands _bands = new();
    private readonly CeltAllocation _allocation = new();
    private readonly OpusRangeDecoder _own = new();
    private int _pitch;
    private int _lost;
    private bool _onlyNoise;
    private bool _hasPitch;
    private Comb _comb;
    private Comb _combBefore;

    internal CeltDecoder(int channels)
    {
        _channels = channels;
        _memory = new float[channels][];
        _filters = new float[channels][];
        for (int c = 0; c < channels; c++)
        {
            _memory[c] = new float[MemoryLength + Overlap];
            _filters[c] = new float[Order];
        }

        Reset();
    }

    /// <summary>The first band: 17 when the ones below are of SILK.</summary>
    internal int Start { get; set; }

    /// <summary>The band behind the last.</summary>
    internal int End { get; set; } = Bands;

    /// <summary>How many channels the frames have.</summary>
    internal int Coded { get; set; } = 1;

    /// <summary>The state of the range decoder behind the last frame.</summary>
    internal uint FinalRange => _bands.Seed;

    internal void Reset()
    {
        for (int c = 0; c < _channels; c++)
        {
            Array.Clear(_memory[c]);
            Array.Clear(_filters[c]);
        }

        Array.Clear(_emphasis);
        Array.Clear(_loudness);
        Array.Fill(_before, Silence);
        Array.Fill(_earlier, Silence);
        Array.Clear(_background);
        (_pitch, _lost, _onlyNoise, _hasPitch) = (0, 0, true, false);
        (_comb, _combBefore) = (default, default);
        _bands.Seed = 0;
    }

    /// <summary>Decodes a frame of its own.</summary>
    internal void Decode(byte[] data, int start, int length, Span<float> target)
    {
        _own.Begin(data, start, length);
        Decode(_own, target);
    }

    /// <summary>Decodes a frame, or makes one up in its place.</summary>
    /// <param name="range">The frame, of which SILK may have read a part; null when it is lost.</param>
    /// <param name="target">Gets 120, 240, 480 or 960 samples for each channel, one of each after the other.</param>
    internal void Decode(OpusRangeDecoder? range, Span<float> target)
    {
        int length = target.Length / _channels,
            size = int.Log2(length / Overlap);
        if (range is null || range.Length <= 1)
            Conceal(length, size);
        else
            DecodeFrame(range, length, size);
        for (int c = 0; c < _channels; c++)
        {
            float before = _emphasis[c];
            ReadOnlySpan<float> own = _memory[c].AsSpan(MemoryLength - length, length);
            for (int i = 0; i < own.Length; i++)
            {
                float value = own[i] + 1e-30f + before;
                before = 0.85000610f * value;
                target[i * _channels + c] = value * (1 / 32_768f);
            }

            _emphasis[c] = before;
        }
    }

    private void DecodeFrame(OpusRangeDecoder range, int length, int size)
    {
        int bytes = range.Length,
            total = bytes * 8,
            used = range.BitsUsed;
        if (_lost == 0)
            _onlyNoise = false;
        if (Coded == 1)
        {
            for (int i = 0; i < Bands; i++)
                _loudness[i] = Math.Max(_loudness[i], _loudness[Bands + i]);
        }

        bool isSilent = used >= total || used == 1 && range.ReadBit(15);
        if (isSilent)
        {
            range.Skip(total - range.BitsUsed);
            used = total;
        }

        Comb comb = default;
        if (Start == 0 && used + 16 <= total)
        {
            if (range.ReadBit(1))
                comb = ReadComb(range, total);
            used = range.BitsUsed;
        }

        bool isShort = false;
        if (size > 0 && used + 3 <= total)
        {
            isShort = range.ReadBit(3);
            used = range.BitsUsed;
        }

        bool isAlone = used + 3 <= total && range.ReadBit(3);
        if (!isAlone && _lost != 0)
            Quieten(size);
        CeltLoudness.ReadCoarse(range, _loudness, Start, End, Coded, size, isAlone);
        Span<int> changes = stackalloc int[Bands],
            caps = stackalloc int[Bands],
            boosts = stackalloc int[Bands];
        ReadChanges(range, changes, isShort, size);
        ReadOnlySpan<byte> spreads = [25, 23, 2, 0],
            trims = [126, 124, 119, 109, 87, 41, 19, 9, 4, 2, 0];
        int spread = range.BitsUsed + 4 <= total ? range.ReadChoice(spreads, 5) : 2;
        ReadOnlySpan<int> edges = CeltTables.Edges;
        for (int i = 0; i < Bands; i++)
            caps[i] =
                ((CeltTables.Caps[Bands * (2 * size + Coded - 1) + i] + 64) * Coded * ((edges[i + 1] - edges[i]) << size)) >> 2;
        int left = ReadBoosts(range, boosts, caps, total << 3, size),
            trim = range.EighthsUsed + (6 << 3) <= left ? range.ReadChoice(trims, 7) : 5,
            bits = (total << 3) - range.EighthsUsed - 1,
            forHoles = isShort && size >= 2 && bits >= (size + 2) << 3 ? 1 << 3 : 0,
            coded = _allocation.Divide(range, Start, End, Coded, size, bits - forHoles, trim, boosts, caps);
        CeltLoudness.ReadFine(range, _loudness, Start, End, Coded, _allocation.Fine);
        foreach (float[] memory in _memory)
            memory.AsSpan(length).CopyTo(memory);
        Span<float> shapes = _shapes.AsSpan(0, Coded * length);
        _bands.Read(
            range,
            _allocation,
            shapes,
            changes,
            Start,
            End,
            coded,
            Coded,
            size,
            isShort,
            spread,
            (total << 3) - forHoles,
            _channels == 1
        );
        bool fillsHoles = forHoles > 0 && range.ReadBits(1) != 0;
        CeltLoudness.ReadRest(range, _loudness, Start, End, Coded, _allocation.Fine, _allocation.IsLater);
        if (fillsHoles)
            _bands.FillHoles(shapes, _allocation.Shapes, _loudness, _before, _earlier, Start, End, Coded, size);
        if (isSilent)
            _loudness.AsSpan(0, Coded * Bands).Fill(Silence);
        if (_hasPitch)
            Fold(length);
        Synthesize(shapes, End, Coded, length, size, isShort, isSilent);
        RunCombs(comb, length);
        Remember(isShort, size);
        _bands.Seed = range.Range;
        (_lost, _hasPitch) = (0, false);
    }

    private static Comb ReadComb(OpusRangeDecoder range, int total)
    {
        ReadOnlySpan<byte> kinds = [2, 1, 0];
        int octave = (int)range.ReadNumber(6),
            period = (16 << octave) + (int)range.ReadBits(4 + octave) - 1;
        float gain = .09375f * (range.ReadBits(3) + 1);
        return new Comb(period, gain, range.BitsUsed + 2 <= total ? range.ReadChoice(kinds, 2) : 0);
    }

    // Behind a loss a frame that tells steps only would be too loud where the sound was falling.
    private void Quieten(int size)
    {
        int missing = Math.Min(10, _lost >> size);
        float safety = size switch
        {
            0 => 1.5f,
            1 => .5f,
            _ => 0,
        };
        for (int c = 0; c < 2; c++)
        {
            for (int i = c * Bands + Start; i < c * Bands + End; i++)
            {
                float last = _loudness[i],
                    before = _before[i],
                    earlier = _earlier[i];
                if (last < Math.Max(before, earlier))
                {
                    float slope = Math.Max(before - last, .5f * (earlier - last));
                    last = Math.Max(-20, last - Math.Max(0, (1 + missing) * slope));
                }
                else
                {
                    last = Math.Min(Math.Min(last, before), earlier);
                }

                _loudness[i] = last - safety;
            }
        }
    }

    private void ReadChanges(OpusRangeDecoder range, Span<int> changes, bool isShort, int size)
    {
        ReadOnlySpan<sbyte> table =
        [
            0,
            -1,
            0,
            -1,
            0,
            -1,
            0,
            -1,
            0,
            -1,
            0,
            -2,
            1,
            0,
            1,
            -1,
            0,
            -2,
            0,
            -3,
            2,
            0,
            1,
            -1,
            0,
            -2,
            0,
            -3,
            3,
            0,
            1,
            -1,
        ];
        table = table.Slice(8 * size + (isShort ? 4 : 0), 4);
        int budget = range.Length * 8,
            used = range.BitsUsed,
            rarity = isShort ? 2 : 4,
            own = 0,
            any = 0;
        bool hasSelection = size > 0 && used + rarity + 1 <= budget;
        if (hasSelection)
            budget--;
        for (int i = Start; i < End; i++)
        {
            if (used + rarity <= budget)
            {
                own ^= range.ReadBit(rarity) ? 1 : 0;
                used = range.BitsUsed;
                any |= own;
            }

            changes[i] = own;
            rarity = isShort ? 4 : 5;
        }

        int selection = hasSelection && table[any] != table[2 + any] && range.ReadBit(1) ? 2 : 0;
        for (int i = Start; i < End; i++)
            changes[i] = table[selection + changes[i]];
    }

    private int ReadBoosts(OpusRangeDecoder range, Span<int> boosts, ReadOnlySpan<int> caps, int total, int size)
    {
        int rarity = 6,
            used = range.EighthsUsed;
        for (int i = Start; i < End; i++)
        {
            int width = (Coded * (CeltTables.Edges[i + 1] - CeltTables.Edges[i])) << size,
                step = Math.Min(width << 3, Math.Max(6 << 3, width)),
                own = rarity,
                boost = 0;
            while (used + (own << 3) < total && boost < caps[i])
            {
                bool isMore = range.ReadBit(own);
                used = range.EighthsUsed;
                if (!isMore)
                    break;
                boost += step;
                total -= step;
                own = 1;
            }

            boosts[i] = boost;
            if (boost > 0)
                rarity = Math.Max(2, rarity - 1);
        }

        return total;
    }

    private void Synthesize(ReadOnlySpan<float> shapes, int end, int coded, int length, int size, bool isShort, bool isSilent)
    {
        int blocks = isShort ? 1 << size : 1,
            each = length / blocks,
            shift = isShort ? 3 : 3 - size;
        Span<float> spectrum = _spectrum.AsSpan(0, length);
        for (int c = 0; c < _channels; c++)
        {
            if (c < coded)
                Scale(shapes.Slice(c * length, length), spectrum, _loudness.AsSpan(c * Bands), end, size, isSilent);
            if (coded > _channels)
            {
                Span<float> second = _second.AsSpan(0, length);
                Scale(shapes[length..], second, _loudness.AsSpan(Bands), end, size, isSilent);
                for (int i = 0; i < length; i++)
                    spectrum[i] = .5f * spectrum[i] + .5f * second[i];
            }

            for (int i = 0; i < blocks; i++)
                CeltTransform.Run(spectrum[i..], blocks, shift, _memory[c].AsSpan(MemoryLength - length + each * i));
        }
    }

    private void Scale(
        ReadOnlySpan<float> shapes,
        Span<float> spectrum,
        ReadOnlySpan<float> loudness,
        int end,
        int size,
        bool isSilent
    )
    {
        spectrum.Clear();
        if (isSilent)
            return;
        ReadOnlySpan<int> edges = CeltTables.Edges;
        for (int i = Start; i < end; i++)
        {
            float gain = CeltMath.PowerOfTwo(Math.Min(32, loudness[i] + CeltTables.Means[i]));
            for (int k = edges[i] << size; k < edges[i + 1] << size; k++)
                spectrum[k] = shapes[k] * gain;
        }
    }

    private void RunCombs(Comb comb, int length)
    {
        for (int c = 0; c < _channels; c++)
        {
            Span<float> memory = _memory[c];
            Run(memory, MemoryLength - length, memory.Slice(MemoryLength - length, Overlap), _combBefore, _comb, true);
            if (length > Overlap)
                Run(
                    memory,
                    MemoryLength - length + Overlap,
                    memory.Slice(MemoryLength - length + Overlap, length - Overlap),
                    _comb,
                    comb,
                    true
                );
        }

        _combBefore = length > Overlap ? comb : _comb;
        _comb = comb;
    }

    // Makes the pitch stronger; the filter before fades into the next.
    private static void Run(ReadOnlySpan<float> samples, int start, Span<float> target, Comb before, Comb next, bool isSmooth)
    {
        ReadOnlySpan<float> taps =
        [
            0.3066406250f,
            0.2170410156f,
            0.1296386719f,
            0.4638671875f,
            0.2680664062f,
            0,
            0.7998046875f,
            0.1000976562f,
            0,
        ];
        ReadOnlySpan<float> window = CeltTables.Window;
        if (before.Gain == 0 && next.Gain == 0)
        {
            samples.Slice(start, target.Length).CopyTo(target);
            return;
        }

        int first = Math.Max(before.Period, LeastPeriod),
            second = Math.Max(next.Period, LeastPeriod),
            i = 0;
        ReadOnlySpan<float> firstTaps = taps.Slice(3 * before.Kind, 3),
            secondTaps = taps.Slice(3 * next.Kind, 3);
        float a = before.Gain * firstTaps[0],
            b = before.Gain * firstTaps[1],
            c = before.Gain * firstTaps[2],
            d = next.Gain * secondTaps[0],
            e = next.Gain * secondTaps[1],
            f = next.Gain * secondTaps[2];
        if (isSmooth && !(before.Gain == next.Gain && first == second && before.Kind == next.Kind))
        {
            for (; i < Overlap; i++)
            {
                float share = window[i] * window[i];
                int one = start + i - first,
                    other = start + i - second;
                target[i] =
                    samples[start + i]
                    + (1 - share) * a * samples[one]
                    + (1 - share) * b * (samples[one + 1] + samples[one - 1])
                    + (1 - share) * c * (samples[one + 2] + samples[one - 2])
                    + share * d * samples[other]
                    + share * e * (samples[other + 1] + samples[other - 1])
                    + share * f * (samples[other + 2] + samples[other - 2]);
            }
        }

        if (next.Gain == 0)
        {
            samples[(start + i)..(start + target.Length)].CopyTo(target[i..]);
            return;
        }

        for (; i < target.Length; i++)
        {
            int other = start + i - second;
            target[i] =
                samples[start + i]
                + d * samples[other]
                + e * (samples[other + 1] + samples[other - 1])
                + f * (samples[other + 2] + samples[other - 2]);
        }
    }

    private void Remember(bool isShort, int size)
    {
        if (Coded == 1)
            _loudness.AsSpan(0, Bands).CopyTo(_loudness.AsSpan(Bands));
        if (isShort)
        {
            for (int i = 0; i < _before.Length; i++)
                _before[i] = Math.Min(_before[i], _loudness[i]);
        }
        else
        {
            _before.CopyTo(_earlier, 0);
            _loudness.CopyTo(_before, 0);
        }

        float rise = Math.Min(160, _lost + (1 << size)) * .001f;
        for (int i = 0; i < _background.Length; i++)
            _background[i] = Math.Min(_background[i] + rise, _loudness[i]);
        for (int i = 0; i < 2 * Bands; i++)
        {
            if (i % Bands >= Start && i % Bands < End)
                continue;
            _loudness[i] = 0;
            _before[i] = _earlier[i] = Silence;
        }
    }

    // Makes the end of a frame that was made up fit the way a transform is joined.
    private void Fold(int length)
    {
        ReadOnlySpan<float> window = CeltTables.Window;
        Span<float> filtered = stackalloc float[Overlap];
        int start = MemoryLength - length;
        foreach (float[] memory in _memory)
        {
            Run(memory, start, filtered, _combBefore with { Gain = -_combBefore.Gain }, _comb with { Gain = -_comb.Gain }, false);
            for (int i = 0; i < Overlap / 2; i++)
                memory[start + i] = window[i] * filtered[Overlap - 1 - i] + window[Overlap - i - 1] * filtered[i];
        }
    }

    private void Conceal(int length, int size)
    {
        if (_lost >= 40 || Start != 0 || _onlyNoise)
            AddNoise(length, size);
        else
            Repeat(length);
        _lost = Math.Min(10_000, _lost + (1 << size));
    }

    private void AddNoise(int length, int size)
    {
        foreach (float[] memory in _memory)
            memory.AsSpan(length).CopyTo(memory);
        if (_hasPitch)
            Fold(length);
        float fall = _lost == 0 ? 1.5f : .5f;
        ReadOnlySpan<int> edges = CeltTables.Edges;
        uint seed = _bands.Seed;
        for (int c = 0; c < _channels; c++)
        {
            for (int i = c * Bands + Start; i < c * Bands + End; i++)
                _loudness[i] = Math.Max(_background[i], _loudness[i] - fall);
        }

        for (int c = 0; c < _channels; c++)
        {
            for (int i = Start; i < End; i++)
            {
                Span<float> own = _shapes.AsSpan(c * length + (edges[i] << size), (edges[i + 1] - edges[i]) << size);
                foreach (ref float sample in own)
                {
                    seed = CeltMath.NextRandom(seed);
                    sample = (int)seed >> 20;
                }

                CeltMath.Normalize(own, 1);
            }
        }

        _bands.Seed = seed;
        Synthesize(_shapes.AsSpan(0, _channels * length), End, _channels, length, size, false, false);
        (_hasPitch, _onlyNoise) = (false, true);
    }

    // Goes on with the last period of the pitch.
    private void Repeat(int length)
    {
        float fade = .8f;
        if (_lost == 0)
        {
            _pitch = CeltPitch.Find(_memory[0].AsSpan(0, MemoryLength), _channels == 2 ? _memory[1].AsSpan(0, MemoryLength) : []);
            fade = 1;
        }

        Span<float> similar = stackalloc float[Order + 1];
        int kept = Math.Min(2 * _pitch, MostPeriod);
        for (int c = 0; c < _channels; c++)
        {
            Span<float> memory = _memory[c],
                filter = _filters[c],
                excitation = _excitation.AsSpan(Order);
            memory.Slice(MemoryLength - MostPeriod - Order, MostPeriod + Order).CopyTo(_excitation);
            if (_lost == 0)
            {
                CeltPitch.Compare(excitation, similar, CeltTables.Window);
                similar[0] *= 1.0001f;
                for (int i = 1; i <= Order; i++)
                    similar[i] -= similar[i] * (0.008f * 0.008f) * i * i;
                CeltPitch.MakeFilter(similar, filter);
            }

            Span<float> left = _left.AsSpan(0, kept);
            CeltPitch.Remove(_excitation.AsSpan(MostPeriod - kept), filter, left);
            left.CopyTo(excitation[(MostPeriod - kept)..]);
            Extend(memory, excitation, filter, length, kept / 2, fade);
        }

        _hasPitch = true;
    }

    private void Extend(
        Span<float> memory,
        ReadOnlySpan<float> excitation,
        ReadOnlySpan<float> filter,
        int length,
        int half,
        float fade
    )
    {
        float late = 1,
            early = 1,
            before = 0,
            after = 0;
        for (int i = 0; i < half; i++)
        {
            float sample = excitation[MostPeriod - half + i];
            late += sample * sample;
            sample = excitation[MostPeriod - 2 * half + i];
            early += sample * sample;
        }

        late = Math.Min(late, early);
        float decay = CeltMath.SquareRoot(late / early),
            gain = fade * decay;
        memory[length..MemoryLength].CopyTo(memory);
        int count = length + Overlap,
            start = MemoryLength - length;
        Span<float> own = memory.Slice(start, count);
        for (int i = 0, k = 0; i < count; i++, k++)
        {
            if (k >= _pitch)
            {
                k -= _pitch;
                gain *= decay;
            }

            own[i] = gain * excitation[MostPeriod - _pitch + k];
            float sample = memory[start - _pitch + k];
            before += sample * sample;
        }

        CeltPitch.Add(memory.Slice(start - Order, count + Order), filter);
        foreach (float sample in own)
            after += sample * sample;
        // A filter that rings is worse than a hole.
        if (!(before > .2f * after))
        {
            own.Clear();
        }
        else if (before < after)
        {
            float ratio = CeltMath.SquareRoot((before + 1) / (after + 1));
            for (int i = 0; i < Overlap; i++)
                own[i] = (1 - CeltTables.Window[i] * (1 - ratio)) * own[i];
            foreach (ref float sample in own[Overlap..])
                sample = ratio * sample;
        }
    }

    /// <summary>A filter that makes a pitch stronger.</summary>
    private readonly record struct Comb(int Period, float Gain, int Kind);
}
