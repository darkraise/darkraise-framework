using System.Numerics;
using Darkraise.Imaging;

namespace Darkraise.Archives.Compression;

/// <summary>Decodes bzip2 data, of one stream or of several behind each other.</summary>
internal sealed class BZip2Stream : DecodingStream
{
    private const int GroupSize = 50;
    private const int MaxBits = 20;
    private const int MaxSymbols = 258;

    private static readonly uint[] s_crc = MakeCrc();

    private readonly ByteFeed _feed;
    private readonly byte[] _selectors = new byte[18002];
    private readonly Table[] _tables = [new(), new(), new(), new(), new(), new()];
    private uint[] _links = [];
    private ulong _bits;
    private int _bitCount;
    private int _blockSize;
    private int _left;
    private uint _at;
    private int _run;
    private int _last;
    private int _repeat;
    private uint _blockCrc;
    private uint _crc;
    private uint _streamCrc;
    private bool _isInStream;
    private bool _isInBlock;
    private bool _isEnded;

    internal BZip2Stream(Stream input)
    {
        _feed = new ByteFeed(input);
    }

    public override int Read(Span<byte> buffer)
    {
        int done = 0;
        while (done < buffer.Length && !_isEnded)
        {
            if (_repeat > 0)
            {
                int count = Math.Min(_repeat, buffer.Length - done);
                buffer.Slice(done, count).Fill((byte)_last);
                for (int i = 0; i < count; i++)
                    _crc = (_crc << 8) ^ s_crc[(_crc >> 24) ^ (uint)_last];
                _repeat -= count;
                done += count;
            }
            else if (_left > 0)
            {
                done += Decode(buffer[done..]);
            }
            else
            {
                EndBlock();
                StartBlock();
            }
        }

        // A damaged block is found with its last byte, not with the one behind it.
        if (_left == 0 && _repeat == 0)
            EndBlock();
        return done;
    }

    private int Decode(Span<byte> buffer)
    {
        uint[] links = _links;
        uint crc = _crc,
            at = _at;
        int run = _run,
            last = _last,
            left = _left,
            done = 0;
        while (done < buffer.Length && left > 0)
        {
            at = links[at >> 8];
            int value = (int)(at & 0xFF);
            left--;
            if (run == 4)
            {
                // Behind four equal bytes is the number of further ones.
                run = 0;
                _repeat = value;
                break;
            }

            run = value == last ? run + 1 : 1;
            last = value;
            crc = (crc << 8) ^ s_crc[(crc >> 24) ^ (uint)value];
            buffer[done++] = (byte)value;
        }

        (_crc, _at, _run, _last, _left) = (crc, at, run, last, left);
        return done;
    }

    private void EndBlock()
    {
        if (!_isInBlock)
            return;
        _isInBlock = false;
        if (~_crc != _blockCrc)
            throw new MalformedFileException("A block of the bzip2 data has a wrong checksum.");
        _streamCrc = BitOperations.RotateLeft(_streamCrc, 1) ^ _blockCrc;
    }

    private void StartBlock()
    {
        while (true)
        {
            if (!_isInStream)
            {
                if (Bits(24) != 0x425A68)
                    throw new MalformedFileException("The bzip2 data does not start as it must.");
                uint level = Bits(8) - '0';
                if (level is 0 or > 9)
                    throw new MalformedFileException("The bzip2 data has no valid size of its blocks.");
                _blockSize = (int)level * 100_000;
                if (_links.Length < _blockSize)
                    _links = new uint[_blockSize];
                _streamCrc = 0;
                _isInStream = true;
            }

            ulong mark = ((ulong)Bits(24) << 24) | Bits(24);
            uint check = (Bits(16) << 16) | Bits(16);
            if (mark == 0x314159265359)
            {
                _blockCrc = check;
                ReadBlock();
                return;
            }

            if (mark != 0x177245385090)
                throw new MalformedFileException("A block of the bzip2 data does not start as it must.");
            if (check != _streamCrc)
                throw new MalformedFileException("The bzip2 data has a wrong checksum.");
            _bitCount = 0;
            _isInStream = false;
            _isEnded = _feed.IsAtEnd;
            if (_isEnded)
                return;
        }
    }

    private uint Bits(int count)
    {
        while (_bitCount < count)
        {
            _bits = (_bits << 8) | _feed.Next();
            _bitCount += 8;
        }

        _bitCount -= count;
        return (uint)(_bits >> _bitCount) & ((1u << count) - 1);
    }

    private void ReadBlock()
    {
        if (Bits(1) != 0)
            throw new UnsupportedFormatException("The bzip2 data is of a program older than bzip2 0.9.5.");
        uint origin = Bits(24);
        Span<byte> order = stackalloc byte[256];
        int symbols = 0;
        uint groups = Bits(16);
        for (int group = 0; group < 16; group++)
        {
            if ((groups & (0x8000u >> group)) == 0)
                continue;
            uint used = Bits(16);
            for (int i = 0; i < 16; i++)
            {
                if ((used & (0x8000u >> i)) != 0)
                    order[symbols++] = (byte)((group << 4) + i);
            }
        }

        int tables = (int)Bits(3),
            selectors = (int)Bits(15);
        if (symbols == 0 || tables is < 2 or > 6 || selectors == 0)
            throw Damaged();
        ReadSelectors(tables, selectors);
        int alphabet = symbols + 2;
        Span<byte> lengths = stackalloc byte[MaxSymbols];
        for (int table = 0; table < tables; table++)
        {
            int length = (int)Bits(5);
            for (int i = 0; i < alphabet; i++)
            {
                while (Bits(1) != 0)
                    length += Bits(1) == 0 ? 1 : -1;
                if (length is < 1 or > MaxBits)
                    throw Damaged();
                lengths[i] = (byte)length;
            }

            _tables[table].Build(lengths[..alphabet]);
        }

        ReadSymbols(order, alphabet, selectors, origin);
    }

