using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>
/// Doubles the sample rate of one or two channels: adds the high frequencies that their frames describe (SBR of ISO/IEC 14496-3, 4.6.18),
/// and makes a second channel of one where they describe it.
/// </summary>
internal sealed class SbrElement
{
    /// <summary>How many samples a channel has afterwards.</summary>
    internal const int Length = 2 * AacChannel.Length;

    private const int Plain = 13,
        WithCheck = 14;

    private readonly int _rate;
    private readonly int _count;
    private readonly bool _isHalved;
    private readonly SbrChannel[] _channels;
    private readonly StereoMaker? _stereo;
    private readonly float[][] _memories;
    private readonly float[] _step = new float[SbrFilters.AllBands];
    private SbrHeader? _header;
    private SbrBands? _bands;
    private bool _isNew;
    private bool _isRead;
    private bool _isStereoRead;

    /// <param name="rate">The sample rate afterwards.</param>
    /// <param name="count">How many channels there are.</param>
    /// <param name="isStereoMade">Whether two channels are to come of one.</param>
    /// <param name="isHalved">Whether every second sample is left out afterwards, so that only half of the frequencies can be kept.</param>
    internal SbrElement(int rate, int count, bool isStereoMade, bool isHalved)
    {
        (_rate, _count, _isHalved) = (rate, count, isHalved);
        _channels = [.. Enumerable.Range(0, count).Select(_ => new SbrChannel())];
        _stereo = isStereoMade ? new StereoMaker() : null;
        _memories = [.. Enumerable.Range(0, isStereoMade ? 2 : count).Select(_ => new float[SbrFilters.Memory])];
    }

    /// <summary>Whether anything was ever added to a frame.</summary>
    internal bool IsSeen { get; private set; }

    /// <summary>Whether a second channel was ever described.</summary>
    internal bool IsStereoSeen { get; private set; }

    /// <summary>Begins a frame.</summary>
    internal void Begin() => (_isRead, _isStereoRead) = (false, false);

    /// <summary>Reads what is added to the frame.</summary>
    /// <param name="bits">Where.</param>
    /// <param name="size">How many bytes there are.</param>
    /// <param name="count">Of how many channels.</param>
    internal void Read(MpegBits bits, int size, int count)
    {
        // An empty part only fills the packet, and what follows it is no kind.
        if (size == 0)
            return;
        int end = bits.Position + 8 * size,
            kind = bits.Read(4);
        if (kind is not (Plain or WithCheck) || count != _count || _isRead)
            return;
        IsSeen = true;
        if (kind == WithCheck)
            bits.Position += 10;
        _isRead = TryRead(ref bits, end) && bits.Position <= end && !bits.IsOver;
        if (_isRead)
            return;
        // What follows is told as a difference from this.
        _header = null;
        _isStereoRead = false;
    }

    /// <summary>Doubles the samples.</summary>
    /// <param name="sounds">Each channel, 1,024 samples at the start of room for 2,048.</param>
    /// <param name="second">Where the second channel goes that is made of one.</param>
    internal void Run(ReadOnlySpan<float[]> sounds, float[]? second)
    {
        (SbrHeader? header, SbrBands? bands) = _isRead ? (_header, _bands) : (null, null);
        for (int i = 0; i < _count; i++)
            _channels[i].Run(sounds[i].AsSpan(0, AacChannel.Length), header, bands, _isNew);
        if (_isRead)
            _isNew = false;
        for (int i = 0; i < _count; i++)
        {
            SbrChannel channel = _channels[i];
            if (_stereo is not null && second is not null)
            {
                _stereo.Run(channel.Real, channel.Imaginary, _isStereoRead);
                Join(channel.Real, channel.Imaginary, _memories[0], sounds[i]);
                Join(_stereo.Real, _stereo.Imaginary, _memories[1], second);
                return;
            }

            Join(channel.Real, channel.Imaginary, _memories[i], sounds[i]);
        }
    }

    internal void Forget()
    {
        foreach (SbrChannel channel in _channels)
            channel.Forget();
        foreach (float[] memory in _memories)
            Array.Clear(memory);
        _stereo?.Forget();
        (_header, _bands, _isRead) = (null, null, false);
    }

