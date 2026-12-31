using System.Runtime.CompilerServices;
using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>LZMA as the LZMA SDK's specification describes it. The states of LZMA2 use it chunk by chunk.</summary>
internal sealed class LzmaDecoder(SlidingWindow window)
{
    /// <summary>The most bytes that one symbol takes from the feed.</summary>
    private const int SymbolBytes = 24;
    private const int States = 12;
    private const int LengthProbabilities = 2 + (16 * 8 * 2) + 256;
    private const uint Top = 1 << 24;
    private const ushort Half = 1024;

    private readonly ushort[] _isMatch = new ushort[States << 4];
    private readonly ushort[] _isRep = new ushort[States];
    private readonly ushort[] _isRep0 = new ushort[States];
    private readonly ushort[] _isRep1 = new ushort[States];
    private readonly ushort[] _isRep2 = new ushort[States];
    private readonly ushort[] _isRep0Long = new ushort[States << 4];
    private readonly ushort[] _slots = new ushort[4 << 6];
    private readonly ushort[] _distances = new ushort[128];
    private readonly ushort[] _align = new ushort[16];
    private readonly ushort[] _lengths = new ushort[LengthProbabilities];
    private readonly ushort[] _repLengths = new ushort[LengthProbabilities];
    private ushort[] _literals = [];

    private int _lc;
    private uint _lpMask;
    private uint _pbMask;
    private uint _range;
    private uint _code;
    private int _state;
    private uint _rep0;
    private uint _rep1;
    private uint _rep2;
    private uint _rep3;
    private int _left;
    private long _written;

    /// <summary>Whether the mark for the end of the data was read.</summary>
    internal bool IsEnded { get; private set; }

    internal bool IsClean => _code == 0 && _left == 0;

    internal void SetProperties(int properties)
    {
        if (properties >= 9 * 5 * 5)
            throw new MalformedFileException("The LZMA properties are not valid.");
        _lc = properties % 9;
        _lpMask = (1u << (properties / 9 % 5)) - 1;
        _pbMask = (1u << (properties / 45)) - 1;
        int count = 0x300 << (_lc + (properties / 9 % 5));
        if (_literals.Length != count)
            _literals = new ushort[count];
    }

    internal void ResetState()
    {
        foreach (
            ushort[] probabilities in (ushort[][])
                [
                    _isMatch,
                    _isRep,
                    _isRep0,
                    _isRep1,
                    _isRep2,
                    _isRep0Long,
                    _slots,
                    _distances,
                    _align,
                    _lengths,
                    _repLengths,
                    _literals,
                ]
        )
        {
            Array.Fill(probabilities, Half);
        }

        _state = 0;
        _rep0 = _rep1 = _rep2 = _rep3 = 0;
        _left = 0;
        IsEnded = false;
    }

    /// <summary>Starts a new dictionary: the position in the data counts from zero again.</summary>
    internal void ResetPosition() => _written = 0;

    internal void Skip(int count) => _written += count;

    internal void StartRange(ByteFeed feed)
    {
        if (feed.Next() != 0)
            throw new MalformedFileException("The LZMA data does not start as it must.");
        _range = uint.MaxValue;
        _code = 0;
        for (int i = 0; i < 4; i++)
            _code = (_code << 8) | feed.Next();
    }

