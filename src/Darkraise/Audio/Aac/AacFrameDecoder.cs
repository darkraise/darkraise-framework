using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>Decodes packets of AAC (low complexity) after ISO/IEC 14496-3, with the high frequencies and the second channel that may be added.</summary>
internal sealed class AacFrameDecoder
{
    internal const int Length = AacChannel.Length;

    private readonly AacFilterBank _bank = new();
    private readonly Slot[] _slots;
    private readonly AacWindows _shared;
    private readonly AacChannel _unused;
    private readonly int _rate;
    private readonly bool[] _isMixed = new bool[8 * 64];
    private readonly AacCoupling?[] _couplings = new AacCoupling?[16];
    private uint _random;

    /// <param name="config">The sound.</param>
    /// <param name="layout">Its channels.</param>
    /// <param name="hasHigh">Whether the sample rate is doubled.</param>
    /// <param name="isStereoMade">Whether the one channel becomes two.</param>
    /// <param name="isHalved">Whether only every second sample is used of a doubled rate.</param>
    internal AacFrameDecoder(AacConfig config, AacLayout layout, bool hasHigh, bool isStereoMade, bool isHalved = false)
    {
        _rate = config.RateIndex;
        _shared = new AacWindows(_rate);
        _unused = new AacChannel(new AacWindows(_rate));
        _slots =
        [
            .. layout.Slots.Select(slot => new Slot(slot, _rate, hasHigh ? 2 * config.SampleRate : 0, isStereoMade, isHalved)),
        ];
        Sound =
        [
            .. Enumerable.Range(0, isStereoMade ? 2 : layout.Channels).Select(_ => new float[hasHigh ? 2 * Length : Length]),
        ];
    }

    /// <summary>The samples of each channel.</summary>
    internal float[][] Sound { get; }

    /// <summary>Whether high frequencies were ever added.</summary>
    internal bool HasSeenHigh => Array.Exists(_slots, slot => slot.High is { IsSeen: true });

    /// <summary>Whether a second channel was ever described.</summary>
    internal bool HasSeenStereo => Array.Exists(_slots, slot => slot.High is { IsStereoSeen: true });

    internal bool TryDecode(ReadOnlySpan<byte> packet)
    {
        foreach (Slot slot in _slots)
            slot.Begin();
        // Its own noise for each packet, which is the same after a seek.
        _random = (uint)packet.Length;
        foreach (byte part in packet[..Math.Min(packet.Length, 32)])
            _random = _random * 31 + part;
        foreach (AacCoupling? coupling in _couplings)
        {
            if (coupling is not null)
                coupling.IsRead = false;
        }

        if (!TryRead(packet))
            return false;
        AacCoupling[] couplings = [.. _couplings.Where(coupling => coupling is { IsRead: true })!];
        foreach (AacCoupling coupling in couplings)
            coupling.Finish(_bank);
        foreach (Slot slot in _slots)
        {
            if (!slot.IsRead && !slot.IsHalf)
                slot.Clear();
            slot.Finish(_bank, Sound, couplings);
        }

        return true;
    }

    internal void Reset()
    {
        foreach (Slot slot in _slots)
            slot.Forget();
        foreach (AacCoupling? coupling in _couplings)
            coupling?.Forget();
    }

    private bool TryRead(ReadOnlySpan<byte> packet)
    {
        var bits = new MpegBits(packet);
        Slot? last = null;
        while (true)
        {
            var part = (AacPart)bits.Read(3);
            if (bits.IsOver)
                return false;
            if (part == AacPart.End)
                return true;
            if (part == AacPart.Fill)
            {
                int size = bits.Read(4);
                if (size == 15)
                    size += bits.Read(8) - 1;
                last?.High?.Read(bits, size, last.IsHalf || last.Second is null ? 1 : 2);
                bits.Position += 8 * size;
                continue;
            }

            if (part == AacPart.Program)
            {
                if (AacLayout.TryRead(ref bits) is null)
                    return false;
                continue;
            }

            int tag = bits.Read(4);
            if (part == AacPart.Data)
            {
                bool isAligned = bits.Read(1) != 0;
                int size = bits.Read(8);
                if (size == 255)
                    size += bits.Read(8);
                if (isAligned)
                    bits.Position = (bits.Position + 7) & ~7;
                bits.Position += 8 * size;
                continue;
            }

            if (part == AacPart.Coupling)
            {
                AacCoupling coupling = _couplings[tag] ??= new AacCoupling(_rate);
                if (!coupling.TryRead(ref bits))
                    return false;
                coupling.Channel.AddNoise(ref _random, null, []);
                coupling.IsRead = true;
                last = null;
                continue;
            }

            last = Find(part, tag);
            if (part == AacPart.Pair ? !TryReadPair(ref bits, last) : !TryReadSingle(ref bits, last))
                return false;
            if (last is not null)
                last.Tag = tag;
        }
    }

    private bool TryReadSingle(ref MpegBits bits, Slot? slot)
    {
        // Two channels may also be told one by one.
        AacChannel channel =
            slot is null ? _unused
            : slot.IsHalf ? slot.Second!
            : slot.First;
        if (!channel.TryRead(ref bits, null))
            return false;
        channel.AddNoise(ref _random, null, []);
        if (slot is null)
            return true;
        slot.IsHalf = !slot.IsHalf && slot.Second is not null;
        slot.IsRead = !slot.IsHalf;
        return true;
    }

    // A part that the arrangement does not name is read, because others follow it, and not heard.
    private Slot? Find(AacPart part, int tag)
    {
        foreach (Slot slot in _slots)
        {
            if (slot.Place.Part == part && !slot.IsRead && (slot.Place.Tag == tag || slot.Place.Tag < 0))
                return slot;
        }

        return part == AacPart.Single ? Array.Find(_slots, slot => slot.Second is not null && !slot.IsRead) : null;
    }

