using Darkraise.Audio.Opus.Celt;
using Darkraise.Audio.Opus.Silk;

namespace Darkraise.Audio.Opus;

/// <summary>Decodes the packets of one stream of Opus, of one channel or two, to 48 kHz.</summary>
internal sealed class OpusStream
{
    // Milliseconds times 48: 2.5, 5, 10 and 20.
    private const int Eighth = 120;
    private const int Quarter = 240;
    private const int Half = 480;
    private const int Whole = 960;
    private const int HybridStart = 17;

    private readonly int _channels;
    private readonly SilkDecoder _silk;
    private readonly CeltDecoder _celt;
    private readonly OpusRangeDecoder _range = new();
    private readonly short[] _voice;
    private OpusFormat _format;
    private OpusMode _modeBefore;
    private bool _endedInCelt;
    private int _silkRate = 16;
    private int _silkChannels = 1;

    internal OpusStream(int channels)
    {
        _channels = channels;
        _silk = new SilkDecoder(channels);
        _celt = new CeltDecoder(channels);
        _voice = new short[OpusPacket.MostLength / 2 * channels];
        Reset();
    }

    /// <summary>What the encoder has too when all went well.</summary>
    internal uint FinalRange { get; private set; }

    internal void Reset()
    {
        _silk.Reset();
        _celt.Reset();
        (_celt.Start, _celt.End, _celt.Coded) = (0, CeltBands.Count, _channels);
        (_modeBefore, _endedInCelt, _format, FinalRange) = (OpusMode.None, false, default, 0);
    }

    /// <summary>Decodes a packet.</summary>
    /// <param name="data">Bytes the packet is in.</param>
    /// <param name="format">What its first byte tells.</param>
    /// <param name="frames">Its frames.</param>
    /// <param name="target">Gets the samples of all of them, one of each channel after the other.</param>
    internal void Decode(byte[] data, OpusFormat format, ReadOnlySpan<(int Start, int Length)> frames, Span<float> target)
    {
        _format = format;
        int length = format.FrameLength * _channels;
        for (int i = 0; i < frames.Length; i++)
        {
            Span<float> own = target.Slice(i * length, length);
            if (frames[i].Length <= 1)
                Conceal(own);
            else
                DecodeFrame(data, frames[i].Start, frames[i].Length, own);
        }
    }

    /// <summary>Makes sound up where packets are missing.</summary>
    internal void Conceal(Span<float> target)
    {
        while (!target.IsEmpty)
        {
            OpusMode mode = _endedInCelt ? OpusMode.Celt : _modeBefore;
            if (mode == OpusMode.None)
            {
                target.Clear();
                return;
            }

            int length = Math.Min(target.Length / _channels, _format.FrameLength);
            length = length switch
            {
                >= Whole => Whole,
                > Half => Half,
                > Quarter and < Half when mode != OpusMode.Silk => Quarter,
                _ => length,
            };
            Span<float> own = target[..(length * _channels)];
            ConcealFrame(mode, own);
            target = target[own.Length..];
        }
    }

    private void ConcealFrame(OpusMode mode, Span<float> target)
    {
        int length = target.Length / _channels;
        if (mode != OpusMode.Celt)
            DecodeVoice(null, mode, length);
        _celt.Start = mode != OpusMode.Celt ? HybridStart : 0;
        if (mode != OpusMode.Silk)
            _celt.Decode(null, target);
        else
            LeaveHybrid(target, false);
        if (mode != OpusMode.Celt)
            AddVoice(target);
        (_modeBefore, _endedInCelt, FinalRange) = (mode, false, 0);
    }