    private void ReadSelectors(int tables, int count)
    {
        Span<byte> order = [0, 1, 2, 3, 4, 5];
        for (int i = 0; i < count; i++)
        {
            int place = 0;
            while (Bits(1) != 0)
            {
                if (++place >= tables)
                    throw Damaged();
            }

            byte table = order[place];
            order[..place].CopyTo(order[1..]);
            order[0] = table;
            // Some old programs wrote more than a block can use.
            if (i < _selectors.Length)
                _selectors[i] = table;
        }
    }

    private void ReadSymbols(Span<byte> order, int alphabet, int selectors, uint origin)
    {
        Span<int> counts = stackalloc int[257];
        counts.Clear();
        uint[] links = _links;
        int end = alphabet - 1,
            total = 0,
            selector = 0,
            inGroup = 0,
            runBit = 0;
        long run = 0;
        Table table = _tables[0];
        while (true)
        {
            if (inGroup == 0)
            {
                if (selector >= Math.Min(selectors, _selectors.Length))
                    throw Damaged();
                table = _tables[_selectors[selector++]];
                inGroup = GroupSize;
            }

            inGroup--;
            int symbol = ReadSymbol(table);
            if (symbol <= 1)
            {
                if (runBit > 21)
                    throw Damaged();
                run += (long)(symbol + 1) << runBit++;
                continue;
            }

            if (run > 0)
            {
                if (run > _blockSize - total)
                    throw Damaged();
                byte value = order[0];
                counts[value + 1] += (int)run;
                links.AsSpan(total, (int)run).Fill(value);
                total += (int)run;
                run = 0;
                runBit = 0;
            }

            if (symbol == end)
                break;
            if (total >= _blockSize)
                throw Damaged();
            int place = symbol - 1;
            byte next = order[place];
            order[..place].CopyTo(order[1..]);
            order[0] = next;
            counts[next + 1]++;
            links[total++] = next;
        }

        if (origin >= total)
            throw Damaged();
        for (int i = 1; i < 257; i++)
            counts[i] += counts[i - 1];
        for (int i = 0; i < total; i++)
        {
            int value = (int)(links[i] & 0xFF);
            links[counts[value]++] |= (uint)i << 8;
        }

        _at = links[origin] & 0xFFFFFF00;
        _left = total;
        _run = 0;
        _last = -1;
        _repeat = 0;
        _crc = uint.MaxValue;
        _isInBlock = true;
    }

    private int ReadSymbol(Table table)
    {
        while (_bitCount < MaxBits)
        {
            // Behind the end there are zeros, which the marks at the end do not match.
            _feed.Ensure(1);
            _bits = (_bits << 8) | _feed.Buffer[_feed.Position++];
            _bitCount += 8;
        }

        uint window = (uint)(_bits >> (_bitCount - MaxBits)) & ((1 << MaxBits) - 1);
        ushort quick = table.Quick[window >> (MaxBits - Table.QuickBits)];
        if (quick != 0)
        {
            _bitCount -= quick & 0x1F;
            return quick >> 5;
        }

        for (int bits = Table.QuickBits + 1; bits <= MaxBits; bits++)
        {
            int code = (int)(window >> (MaxBits - bits));
            int index = code - table.First[bits];
            if (index < table.Counts[bits])
            {
                if (index < 0)
                    break;
                _bitCount -= bits;
                return table.Symbols[table.Offsets[bits] + index];
            }
        }

        throw Damaged();
    }

    private static MalformedFileException Damaged() => new("A block of the bzip2 data is damaged.");

    private static uint[] MakeCrc()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint value = i << 24;
            for (int bit = 0; bit < 8; bit++)
                value = (value << 1) ^ ((value >> 31) * 0x04C11DB7);
            table[i] = value;
        }

        return table;
    }

    private sealed class Table
    {
        internal const int QuickBits = 10;

        internal ushort[] Quick { get; } = new ushort[1 << QuickBits];
        internal int[] First { get; } = new int[MaxBits + 1];
        internal int[] Counts { get; } = new int[MaxBits + 1];
        internal int[] Offsets { get; } = new int[MaxBits + 1];
        internal ushort[] Symbols { get; } = new ushort[MaxSymbols];

        internal void Build(ReadOnlySpan<byte> lengths)
        {
            Array.Clear(Counts);
            Array.Clear(Quick);
            foreach (byte length in lengths)
                Counts[length]++;
            int code = 0,
                offset = 0;
            for (int bits = 1; bits <= MaxBits; bits++)
            {
                code <<= 1;
                First[bits] = code;
                Offsets[bits] = offset;
                for (int symbol = 0; symbol < lengths.Length; symbol++)
                {
                    if (lengths[symbol] != bits)
                        continue;
                    Symbols[offset++] = (ushort)symbol;
                    if (bits <= QuickBits && code < 1 << bits)
                        Quick.AsSpan(code << (QuickBits - bits), 1 << (QuickBits - bits)).Fill((ushort)((symbol << 5) | bits));
                    code++;
                }
            }
        }
    }
}