    private bool TryReadPair(ref MpegBits bits, Slot? slot)
    {
        AacChannel first = slot?.First ?? _unused,
            second = slot?.Second ?? _unused;
        bool isShared = bits.Read(1) != 0;
        int mixing = 0;
        Array.Clear(_isMixed);
        AacWindows? windows = null;
        if (isShared)
        {
            windows = slot?.Shared ?? _shared;
            if (!windows.TryRead(ref bits))
                return false;
            mixing = bits.Read(2);
            if (mixing == 3)
                return false;
            for (int group = 0; group < windows.GroupCount && mixing != 0; group++)
            {
                for (int band = 0; band < windows.BandCount; band++)
                    _isMixed[AacChannel.Place(group, band)] = mixing == 2 || bits.Read(1) != 0;
            }
        }

        if (!first.TryRead(ref bits, windows) || !second.TryRead(ref bits, windows))
            return false;
        if (slot is null)
            return true;
        first.AddNoise(ref _random, null, []);
        second.AddNoise(ref _random, isShared ? first : null, _isMixed);
        if (isShared)
            Mix(first, second, windows!, mixing == 1);
        slot.IsRead = true;
        return true;
    }

    private void Mix(AacChannel first, AacChannel second, AacWindows windows, bool canTurn)
    {
        int start = 0;
        for (int group = 0; group < windows.GroupCount; group++)
        {
            int count = windows.Groups[group];
            for (int band = 0; band < windows.BandCount; band++)
            {
                int book = second.Book(group, band);
                bool isMixed = _isMixed[AacChannel.Place(group, band)],
                    isPlaced = book is AacChannel.Same or AacChannel.Opposite;
                if (!isPlaced && (!isMixed || book > AacChannel.Escaped || first.Book(group, band) > AacChannel.Escaped))
                    continue;
                (int from, int to) = (windows.Bands[band], windows.Bands[band + 1]);
                // The other channel is the first, more or less loud.
                float gain = isPlaced ? AacChannel.Gain(-second.Factor(group, band)) : 0;
                if (book == AacChannel.Opposite != (isMixed && canTurn))
                    gain = -gain;
                for (int window = 0; window < count; window++)
                {
                    int at = start + window * 128;
                    Span<float> one = first.Spectrum.AsSpan(at + from, to - from),
                        other = second.Spectrum.AsSpan(at + from, to - from);
                    for (int i = 0; i < one.Length; i++)
                    {
                        if (isPlaced)
                            other[i] = one[i] * gain;
                        else
                            (one[i], other[i]) = (one[i] + other[i], one[i] - other[i]);
                    }
                }
            }

            start += count * 128;
        }
    }

    private sealed class Slot(AacSlot place, int rate, int fullRate, bool isStereoMade, bool isHalved)
    {
        private readonly float[] _firstPast = new float[Length];
        private readonly float[] _secondPast = place.Part == AacPart.Pair ? new float[Length] : [];
        private int _firstShape,
            _secondShape;

        internal AacSlot Place { get; } = place;

        internal bool IsRead { get; set; }

        internal bool IsHalf { get; set; }

        internal int Tag { get; set; }

        internal AacWindows Shared { get; } = new(rate);

        internal AacChannel First { get; } = new(new AacWindows(rate));

        internal AacChannel? Second { get; } = place.Part == AacPart.Pair ? new(new AacWindows(rate)) : null;

        /// <summary>What adds the high frequencies, if anything does.</summary>
        internal SbrElement? High { get; } =
            fullRate == 0 ? null : new SbrElement(fullRate, place.Part == AacPart.Pair ? 2 : 1, isStereoMade, isHalved);

        internal void Begin()
        {
            IsRead = IsHalf = false;
            High?.Begin();
        }

        internal void Clear()
        {
            Array.Clear(First.Spectrum);
            if (Second is not null)
                Array.Clear(Second.Spectrum);
        }

        internal void Forget()
        {
            Array.Clear(_firstPast);
            Array.Clear(_secondPast);
            (_firstShape, _secondShape) = (0, 0);
            High?.Forget();
        }

        internal void Finish(AacFilterBank bank, float[][] sound, AacCoupling[] couplings)
        {
            foreach (AacCoupling coupling in couplings)
                coupling.AddSpectrum(Place.Part, Tag, true, First, Second);
            First.Shape();
            Second?.Shape();
            foreach (AacCoupling coupling in couplings)
                coupling.AddSpectrum(Place.Part, Tag, false, First, Second);
            First.Bound();
            Second?.Bound();
            bank.Run(First.Spectrum, First.Windows, _firstPast, _firstShape, sound[Place.First]);
            _firstShape = First.Windows.Shape;
            // One channel told where two are expected is heard on both.
            if (IsHalf)
            {
                sound[Place.First].CopyTo(sound[Place.Second], 0);
                _firstPast.CopyTo(_secondPast, 0);
                _secondShape = _firstShape;
            }
            else if (Second is not null)
            {
                bank.Run(Second.Spectrum, Second.Windows, _secondPast, _secondShape, sound[Place.Second]);
                _secondShape = Second.Windows.Shape;
            }

            foreach (AacCoupling coupling in couplings)
                coupling.AddSound(Place.Part, Tag, sound[Place.First], Second is null ? null : sound[Place.Second]);
            if (Second is null)
                High?.Run([sound[Place.First]], isStereoMade ? sound[1] : null);
            else
                High?.Run([sound[Place.First], sound[Place.Second]], null);
        }
    }
}