    private void Join(float[] real, float[] imaginary, float[] memory, float[] sound)
    {
        const float Quiet = 1 / 32768f;
        for (int i = 0; i < SbrChannel.Steps; i++)
        {
            int at = i * SbrFilters.AllBands;
            if (_isHalved)
            {
                real.AsSpan(at + SbrFilters.AllBands / 2, SbrFilters.AllBands / 2).Clear();
                imaginary.AsSpan(at + SbrFilters.AllBands / 2, SbrFilters.AllBands / 2).Clear();
            }

            SbrFilters.Join(real.AsSpan(at, SbrFilters.AllBands), imaginary.AsSpan(at, SbrFilters.AllBands), memory, _step);
            for (int j = 0; j < _step.Length; j++)
                sound[at + j] = _step[j] * Quiet;
        }
    }

    private bool TryRead(ref MpegBits bits, int end)
    {
        if (bits.Read(1) != 0)
        {
            var header = SbrHeader.Read(ref bits);
            if (_bands is null || header != _header)
            {
                bool isSame = _bands is not null && header.Bands == _header?.Bands;
                _header = header;
                _bands = SbrBands.Create(header, _rate);
                _isNew |= !isSame;
            }
        }

        if (_header is null || _bands is null)
            return false;
        SbrFrame first = _channels[0].Frame;
        if (_count == 1)
        {
            if (bits.Read(1) != 0)
                bits.Position += 4;
            if (!first.TryReadTimes(ref bits, _header.IsCoarse))
                return false;
            first.ReadDirections(ref bits);
            first.ReadModes(ref bits, _bands);
            if (!first.TryReadLevels(ref bits, _bands, false) || !first.TryReadNoise(ref bits, _bands, false))
                return false;
            first.ReadTones(ref bits, _bands);
            first.Scale();
        }
        else if (!TryReadPair(ref bits, first, _channels[1].Frame, _header, _bands))
        {
            return false;
        }

        if (bits.Read(1) != 0)
            ReadMore(ref bits, end);
        return true;
    }

    private static bool TryReadPair(ref MpegBits bits, SbrFrame first, SbrFrame second, SbrHeader header, SbrBands bands)
    {
        if (bits.Read(1) != 0)
            bits.Position += 8;
        bool isCoupled = bits.Read(1) != 0;
        if (!first.TryReadTimes(ref bits, header.IsCoarse))
            return false;
        if (isCoupled)
            second.CopyTimes(first);
        else if (!second.TryReadTimes(ref bits, header.IsCoarse))
            return false;
        first.ReadDirections(ref bits);
        second.ReadDirections(ref bits);
        first.ReadModes(ref bits, bands);
        if (isCoupled)
        {
            first.Modes.CopyTo(second.Modes, 0);
            if (!first.TryReadLevels(ref bits, bands, false) || !first.TryReadNoise(ref bits, bands, false))
                return false;
            if (!second.TryReadLevels(ref bits, bands, true) || !second.TryReadNoise(ref bits, bands, true))
                return false;
        }
        else
        {
            second.ReadModes(ref bits, bands);
            if (!first.TryReadLevels(ref bits, bands, false) || !second.TryReadLevels(ref bits, bands, false))
                return false;
            if (!first.TryReadNoise(ref bits, bands, false) || !second.TryReadNoise(ref bits, bands, false))
                return false;
        }

        first.ReadTones(ref bits, bands);
        second.ReadTones(ref bits, bands);
        if (isCoupled)
        {
            SbrFrame.Scale(first, second);
        }
        else
        {
            first.Scale();
            second.Scale();
        }

        return true;
    }

    private void ReadMore(ref MpegBits bits, int end)
    {
        const int Stereo = 2;
        int size = bits.Read(4);
        if (size == 15)
            size += bits.Read(8);
        int stop = bits.Position + 8 * size;
        if (stop <= end && _stereo is not null && bits.Read(2) == Stereo)
        {
            MpegBits stereo = bits;
            _isStereoRead = _stereo.TryRead(ref stereo) && stereo.Position <= stop;
            IsStereoSeen |= _isStereoRead;
        }

        bits.Position = stop;
    }
}
