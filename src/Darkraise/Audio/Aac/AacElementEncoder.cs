using Darkraise.Audio.Encoders;
using Darkraise.Audio.Flac;

namespace Darkraise.Audio.Aac;

/// <summary>Encodes one channel, or two that belong together.</summary>
internal sealed class AacElementEncoder
{
    private const int ShortLength = SoundFrames.ShortLength;

    // What makes the transform the inverse of the decoder's.
    private const float Scale = 65536;

    private readonly AacSlot _slot;
    private readonly int _end;
    private readonly AacWindowPlan _plan;
    private readonly AacBandPlanner[] _channels;
    private readonly BandHearing[] _hearing;
    private readonly SoundFrames _frames;
    private readonly bool[] _isMixed = new bool[8 * 15];

    /// <param name="slot">Its channels.</param>
    /// <param name="rateIndex">The rate of the sound.</param>
    /// <param name="end">Where the frequencies end that are encoded, of 1,024.</param>
    internal AacElementEncoder(AacSlot slot, int rateIndex, int end)
    {
        (_slot, _end) = (slot, end);
        int count = slot.Second < 0 ? 1 : 2;
        _plan = new AacWindowPlan(rateIndex);
        _channels = [.. Enumerable.Range(0, count).Select(_ => new AacBandPlanner(_plan))];
        _hearing =
        [
            .. Enumerable
                .Range(0, count)
                .Select(_ => new BandHearing(
                    AacTables.LongBands[rateIndex],
                    AacTables.ShortBands[rateIndex],
                    AacTables.Rates[rateIndex]
                )),
        ];
        // The low tones have only long windows.
        _frames = new SoundFrames(
            count == 1 ? [slot.First] : [slot.First, slot.Second],
            AacFilterBank.LongSine,
            AacFilterBank.ShortSine,
            slot.Part == AacPart.Low
        );
    }

    internal int Channels => _channels.Length;

    /// <summary>Takes the block behind the next one, and works out the spectrum of the frame that ends where the next one does.</summary>
    /// <param name="samples">The interleaved block.</param>
    /// <param name="channels">How many channels it has.</param>
    internal void Begin(ReadOnlySpan<float> samples, int channels)
    {
        _frames.Advance(samples, channels);
        _plan.Set((int)_frames.Windows, _end);
        for (int c = 0; c < _channels.Length; c++)
            _frames.Transform(c, _channels[c].Spectrum, Scale, Scale);
        if (_plan.IsShort)
        {
            Span<float> loudness = stackalloc float[SoundFrames.ShortCount];
            loudness.Clear();
            for (int i = 0; i < loudness.Length; i++)
            {
                foreach (AacBandPlanner channel in _channels)
                    loudness[i] += BandHearing.Energy(channel.Spectrum.AsSpan(i * ShortLength + 8, ShortLength - 8));
            }

            _plan.Group(loudness);
        }

        for (int c = 0; c < _channels.Length; c++)
            _hearing[c].Run(_channels[c].Spectrum, _plan.IsShort, _plan.BandCount, _channels[c].Weights);
        if (_channels.Length == 2)
            Mix();
        foreach (AacBandPlanner channel in _channels)
            channel.Begin();
    }

