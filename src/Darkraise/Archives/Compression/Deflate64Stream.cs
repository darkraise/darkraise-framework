using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>
/// Decodes Deflate64, the variant of ZIP method 9: a window of 64 KB, matches of up to 65,538 bytes, and two more
/// distance codes. .NET decodes it only inside its own ZIP reader.
/// </summary>
internal sealed class Deflate64Stream(Stream input) : DecodingStream
{
    private const int MaxBits = 15;

    private static readonly int[] s_lengths =
    [
        3,
        4,
        5,
        6,
        7,
        8,
        9,
        10,
        11,
        13,
        15,
        17,
        19,
        23,
        27,
        31,
        35,
        43,
        51,
        59,
        67,
        83,
        99,
        115,
        131,
        163,
        195,
        227,
        3,
    ];

    private static readonly byte[] s_lengthBits =
    [
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        0,
        1,
        1,
        1,
        1,
        2,
        2,
        2,
        2,
        3,
        3,
        3,
        3,
        4,
        4,
        4,
        4,
        5,
        5,
        5,
        5,
        16,
    ];

    private static readonly byte[] s_order = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private readonly ByteFeed _feed = new(input);
    private readonly SlidingWindow _window = new(1 << 16);
    private readonly Table _literals = new(288);
    private readonly Table _distances = new(32);
    private readonly Table _codes = new(19);
    private ulong _bits;
    private int _bitCount;
    private int _stored;
    private int _match;
    private int _distance;
    private bool _isInBlock;
    private bool _isLast;

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
            return 0;
        while (_window.Pending == 0)
        {
            if (_stored > 0)
            {
                Copy();
            }
            else if (_isInBlock)
            {
                Decode();
            }
            else
            {
                if (_isLast)
                    return 0;
                StartBlock();
            }
        }

