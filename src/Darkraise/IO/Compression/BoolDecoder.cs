// Origin: https://www.rfc-editor.org/rfc/rfc6386 section 7.3 (bool_decoder, init_bool_decoder, read_bool, read_literal)
// Version: RFC 6386 (November 2011), ported to C#.
// Licence: IETF Trust Legal Provisions; the RFC's reference code is under Google's BSD licence (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.IO.Compression;

// Where a BoolDecoder stands: the bytes loaded (past the end included), the range, the value window, the shifts since
// the last load and whether a load ran past the end.
internal readonly record struct BoolDecoderState(int Position, uint Range, uint Value, int BitCount, bool Overrun);

// VP8's boolean entropy decoder. Past the end of the data it shifts in zero bytes and sets Overrun, as libvpx does; it
// never throws on exhausted input. A decoder saved with Save and rebuilt over the same data continues identically.
internal ref struct BoolDecoder
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;
    private uint _range = 255;
    private uint _value;
    private int _bitCount;

    public BoolDecoder(ReadOnlySpan<byte> data)
    {
        _data = data;
        _value = ((uint)NextByte() << 8) | NextByte();
    }

    public BoolDecoder(ReadOnlySpan<byte> data, BoolDecoderState state)
    {
        _data = data;
        _position = state.Position;
        _range = state.Range;
        _value = state.Value;
        _bitCount = state.BitCount;
        Overrun = state.Overrun;
    }

    public bool Overrun { get; private set; }

    // Bits shifted out of the value since construction: the first two bytes are loaded up front, then one per 8 shifts.
    public readonly long BitsConsumed => 8L * (_position - 2) + _bitCount;

    public readonly BoolDecoderState Save() => new(_position, _range, _value, _bitCount, Overrun);

    // probability is the chance of a zero scaled to 256.
    public bool ReadBool(int probability)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)probability, 255u, nameof(probability));
        uint split = 1 + (((_range - 1) * (uint)probability) >> 8);
        uint bigSplit = split << 8;
        bool bit;
        if (_value >= bigSplit)
        {
            bit = true;
            _range -= split;
            _value -= bigSplit;
        }
        else
        {
            bit = false;
            _range = split;
        }
        while (_range < 128)
        {
            _value <<= 1;
            _range <<= 1;
            if (++_bitCount == 8)
            {
                _bitCount = 0;
                _value |= NextByte();
            }
        }
        return bit;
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

    private uint NextByte()
    {
        if (_position < _data.Length)
            return _data[_position++];
        // Past the end the position still counts loads, for BitsConsumed; it saturates rather than wrap.
        if (_position < int.MaxValue)
            _position++;
        Overrun = true;
        return 0;
    }
}