    private void DecodeFrame(byte[] data, int start, int length, Span<float> target)
    {
        OpusMode mode = _format.Mode;
        bool isCelt = mode == OpusMode.Celt,
            isChange =
                _modeBefore != OpusMode.None
                && (isCelt ? _modeBefore != OpusMode.Celt && !_endedInCelt : _modeBefore == OpusMode.Celt),
            hasOther = false,
            isOtherFirst = false;
        Span<float> bridge = stackalloc float[Quarter * 2],
            other = stackalloc float[Quarter * 2];
        bridge = bridge[..Math.Min(Quarter * _channels, target.Length)];
        other = other[..(Quarter * _channels)];
        if (isChange && isCelt)
            Conceal(bridge);
        _range.Begin(data, start, length);
        if (!isCelt)
        {
            DecodeVoice(_range, mode, _format.FrameLength);
            hasOther = ReadOther(mode, ref length, out isOtherFirst, out int bytes);
            if (hasOther)
                isChange = false;
            if (isChange)
                Conceal(bridge);
            start += length;
            _celt.End = GetEnd(_format.Bandwidth);
            _celt.Coded = _format.Channels;
            if (hasOther && isOtherFirst)
            {
                _celt.Start = 0;
                _celt.Decode(data, start, bytes, other);
                FinalRange = _celt.FinalRange;
            }

            _celt.Start = HybridStart;
            DecodeRest(mode, hasOther && isOtherFirst, target);
            AddVoice(target);
            uint own = FinalRange;
            if (hasOther && !isOtherFirst)
            {
                _celt.Reset();
                _celt.Start = 0;
                _celt.Decode(data, start, bytes, other);
                own = _celt.FinalRange;
                int at = target.Length - Eighth * _channels;
                Fade(target[at..], other[(Eighth * _channels)..], target[at..]);
            }

            FinalRange = hasOther ? own : 0;
            if (hasOther && isOtherFirst && (_modeBefore != OpusMode.Silk || _endedInCelt))
                Lead(other, target);
        }
        else
        {
            _celt.End = GetEnd(_format.Bandwidth);
            _celt.Coded = _format.Channels;
            _celt.Start = 0;
            FinalRange = 0;
            DecodeRest(mode, false, target);
        }

        if (isChange)
        {
            if (target.Length >= Quarter * _channels)
                Lead(bridge, target);
            else
                Fade(bridge, target, target);
        }

        FinalRange = length <= 1 ? 0 : FinalRange ^ _range.Range;
        _modeBefore = mode;
        _endedInCelt = hasOther && !isOtherFirst;
    }

    internal static int GetEnd(int bandwidth) =>
        bandwidth switch
        {
            0 => 13,
            1 or 2 => 17,
            3 => 19,
            _ => CeltBands.Count,
        };

    // A frame at a change between the two may carry 5 ms of CELT besides its own sound.
    private bool ReadOther(OpusMode mode, ref int length, out bool isFirst, out int bytes)
    {
        isFirst = false;
        bytes = 0;
        bool isBoth = mode == OpusMode.Both;
        if (_range.BitsUsed + (isBoth ? 37 : 17) > 8 * length || isBoth && !_range.ReadBit(12))
            return false;
        isFirst = _range.ReadBit(1);
        bytes = isBoth ? (int)_range.ReadNumber(256) + 2 : length - ((_range.BitsUsed + 7) >> 3);
        length -= bytes;
        if (length * 8 < _range.BitsUsed)
        {
            length = bytes = 0;
            isFirst = false;
            return false;
        }

        _range.Shorten(bytes);
        return true;
    }

    private void DecodeRest(OpusMode mode, bool isLed, Span<float> target)
    {
        if (mode == OpusMode.Silk)
        {
            LeaveHybrid(target, isLed && _endedInCelt);
            return;
        }

        if (mode != _modeBefore && _modeBefore != OpusMode.None && !_endedInCelt)
            _celt.Reset();
        _celt.Decode(_range, target);
    }

    // Lets the upper half end softly.
    private void LeaveHybrid(Span<float> target, bool isLed)
    {
        target.Clear();
        if (_modeBefore != OpusMode.Both || isLed)
            return;
        _celt.Start = 0;
        _celt.Decode([0xff, 0xff], 0, 2, target[..(Eighth * _channels)]);
    }

    private void DecodeVoice(OpusRangeDecoder? range, OpusMode mode, int length)
    {
        if (_modeBefore == OpusMode.Celt)
            _silk.Reset();
        if (range is not null)
        {
            _silkChannels = _format.Channels;
            _silkRate =
                mode == OpusMode.Both
                    ? SilkChannel.MostRate
                    : _format.Bandwidth switch
                    {
                        0 => 8,
                        1 => 12,
                        _ => SilkChannel.MostRate,
                    };
        }

        int duration = Math.Max(10, length / 48),
            at = 0;
        do
        {
            at += _silk.Decode(range, at == 0, _silkChannels, _silkRate, duration, _voice.AsSpan(at * _channels));
        } while (at < length);
    }

    private void AddVoice(Span<float> target)
    {
        for (int i = 0; i < target.Length; i++)
            target[i] += 1f / 32_768f * _voice[i];
    }

    // Puts 2.5 ms in front and fades into the frame during the next.
    private void Lead(ReadOnlySpan<float> first, Span<float> target)
    {
        int half = Eighth * _channels;
        first[..half].CopyTo(target);
        Fade(first[half..], target[half..], target[half..]);
    }

    private void Fade(ReadOnlySpan<float> from, ReadOnlySpan<float> to, Span<float> target)
    {
        ReadOnlySpan<float> window = CeltTables.Window;
        for (int i = 0; i < Eighth * _channels; i++)
        {
            float share = window[i / _channels] * window[i / _channels];
            target[i] = share * to[i] + (1 - share) * from[i];
        }
    }
}
