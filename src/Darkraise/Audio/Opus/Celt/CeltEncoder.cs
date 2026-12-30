namespace Darkraise.Audio.Opus.Celt;

/// <summary>Encodes frames of 960 samples with the part of Opus that was made for music, with the arithmetic of libopus.</summary>
internal sealed class CeltEncoder
{
    /// <summary>How many samples later than given the sound comes back.</summary>
    internal const int Delay = CeltTransform.Overlap;
    internal const int Length = 960;
    internal const int MostBytes = 1275;

    private const int Bands = CeltBands.Count;
    private const int Overlap = CeltTransform.Overlap;
    private const int Size = 3;
    private const int Blocks = 1 << Size;
    private const int History = CeltPitch.MostPeriod;
    private const float Silence = -28;

    private readonly int _channels;
    private readonly int _end;
    private readonly int _rate;
    private readonly OpusRangeEncoder _range = new(MostBytes);
    private readonly CeltAllocation _allocation = new();
    private readonly CeltLoudnessWriter _writer = new(MostBytes);
    private readonly CeltBandWriter _bands = new();

    // For each channel 120 samples of the frame before and those of this one.
    private readonly float[] _samples;
    private readonly float[] _spectrum;
    private readonly float[] _shapes;
    private readonly float[][] _history;
    private readonly float[] _tails;
    private readonly float[] _emphasis = new float[2];
    private readonly float[] _energies = new float[2 * Bands];
    private readonly float[] _wanted = new float[2 * Bands];
    private readonly float[] _wantedWhole = new float[2 * Bands];
    private readonly float[] _loudness = new float[2 * Bands];
    private readonly float[] _errors = new float[2 * Bands];
    private float _loudest;
    private float _average;
    private float _saving;
    private CeltComb _comb;
    private int _spread = 2;
    private int _tone = 256;
    private int _highTone;
    private int _kind;
    private int _joint;
    private int _coded;
    private int _suddenBefore;

    /// <summary>Makes an encoder.</summary>
    /// <param name="channels">1 or 2.</param>
    /// <param name="rate">How many bits a second it is to use on average.</param>
    /// <param name="end">The band behind the last.</param>
    internal CeltEncoder(int channels, int rate, int end)
    {
        (_channels, _rate, _end) = (channels, rate, end);
        _samples = new float[channels * (Length + Overlap)];
        _spectrum = new float[channels * Length];
        _shapes = new float[channels * Length];
        _tails = new float[channels * Overlap];
        _history = new float[channels][];
        for (int c = 0; c < channels; c++)
            _history[c] = new float[History + Length];
    }

    /// <summary>The state of the range encoder behind the last frame, which a decoder comes to as well.</summary>
    internal uint FinalRange => _range.Range;