    /// <summary>Writes to the window until it is full, or a number of bytes is written, or the end mark comes.</summary>
    internal int Decode(ByteFeed feed, long count)
    {
        byte[] output = window.Buffer;
        int start = window.Position,
            position = start,
            limit = window.LimitFor(count),
            reach = window.Reach;
        if (_left > 0)
        {
            int part = Math.Min(_left, limit - position);
            position = SlidingWindow.Copy(output, position, (int)_rep0 + 1, part);
            _left -= part;
        }

        long written = _written + (position - start) - position;
        byte[] input = feed.Buffer;
        int at = feed.Position;
        uint range = _range,
            code = _code;
        int state = _state;
        uint rep0 = _rep0,
            rep1 = _rep1,
            rep2 = _rep2,
            rep3 = _rep3;

        while (position < limit)
        {
            if (feed.End - at < SymbolBytes)
            {
                feed.Position = at;
                feed.Ensure(SymbolBytes);
                at = feed.Position;
            }

            uint place = (uint)(written + position);
            int posState = (int)(place & _pbMask);
            if (Bit(ref _isMatch[(state << 4) + posState], ref range, ref code, input, ref at) == 0)
            {
                int before =
                    position > 0 ? output[position - 1]
                    : reach > 0 ? output[^1]
                    : 0;
                int bank = 0x300 * (int)(((place & _lpMask) << _lc) + ((uint)before >> (8 - _lc)));
                Span<ushort> literal = _literals.AsSpan(bank, 0x300);
                uint symbol = 1;
                if (state >= 7)
                {
                    int from = position - (int)rep0 - 1;
                    uint match = output[from < 0 ? from + output.Length : from];
                    uint offset = 0x100;
                    while (symbol < 0x100)
                    {
                        match <<= 1;
                        uint bit = match & offset;
                        uint read = Bit(ref literal[(int)(offset + bit + symbol)], ref range, ref code, input, ref at);
                        symbol = (symbol << 1) | read;
                        offset &= read == 0 ? ~bit : bit;
                    }
                }
                else
                {
                    while (symbol < 0x100)
                        symbol = (symbol << 1) | Bit(ref literal[(int)symbol], ref range, ref code, input, ref at);
                }

                output[position++] = (byte)symbol;
                state =
                    state < 4 ? 0
                    : state < 10 ? state - 3
                    : state - 6;
                continue;
            }

            int length;
            if (Bit(ref _isRep[state], ref range, ref code, input, ref at) == 0)
            {
                rep3 = rep2;
                rep2 = rep1;
                rep1 = rep0;
                length = Length(_lengths, posState, ref range, ref code, input, ref at);
                state = state < 7 ? 7 : 10;
                rep0 = Distance(length, ref range, ref code, input, ref at);
                if (rep0 == uint.MaxValue)
                {
                    IsEnded = true;
                    break;
                }
            }
            else if (Bit(ref _isRep0[state], ref range, ref code, input, ref at) == 0)
            {
                if (Bit(ref _isRep0Long[(state << 4) + posState], ref range, ref code, input, ref at) == 0)
                {
                    state = state < 7 ? 9 : 11;
                    if (rep0 >= Math.Max(reach, position))
                        throw SlidingWindow.TooFar();
                    int from = position - (int)rep0 - 1;
                    output[position++] = output[from < 0 ? from + output.Length : from];
                    continue;
                }

                length = Length(_repLengths, posState, ref range, ref code, input, ref at);
                state = state < 7 ? 8 : 11;
            }
            else
            {
                uint distance;
                if (Bit(ref _isRep1[state], ref range, ref code, input, ref at) == 0)
                {
                    distance = rep1;
                }
                else
                {
                    if (Bit(ref _isRep2[state], ref range, ref code, input, ref at) == 0)
                    {
                        distance = rep2;
                    }
                    else
                    {
                        distance = rep3;
                        rep3 = rep2;
                    }

                    rep2 = rep1;
                }

                rep1 = rep0;
                rep0 = distance;
                length = Length(_repLengths, posState, ref range, ref code, input, ref at);
                state = state < 7 ? 8 : 11;
            }

            if (rep0 >= Math.Max(reach, position))
                throw SlidingWindow.TooFar();
            length += 2;
            int now = Math.Min(length, limit - position);
            position = SlidingWindow.Copy(output, position, (int)rep0 + 1, now);
            _left = length - now;
        }

        // The end mark is followed by one more step of the range coder, as is the last byte of a chunk.
        if (range < Top)
        {
            feed.Position = at;
            feed.Ensure(1);
            at = feed.Position;
            range <<= 8;
            code = (code << 8) | input[at++];
        }

        feed.Position = at;
        feed.Check();
        _range = range;
        _code = code;
        _state = state;
        (_rep0, _rep1, _rep2, _rep3) = (rep0, rep1, rep2, rep3);
        _written = written + position;
        window.Advance(position);
        return position - start;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Bit(ref ushort probability, ref uint range, ref uint code, byte[] input, ref int at)
    {
        if (range < Top)
        {
            range <<= 8;
            code = (code << 8) | input[at++];
        }

        uint value = probability,
            bound = (range >> 11) * value;
        if (code < bound)
        {
            range = bound;
            probability = (ushort)(value + ((2048 - value) >> 5));
            return 0;
        }

        range -= bound;
        code -= bound;
        probability = (ushort)(value - (value >> 5));
        return 1;
    }

    private static int Length(ushort[] table, int posState, ref uint range, ref uint code, byte[] input, ref int at)
    {
        if (Bit(ref table[0], ref range, ref code, input, ref at) == 0)
            return Tree(table, 2 + (posState << 3), 3, ref range, ref code, input, ref at);
        if (Bit(ref table[1], ref range, ref code, input, ref at) == 0)
            return 8 + Tree(table, 2 + 128 + (posState << 3), 3, ref range, ref code, input, ref at);
        return 16 + Tree(table, 2 + 256, 8, ref range, ref code, input, ref at);
    }

    private static int Tree(ushort[] table, int start, int bits, ref uint range, ref uint code, byte[] input, ref int at)
    {
        uint symbol = 1;
        for (int i = 0; i < bits; i++)
            symbol = (symbol << 1) | Bit(ref table[start + (int)symbol], ref range, ref code, input, ref at);
        return (int)symbol - (1 << bits);
    }

    private uint Distance(int length, ref uint range, ref uint code, byte[] input, ref int at)
    {
        int slot = Tree(_slots, Math.Min(length, 3) << 6, 6, ref range, ref code, input, ref at);
        if (slot < 4)
            return (uint)slot;
        int bits = (slot >> 1) - 1;
        uint distance = (2u | ((uint)slot & 1)) << bits;
        if (slot < 14)
            return distance + Reverse(_distances, (int)distance - slot, bits, ref range, ref code, input, ref at);
        uint direct = 0;
        for (int i = bits - 4; i > 0; i--)
        {
            if (range < Top)
            {
                range <<= 8;
                code = (code << 8) | input[at++];
            }

            range >>= 1;
            uint isSet = code >= range ? 1u : 0;
            code -= range & (0 - isSet);
            direct = (direct << 1) | isSet;
        }

        return distance + (direct << 4) + Reverse(_align, 0, 4, ref range, ref code, input, ref at);
    }

    private static uint Reverse(ushort[] table, int start, int bits, ref uint range, ref uint code, byte[] input, ref int at)
    {
        uint symbol = 1,
            value = 0;
        for (int i = 0; i < bits; i++)
        {
            uint bit = Bit(ref table[start + (int)symbol], ref range, ref code, input, ref at);
            symbol = (symbol << 1) | bit;
            value |= bit << i;
        }

        return value;
    }
}