        return _window.Take(buffer);
    }

    private void StartBlock()
    {
        _isLast = Bits(1) != 0;
        switch (Bits(2))
        {
            case 0:
                Bits(_bitCount & 7);
                int length = Bits(16);
                if (Bits(16) != (length ^ 0xFFFF))
                    throw Damaged();
                _stored = length;
                break;
            case 1:
                Span<byte> lengths = stackalloc byte[288];
                lengths[..144].Fill(8);
                lengths[144..256].Fill(9);
                lengths[256..280].Fill(7);
                lengths[280..].Fill(8);
                _literals.Build(lengths);
                lengths[..32].Fill(5);
                _distances.Build(lengths[..32]);
                _isInBlock = true;
                break;
            case 2:
                ReadTables();
                _isInBlock = true;
                break;
            default:
                throw Damaged();
        }
    }

    private void ReadTables()
    {
        int literals = Bits(5) + 257,
            distances = Bits(5) + 1,
            count = Bits(4) + 4;
        Span<byte> lengths = stackalloc byte[288 + 32];
        lengths.Clear();
        for (int i = 0; i < count; i++)
            lengths[s_order[i]] = (byte)Bits(3);
        _codes.Build(lengths[..19]);
        lengths.Clear();
        if (literals > 288)
            throw Damaged();
        for (int i = 0; i < literals + distances; )
        {
            int symbol = Symbol(_codes);
            if (symbol < 16)
            {
                lengths[i++] = (byte)symbol;
                continue;
            }

            if (symbol == 16 && i == 0)
                throw Damaged();
            byte value = symbol == 16 ? lengths[i - 1] : (byte)0;
            int repeat =
                symbol == 16 ? 3 + Bits(2)
                : symbol == 17 ? 3 + Bits(3)
                : 11 + Bits(7);
            if (i + repeat > literals + distances)
                throw Damaged();
            lengths.Slice(i, repeat).Fill(value);
            i += repeat;
        }

        _literals.Build(lengths[..literals]);
        _distances.Build(lengths.Slice(literals, distances));
    }

    private void Decode()
    {
        byte[] output = _window.Buffer;
        int position = _window.Position,
            limit = _window.LimitFor(1 << 15);
        while (position < limit)
        {
            if (_match > 0)
            {
                int part = Math.Min(_match, limit - position);
                position = SlidingWindow.Copy(output, position, _distance, part);
                _match -= part;
                continue;
            }

            int symbol = Symbol(_literals);
            if (symbol < 256)
            {
                output[position++] = (byte)symbol;
                continue;
            }

            if (symbol == 256)
            {
                _isInBlock = false;
                break;
            }

            if (symbol > 285)
                throw Damaged();
            _match = s_lengths[symbol - 257] + Bits(s_lengthBits[symbol - 257]);
            int code = Symbol(_distances);
            _distance = code < 4 ? code + 1 : ((2 + (code & 1)) << ((code >> 1) - 1)) + 1 + Bits((code >> 1) - 1);
            if (_distance > Math.Max(_window.Reach, position))
                throw SlidingWindow.TooFar();
        }

        _window.Advance(position);
    }

    private void Copy()
    {
        int start = _window.Position,
            count = _window.LimitFor(_stored) - start;
        for (int i = 0; i < count; i++)
            _window.Buffer[start + i] = (byte)Bits(8);
        _stored -= count;
        _window.Advance(start + count);
    }

    private int Bits(int count)
    {
        while (_bitCount < count)
        {
            _bits |= (ulong)_feed.Next() << _bitCount;
            _bitCount += 8;
        }

        int value = (int)(_bits & ((1UL << count) - 1));
        _bits >>= count;
        _bitCount -= count;
        return value;
    }

    private int Symbol(Table table)
    {
        while (_bitCount < MaxBits)
        {
            // Behind the end there are zeros; needing them is an error, having them ready is none.
            if (_feed.IsAtEnd)
            {
                if (_bitCount == 0)
                    throw ByteFeed.Truncated();
                break;
            }

            _bits |= (ulong)_feed.Next() << _bitCount;
            _bitCount += 8;
        }

        int entry = table.Entries[(int)_bits & ((1 << Table.FastBits) - 1)];
        if (entry == 0)
            entry = table.Find(_bits);
        int length = entry & 15;
        if (length == 0 || length > _bitCount)
            throw Damaged();
        _bits >>= length;
        _bitCount -= length;
        return entry >> 4;
    }

    private static MalformedFileException Damaged() => new("The Deflate64 data is damaged.");

    /// <summary>The codes of a block: the short ones are looked up, the few long ones counted off bit by bit.</summary>
    private sealed class Table(int symbols)
    {
        internal const int FastBits = 10;

        private readonly ushort[] _counts = new ushort[MaxBits + 1];
        private readonly ushort[] _sorted = new ushort[symbols];

        internal ushort[] Entries { get; } = new ushort[1 << FastBits];

        internal void Build(ReadOnlySpan<byte> lengths)
        {
            Array.Clear(Entries);
            Array.Clear(_counts);
            foreach (byte length in lengths)
                _counts[length]++;
            _counts[0] = 0;
            Span<int> next = stackalloc int[MaxBits + 1],
                places = stackalloc int[MaxBits + 1];
            next[0] = places[0] = 0;
            for (int bits = 1; bits <= MaxBits; bits++)
            {
                next[bits] = (next[bits - 1] + _counts[bits - 1]) << 1;
                places[bits] = places[bits - 1] + _counts[bits - 1];
                if (next[bits] + _counts[bits] > 1 << bits)
                    throw Damaged();
            }

            for (int symbol = 0; symbol < lengths.Length; symbol++)
            {
                int length = lengths[symbol];
                if (length == 0)
                    continue;
                _sorted[places[length]++] = (ushort)symbol;
                int code = next[length]++,
                    reversed = 0;
                if (length > FastBits)
                    continue;
                for (int bit = 0; bit < length; bit++, code >>= 1)
                    reversed = (reversed << 1) | (code & 1);
                for (; reversed < Entries.Length; reversed += 1 << length)
                    Entries[reversed] = (ushort)((symbol << 4) | length);
            }
        }

        /// <summary>Finds a code that is too long to be looked up, as symbol and length; 0 when there is none.</summary>
        internal int Find(ulong bits)
        {
            int code = 0,
                first = 0,
                place = 0;
            for (int length = 1; length <= MaxBits; length++, bits >>= 1)
            {
                code |= (int)(bits & 1);
                int count = _counts[length];
                if (code - first < count)
                    return (_sorted[place + code - first] << 4) | length;
                place += count;
                first = (first + count) << 1;
                code <<= 1;
            }

            return 0;
        }
    }
}