    /// <summary>Encodes a frame.</summary>
    /// <param name="samples">960 samples for each channel, one of each after the other.</param>
    /// <returns>The frame, until the next one is encoded.</returns>
    internal ReadOnlySpan<byte> Encode(ReadOnlySpan<float> samples)
    {
        // Of 48,000 samples a second, in eighths of a bit.
        const int PerSecond = 48_000 / 8;
        int frameBits = (_rate * Length + PerSecond / 2) / PerSecond,
            bytes = frameBits >> 6,
            total = MostBytes * 8;
        _range.Begin();
        bool isSilent = IsSilent(samples);
        _range.WriteBit(isSilent, 15);
        if (isSilent)
        {
            _range.Shorten(2);
            (bytes, total) = (2, 16);
            _range.Skip(total - _range.BitsUsed);
        }

        for (int c = 0; c < _channels; c++)
            Emphasize(samples[c..], _samples.AsSpan(c * (Length + Overlap) + Overlap, Length), ref _emphasis[c]);
        bool isOtherPitch = Filter(total, isSilent),
            isSudden = CeltAnalysis.IsSudden(_samples, _channels, out float strength, out int channel),
            canBeShort = _range.BitsUsed + 3 <= total;
        isSudden &= canBeShort;
        if (isSudden)
        {
            Transform(false);
            Measure(_wantedWhole);
            Raise(_wantedWhole);
        }

        Transform(isSudden);
        Measure(_wanted);
        float change = FollowLoudness(isSudden);
        if (!isSudden)
        {
            _wanted.CopyTo(_wantedWhole, 0);
            if (canBeShort && CeltAnalysis.IsRising(_wanted, _loudness, _end, _channels))
            {
                isSudden = true;
                Transform(true);
                Measure(_wanted);
                Raise(_wantedWhole);
                strength = .2f;
            }
        }

        if (canBeShort)
            _range.WriteBit(isSudden, 3);
        Normalize();
        Span<int> boosts = stackalloc int[Bands],
            importance = stackalloc int[Bands],
            weights = stackalloc int[Bands],
            changes = stackalloc int[Bands],
            caps = stackalloc int[Bands];
        int boosted = CeltAnalysis.FindBoosts(
                _wanted,
                _wantedWhole,
                _end,
                _channels,
                bytes,
                boosts,
                importance,
                weights,
                out float depth
            ),
            selection = 0;
        if (bytes >= 15 * _channels)
        {
            int cost = Math.Max(80, 20_480 / bytes + 2);
            selection = CeltAnalysis.ChooseChanges(
                _shapes.AsSpan(channel * Length, Length),
                isSudden,
                strength,
                cost,
                importance,
                changes[.._end]
            );
        }
        else
        {
            changes.Fill(isSudden ? 1 : 0);
        }

        // What the frame before was off by makes this one look as if it had changed.
        for (int c = 0; c < _channels; c++)
        {
            for (int i = c * Bands; i < c * Bands + _end; i++)
            {
                if (Math.Abs(_wanted[i] - _loudness[i]) < 2)
                    _wanted[i] -= _errors[i] * .25f;
            }
        }

        _writer.WriteCoarse(_range, _wanted, _loudness, _end, _channels, total);
        WriteChanges(changes, isSudden, selection, total);
        ReadOnlySpan<byte> spreads = [25, 23, 2, 0],
            trims = [126, 124, 119, 109, 87, 41, 19, 9, 4, 2, 0];
        if (_range.BitsUsed + 4 <= total)
        {
            _spread = isSudden ? 2 : FindSpread(_comb.Gain > 0, weights);
            _range.WriteChoice(_spread, spreads, 5);
        }

        ReadOnlySpan<int> edges = CeltTables.Edges;
        for (int i = 0; i < Bands; i++)
            caps[i] =
                ((CeltTables.Caps[Bands * (2 * Size + _channels - 1) + i] + 64) * _channels * ((edges[i + 1] - edges[i]) << Size))
                >> 2;
        int boostBits = WriteBoosts(boosts, caps, total << 3),
            used = _range.EighthsUsed,
            rate = Math.Min(MostBytes * 400, _rate),
            trim = 5;
        bool isDual = _channels == 2 && CeltAnalysis.IsDual(_shapes);
        if (_channels == 2)
            _joint = Math.Min(_end, CeltAnalysis.FindJoint(rate, _joint));
        if (used + (6 << 3) <= (total << 3) - boostBits)
        {
            trim = CeltAnalysis.FindTrim(_shapes, _wanted, _end, _channels, strength, _joint, rate, ref _saving);
            _range.WriteChoice(trim, trims, 7);
            used = _range.EighthsUsed;
        }

        int least = ((used + boostBits + 63) >> 6) + 2,
            target = FindTarget(frameBits - ((40 * _channels + 20) << 3), rate, boosted, strength, isOtherPitch, depth, change);
        bytes = isSilent ? 2 : Math.Min(MostBytes, Math.Max(least, (target + used + 32) >> 6));
        _range.Shorten(bytes);
        WriteBands(bytes, boosts, caps, changes, trim, isDual, isSudden);
        Remember(isSudden, isSudden || !canBeShort, isSilent);
        _range.Finish();
        if (_range.IsOverfull)
            throw new InvalidOperationException("The frame of Opus has no room for what was to be in it.");
        return _range.Data;
    }

    private bool IsSilent(ReadOnlySpan<float> samples)
    {
        const float Least = 1f / (1 << 24);
        int late = _channels * (Length - Overlap);
        float loudest = Math.Max(_loudest, LoudestOf(samples[..late]));
        _loudest = LoudestOf(samples[late..]);
        return Math.Max(loudest, _loudest) <= Least;
    }

