// Origin: https://www.rfc-editor.org/rfc/rfc6386 section 7.3 (bool_decoder, init_bool_decoder, read_bool, read_literal)
// Version: RFC 6386 (November 2011), ported to C#.
// Licence: IETF Trust Legal Provisions; the RFC's reference code is under Google's BSD licence (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Darkraise.IO.Compression;

// Where a BoolDecoder stands: the bytes loaded (past the end included), the range, the value window, the shifts since
// the last load and whether a load ran past the end.
internal readonly record struct BoolDecoderState(int Position, uint Range, uint Value, int BitCount, bool Overrun);

// VP8's boolean entropy decoder. Past the end of the data it shifts in zero bytes and sets Overrun, as libvpx does; it
// never throws on exhausted input. A decoder saved with Save and rebuilt over the same data continues identically.
internal ref struct BoolDecoder
{
    private const int LoadedBytes = 5;

    private readonly ReadOnlySpan<byte> _data;

    // The RFC's value is the top eight of the _extra + 8 valid bits, and the bits below are those its decoder has loaded
    // or would load next. _extra is negative when the next read must load first. _loaded counts the bytes taken, those
    // past the end included; _range is the range less one.
    //
    // Data that begins with 0xFF, which no encoder writes, leaves a value over the range, and the excess doubles with
    // each shift. The RFC's 32 bits drop it above 16 bits, so it is read with 24, which five bytes a load leave room for.
    private ulong _value;
    private int _extra;
    private uint _range;
    private long _loaded;

    public BoolDecoder(ReadOnlySpan<byte> data)
    {
        _data = data;
        _range = 254;
        _extra = -8;
    }

    public BoolDecoder(ReadOnlySpan<byte> data, BoolDecoderState state)
    {
        _data = data;
        _loaded = state.Position;
        _range = state.Range - 1;
        _value = state.Value >> state.BitCount;
        _extra = 8 - state.BitCount;
    }

    // Bits shifted out of the value since construction.
    public readonly long BitsConsumed => (8 * _loaded) - 8 - _extra;

    // The RFC's decoder loads two bytes up front, then one per eight shifts.
    public readonly bool Overrun => 2 + (BitsConsumed >> 3) > _data.Length;

    public readonly BoolDecoderState Save()
    {
        BoolDecoder ahead = this;
        int bitCount = (int)(BitsConsumed & 7);
        int kept = 8 - bitCount;
        if (ahead._extra < kept)
            ahead.Load();
        return new BoolDecoderState(
            (int)Math.Min(2 + (BitsConsumed >> 3), int.MaxValue),
            _range + 1,
            (uint)(ahead._value >> (ahead._extra - kept)) << bitCount,
            bitCount,
            Overrun
        );
    }

    // probability is the chance of a zero scaled to 256.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ReadBool(int probability)
    {
        if ((uint)probability > 255)
            ThrowBadProbability(probability);
        if (_extra < 0)
            Load();
        uint split = (_range * (uint)probability) >> 8;
        bool bit = ((uint)(_value >> _extra) & 0xFFFFFF) > split;
        uint range = split + 1;
        if (bit)
        {
            _value -= (ulong)range << _extra;
            range = _range - split;
        }
        int shift = BitOperations.LeadingZeroCount(range) - 24;
        _range = (range << shift) - 1;
        _extra -= shift;
        return bit;
    }

    // The decoder's window, for a loop that reads many bits: its fields stay in registers where the decoder's do not. What is
    // read from it is given back with Leave.
    public readonly Window Enter() => new(_value, _extra, _range);

    // Gives the bits consumed when the last bit was read from the window.
    public long Leave(in Window window)
    {
        _value = window.Value;
        _extra = window.Extra;
        _range = window.Range;
        return (8 * _loaded) - 8 - window.Before;
    }

    internal struct Window(ulong value, int extra, uint range)
    {
        internal ulong Value = value;
        internal int Extra = extra;
        internal int Before = extra;
        internal uint Range = range;

        // A bit of probability 0 to 255; decoder is the one that was entered.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool ReadBool(ref BoolDecoder decoder, uint probability)
        {
            if (Extra < 0)
                this = decoder.Loaded(this);
            Before = Extra;
            uint split = (Range * probability) >> 8;
            bool bit = ((uint)(Value >> Extra) & 0xFFFFFF) > split;
            uint range = split + 1;
            if (bit)
            {
                Value -= (ulong)range << Extra;
                range = Range - split;
            }

            int shift = BitOperations.LeadingZeroCount(range) - 24;
            Range = (range << shift) - 1;
            Extra -= shift;
            return bit;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private Window Loaded(Window window)
    {
        _value = window.Value;
        _extra = window.Extra;
        Load();
        return new Window(_value, _extra, window.Range);
    }

    // An n-bit unsigned value, high bit first, each bit at probability 128.
    public uint ReadLiteral(int n)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(n);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(n, 32);
        uint value = 0;
        while (n-- > 0)
            value = (value << 1) | (ReadBool(128) ? 1u : 0u);
        return value;
    }

    private void Load()
    {
        if (_data.Length - _loaded >= 8)
        {
            _value = (_value << (8 * LoadedBytes)) | (BinaryPrimitives.ReadUInt64BigEndian(_data[(int)_loaded..]) >> 24);
        }
        else
        {
            for (long at = _loaded; at < _loaded + LoadedBytes; at++)
                _value = (_value << 8) | (at < _data.Length ? _data[(int)at] : 0u);
        }
        _loaded += LoadedBytes;
        _extra += 8 * LoadedBytes;
    }

    private static void ThrowBadProbability(int probability) =>
        throw new ArgumentOutOfRangeException(nameof(probability), probability, "A probability is 0 to 255.");
}