    // Where the middle and the side of two channels take fewer bits, they are told instead.
    private void Mix()
    {
        (AacBandPlanner left, AacBandPlanner right) = (_channels[0], _channels[1]);
        int part = 0,
            start = 0;
        for (int group = 0; group < _plan.GroupCount; group++)
        {
            int end = start + _plan.Groups[group];
            for (int band = 0; band < _plan.BandCount; band++, part++)
            {
                (int from, int to) = (_plan.Bands[band], _plan.Bands[band + 1]);
                double apart = 0,
                    mixed = 0;
                for (int window = start; window < end; window++)
                {
                    ReadOnlySpan<float> first = left.Spectrum.AsSpan(window * ShortLength + from, to - from),
                        second = right.Spectrum.AsSpan(window * ShortLength + from, to - from);
                    float middle = 0,
                        side = 0;
                    for (int i = 0; i < first.Length; i++)
                    {
                        float sum = (first[i] + second[i]) / 2,
                            difference = (first[i] - second[i]) / 2;
                        middle += sum * sum;
                        side += difference * difference;
                    }

                    float leftWeight = left.Weights[window * 64 + band],
                        rightWeight = right.Weights[window * 64 + band];
                    apart +=
                        Math.Log2(1 + BandHearing.Energy(first) * leftWeight)
                        + Math.Log2(1 + BandHearing.Energy(second) * rightWeight);
                    mixed +=
                        Math.Log2(1 + middle * (leftWeight + rightWeight)) + Math.Log2(1 + side * (leftWeight + rightWeight));
                }

                _isMixed[part] = mixed < apart;
                if (!_isMixed[part])
                    continue;
                for (int window = start; window < end; window++)
                {
                    // Noise in either is heard in both channels.
                    int place = window * 64 + band;
                    left.Weights[place] = right.Weights[place] = left.Weights[place] + right.Weights[place];
                    Span<float> first = left.Spectrum.AsSpan(window * ShortLength + from, to - from),
                        second = right.Spectrum.AsSpan(window * ShortLength + from, to - from);
                    for (int i = 0; i < first.Length; i++)
                        (first[i], second[i]) = ((first[i] + second[i]) / 2, (first[i] - second[i]) / 2);
                }
            }

            start = end;
        }
    }

    /// <summary>Chooses the scale factors of all channels.</summary>
    /// <param name="price">How much noise a bit has to take away.</param>
    /// <returns>About how many bits they take.</returns>
    internal int Plan(float price)
    {
        const int Rest = 40;
        int bits = 0;
        foreach (AacBandPlanner channel in _channels)
            bits += channel.Plan(price) + Rest;
        return bits;
    }

    /// <summary>Writes the frame as it was planned last.</summary>
    internal void Write(FlacBitWriter bits)
    {
        int bands = 0;
        foreach (AacBandPlanner channel in _channels)
            bands = Math.Max(bands, channel.Settle());
        bits.Write((uint)_slot.Part, 3);
        bits.Write((uint)_slot.Tag, 4);
        if (_channels.Length == 1)
        {
            bits.Write((uint)_channels[0].Gain, 8);
            WriteWindows(bits, bands);
            _channels[0].Write(bits, bands);
            return;
        }

        bits.Write(1, 1);
        WriteWindows(bits, bands);
        WriteMixed(bits, bands);
        foreach (AacBandPlanner channel in _channels)
        {
            bits.Write((uint)channel.Gain, 8);
            channel.Write(bits, bands);
        }
    }

    private void WriteWindows(FlacBitWriter bits, int bands)
    {
        // The windows are sines.
        bits.Write((uint)_plan.Sequence << 1, 4);
        if (!_plan.IsShort)
        {
            bits.Write((uint)bands << 1, 7);
            return;
        }

        bits.Write((uint)bands, 4);
        for (int group = 0; group < _plan.GroupCount; group++)
        {
            for (int i = group == 0 ? 1 : 0; i < _plan.Groups[group]; i++)
                bits.Write(i > 0 ? 1u : 0, 1);
        }
    }

    private void WriteMixed(FlacBitWriter bits, int bands)
    {
        int count = 0;
        for (int i = 0; i < _plan.PartCount; i++)
            count += i % _plan.BandCount < bands && _isMixed[i] ? 1 : 0;
        bool isAll = count == bands * _plan.GroupCount;
        bits.Write(
            count == 0 ? 0u
                : isAll ? 2u
                : 1u,
            2
        );
        for (int i = 0; i < _plan.PartCount && count > 0 && !isAll; i++)
        {
            if (i % _plan.BandCount < bands)
                bits.Write(_isMixed[i] ? 1u : 0, 1);
        }
    }
}