    private static float LoudestOf(ReadOnlySpan<float> samples)
    {
        float loudest = 0;
        foreach (float sample in samples)
            loudest = Math.Max(loudest, Math.Abs(sample));
        return loudest;
    }

    // Makes high tones stronger, which the decoder takes back.
    private void Emphasize(ReadOnlySpan<float> samples, Span<float> target, ref float memory)
    {
        for (int i = 0; i < target.Length; i++)
        {
            float value = samples[i * _channels] * 32_768;
            target[i] = value - memory;
            memory = 0.85000610f * value;
        }
    }

    // Takes the pitch out of the frame, which the decoder puts back, and writes it.
    private bool Filter(int total, bool isSilent)
    {
        for (int c = 0; c < _channels; c++)
            _samples.AsSpan(c * (Length + Overlap) + Overlap, Length).CopyTo(_history[c].AsSpan(History));
        CeltComb before = _comb with { Period = Math.Max(_comb.Period, CeltPitch.LeastPeriod) },
            next = isSilent ? new CeltComb(CeltPitch.LeastPeriod, 0, _kind) : FindPitch();
        for (int c = 0; c < _channels; c++)
        {
            Span<float> own = _samples.AsSpan(c * (Length + Overlap), Length + Overlap);
            _tails.AsSpan(c * Overlap, Overlap).CopyTo(own);
            CeltComb.Run(
                _history[c],
                History,
                own[Overlap..],
                before with
                {
                    Gain = -before.Gain,
                },
                next with
                {
                    Gain = -next.Gain,
                },
                true
            );
            own[Length..].CopyTo(_tails.AsSpan(c * Overlap));
            _history[c].AsSpan(Length).CopyTo(_history[c]);
        }

        bool isOther =
            (next.Gain > .4f || before.Gain > .4f) && (next.Period > 1.26 * before.Period || next.Period < .79 * before.Period);
        WriteComb(next, total);
        _comb = next;
        return isOther;
    }

    private CeltComb FindPitch()
    {
        (int period, float gain) = CeltPitch.FindPeriod(_history[0], _channels == 2 ? _history[1] : [], _comb.Period, _comb.Gain);
        period = Math.Min(period, History - 2);
        gain = .7f * gain;
        float least = .2f;
        if (Math.Abs(period - _comb.Period) * 10 > period)
            least += .2f;
        if (_comb.Gain > .4f)
            least -= .1f;
        if (_comb.Gain > .55f)
            least -= .1f;
        if (gain < Math.Max(least, .2f))
            return new CeltComb(period, 0, _kind);
        if (Math.Abs(gain - _comb.Gain) < .1f)
            gain = _comb.Gain;
        int step = Math.Clamp((int)MathF.Floor(.5f + gain * 32 / 3) - 1, 0, 7);
        return new CeltComb(period, .09375f * (step + 1), _kind);
    }

    private void WriteComb(CeltComb comb, int total)
    {
        ReadOnlySpan<byte> kinds = [2, 1, 0];
        if (comb.Gain == 0)
        {
            if (_range.BitsUsed + 16 <= total)
                _range.WriteBit(false, 1);
            return;
        }

        int period = comb.Period + 1,
            octave = int.Log2(period) - 4;
        _range.WriteBit(true, 1);
        _range.WriteNumber((uint)octave, 6);
        _range.WriteBits((uint)(period - (16 << octave)), 4 + octave);
        _range.WriteBits((uint)MathF.Round(comb.Gain / .09375f) - 1, 3);
        _range.WriteChoice(comb.Kind, kinds, 2);
    }

    private void Transform(bool isShort)
    {
        int blocks = isShort ? Blocks : 1,
            each = Length / blocks;
        for (int c = 0; c < _channels; c++)
        {
            ReadOnlySpan<float> own = _samples.AsSpan(c * (Length + Overlap), Length + Overlap);
            for (int i = 0; i < blocks; i++)
                CeltTransform.RunForward(own[(i * each)..], isShort ? Size : 0, _spectrum.AsSpan(c * Length + i), blocks);
        }
    }

    // Finds the energies of the bands and how loud they are.
    private void Measure(Span<float> loudness)
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        for (int c = 0; c < _channels; c++)
        {
            for (int i = 0; i < _end; i++)
            {
                ReadOnlySpan<float> own = _spectrum.AsSpan(c * Length + (edges[i] << Size), (edges[i + 1] - edges[i]) << Size);
                float energy = CeltMath.SquareRoot(1e-27f + CeltMath.Sum(own, own));
                _energies[c * Bands + i] = energy;
                loudness[c * Bands + i] = CeltMath.Logarithm(energy) - CeltTables.Means[i];
            }
        }
    }

    // A whole block spreads over eight short ones.
    private void Raise(Span<float> loudness)
    {
        for (int c = 0; c < _channels; c++)
        {
            for (int i = c * Bands; i < c * Bands + _end; i++)
                loudness[i] += .5f * Size;
        }
    }

    // How much louder the frame is than those before.
    private float FollowLoudness(bool isShort)
    {
        float line = -10,
            sum = 0,
            offset = isShort ? .5f * Size : 0;
        for (int i = 0; i < _end; i++)
        {
            line = Math.Max(line - 1, _wanted[i] - offset);
            if (_channels == 2)
                line = Math.Max(line, _wanted[Bands + i] - offset);
            sum += line;
        }

        sum /= _end;
        float change = Math.Min(3, Math.Max(-1.5f, sum - _average));
        _average += .02f * change;
        return change;
    }

    private void Normalize()
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        for (int c = 0; c < _channels; c++)
        {
            for (int i = 0; i < _end; i++)
            {
                float scale = 1 / (1e-27f + _energies[c * Bands + i]);
                for (int k = c * Length + (edges[i] << Size); k < c * Length + (edges[i + 1] << Size); k++)
                    _shapes[k] = _spectrum[k] * scale;
            }
        }
    }

    private void WriteChanges(Span<int> changes, bool isShort, int selection, int total)
    {
        ReadOnlySpan<sbyte> table = CeltAnalysis.Changes[(isShort ? 4 : 0)..];
        int used = _range.BitsUsed,
            rarity = isShort ? 2 : 4,
            own = 0,
            any = 0;
        bool hasSelection = used + rarity + 1 <= total;
        if (hasSelection)
            total--;
        for (int i = 0; i < _end; i++)
        {
            if (used + rarity <= total)
            {
                _range.WriteBit(changes[i] != own, rarity);
                used = _range.BitsUsed;
                own = changes[i];
                any |= own;
            }

            changes[i] = own;
            rarity = isShort ? 4 : 5;
        }

        if (hasSelection && table[any] != table[2 + any])
            _range.WriteBit(selection != 0, 1);
        else
            selection = 0;
        for (int i = 0; i < _end; i++)
            changes[i] = table[2 * selection + changes[i]];
    }

    // Tells whether the bands have few big numbers, as tones do, or many small ones.
    private int FindSpread(bool isFiltered, ReadOnlySpan<int> weights)
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        if ((edges[_end] - edges[_end - 1]) << Size <= 8)
            return 0;
        int sum = 0,
            all = 0,
            high = 0;
        for (int c = 0; c < _channels; c++)
        {
            for (int i = 0; i < _end; i++)
            {
                ReadOnlySpan<float> own = _shapes.AsSpan(c * Length + (edges[i] << Size), (edges[i + 1] - edges[i]) << Size);
                if (own.Length <= 8)
                    continue;
                int small = 0,
                    smaller = 0,
                    smallest = 0;
                foreach (float value in own)
                {
                    float square = value * value * own.Length;
                    small += square < .25f ? 1 : 0;
                    smaller += square < .0625f ? 1 : 0;
                    smallest += square < .015625f ? 1 : 0;
                }

                if (i > Bands - 4)
                    high += 32 * (smaller + small) / own.Length;
                sum +=
                    (
                        (2 * smallest >= own.Length ? 1 : 0)
                        + (2 * smaller >= own.Length ? 1 : 0)
                        + (2 * small >= own.Length ? 1 : 0)
                    ) * weights[i];
                all += weights[i];
            }
        }

        if (isFiltered)
        {
            if (high != 0)
                high /= _channels * (4 - Bands + _end);
            _highTone = (_highTone + high) >> 1;
            high = _highTone + (_kind - 1) * 4;
            _kind =
                high > 22 ? 2
                : high > 18 ? 1
                : 0;
        }

        _tone = ((sum << 8) / all + _tone) >> 1;
        sum = (3 * _tone + (((3 - _spread) << 7) + 64) + 2) >> 2;
        return sum switch
        {
            < 80 => 3,
            < 256 => 2,
            < 384 => 1,
            _ => 0,
        };
    }

    // Writes how many steps more single bands get, and makes bits of them.
    private int WriteBoosts(Span<int> boosts, ReadOnlySpan<int> caps, int total)
    {
        int rarity = 6,
            sum = 0;
        for (int i = 0; i < _end; i++)
        {
            int width = (_channels * (CeltTables.Edges[i + 1] - CeltTables.Edges[i])) << Size,
                step = Math.Min(width << 3, Math.Max(6 << 3, width)),
                own = rarity,
                boost = 0,
                count = 0;
            for (; _range.EighthsUsed + (own << 3) < total - sum && boost < caps[i]; count++)
            {
                bool isMore = count < boosts[i];
                _range.WriteBit(isMore, own);
                if (!isMore)
                    break;
                boost += step;
                sum += step;
                own = 1;
            }

            if (count > 0)
                rarity = Math.Max(2, rarity - 1);
            boosts[i] = boost;
        }

        return sum;
    }

    // How many eighths of a bit the frame is to have besides what is written already.
    private int FindTarget(int basis, int rate, int boosted, float strength, bool isOtherPitch, float depth, float change)
    {
        ReadOnlySpan<int> edges = CeltTables.Edges;
        int coded = _coded != 0 ? _coded : Bands,
            count = edges[coded] << Size,
            target = basis;
        if (_channels == 2)
        {
            int joint = Math.Min(_joint, coded),
                free = (edges[joint] << Size) - joint;
            count += edges[joint] << Size;
            float most = .8f * free / count;
            target -= (int)Math.Min(most * target, (Math.Min(_saving, 1) - .1f) * (free << 3));
        }

        target += boosted - (19 << Size);
        target += (int)((strength - .044f) * target);
        int deepest = (int)((_channels * (edges[Bands - 2] << Size) << 3) * depth);
        target = Math.Min(target, Math.Max(deepest, target >> 2));
        if (strength < .2f)
        {
            float amount = .0000031f * Math.Max(0, Math.Min(32_000, 96_000 - rate));
            target += (int)(change * amount * target);
        }

        return Math.Min(2 * basis, target);
    }

    private void WriteBands(
        int bytes,
        ReadOnlySpan<int> boosts,
        ReadOnlySpan<int> caps,
        ReadOnlySpan<int> changes,
        int trim,
        bool isDual,
        bool isShort
    )
    {
        int bits = (bytes * 8 << 3) - _range.EighthsUsed - 1,
            forHoles = isShort && bits >= (Size + 2) << 3 ? 1 << 3 : 0,
            coded = _allocation.Divide(
                _range,
                _joint,
                isDual,
                _coded,
                0,
                _end,
                _channels,
                Size,
                bits - forHoles,
                trim,
                boosts,
                caps
            );
        if (_channels == 2)
            _joint = _allocation.Joint;
        _coded = _coded != 0 ? Math.Clamp(coded, _coded - 1, _coded + 1) : coded;
        _writer.WriteFine(_range, _loudness, _end, _channels, _allocation.Fine);
        _bands.Write(
            _range,
            _allocation,
            _shapes,
            _energies,
            changes,
            _end,
            coded,
            _channels,
            Size,
            isShort,
            _spread,
            (bytes * 8 << 3) - forHoles
        );
        if (forHoles > 0)
            _range.WriteBits(_suddenBefore < 2 ? 1u : 0, 1);
        _writer.WriteRest(_range, _loudness, _end, _channels, _allocation.Fine, _allocation.IsLater, bytes * 8 - _range.BitsUsed);
    }

    private void Remember(bool isShort, bool isSudden, bool isSilent)
    {
        for (int c = 0; c < _channels; c++)
        {
            for (int i = 0; i < Bands; i++)
            {
                int at = c * Bands + i;
                _errors[at] = i < _end ? Math.Max(-.5f, Math.Min(.5f, _writer.Error[at])) : 0;
                if (isSilent)
                    _loudness[at] = Silence;
                if (i >= _end)
                    _loudness[at] = 0;
            }
        }

        _suddenBefore = isSudden ? _suddenBefore + 1 : 0;
    }
}
