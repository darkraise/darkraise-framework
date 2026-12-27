using Darkraise.Archives.Compression;
using Darkraise.Imaging;

namespace Darkraise.Archives.Rar;

/// <summary>Decodes the data of RAR 5, after <c>archive_read_support_format_rar5.c</c> of libarchive (BSD; Grzegorz Antoniak).</summary>
internal sealed class Rar5Decoder(long window) : RarDecoder(window)
{
    private const int LengthSymbols = 20;
    private const int MainSymbols = 306;
    private const int DistanceSymbols = 64;
    private const int LowSymbols = 16;
    private const int RepeatSymbols = 44;
    private const int MaxFilterLength = 0x400000;

    /// <summary>More than the bytes of one symbol and what belongs to it.</summary>
    private const int SymbolBytes = 24;

    private readonly RarCode _main = new();
    private readonly RarCode _distance = new();
    private readonly RarCode _low = new();
    private readonly RarCode _repeat = new();
    private readonly long[] _old = new long[4];
    private ByteFeed _feed = null!;
    private RarBits _bits = null!;
    private int _lastLength;
    private long _blockEnd;
    private bool _isLastBlock;
    private bool _hasTables;

    private protected override void Begin(ByteFeed feed, bool isSolid)
    {
        (_feed, _bits) = (feed, new RarBits(feed));
        _blockEnd = 0;
        _isLastBlock = false;
        if (isSolid)
            return;
        Array.Clear(_old);
        _lastLength = 0;
        _hasTables = false;
    }

    private protected override void Decode(long limit)
    {
        while (Position < limit)
        {
            if (_bits.Taken >= _blockEnd)
            {
                if (_isLastBlock)
                {
                    IsEnded = true;
                    return;
                }

                ReadBlock();
                continue;
            }

            _feed.Ensure(64);
            int symbol = DecodeRun(limit);
            if (symbol == 256)
                ReadFilter();
        }
    }

    // Decodes as long as the buffer has enough bytes; gives the symbol it stopped at when that is not a byte or a match.
    private int DecodeRun(long limit)
    {
        byte[] buffer = _feed.Buffer,
            window = Window;
        int mask = window.Length - 1,
            at = _bits.At,
            end = (int)Math.Min((_feed.End - SymbolBytes) * 8L, at + _blockEnd - _bits.Taken),
            symbol = -1;
        while (at < end && Position < limit)
        {
            ulong bits = RarBits.Peek(buffer, at);
            int start = at;
            symbol = _main.Decode(bits, ref at);
            if (symbol < 256)
            {
                window[(int)Position & mask] = (byte)symbol;
                Position++;
                continue;
            }

            if (symbol == 256)
                break;
            long distance;
            int length;
            if (symbol == 257)
            {
                if (_lastLength != 0)
                    CopyMatch(_old[0], _lastLength);
                continue;
            }

            if (symbol < 262)
            {
                int index = symbol - 258;
                distance = _old[index];
                for (; index > 0; index--)
                    _old[index] = _old[index - 1];
                _old[0] = distance;
                int slot = _repeat.Decode(bits << (at - start), ref at);
                length = Length(slot, buffer, ref at);
            }
            else
            {
                length = Length(symbol - 262, buffer, ref at);
                distance = Distance(buffer, ref at);
                length +=
                    distance > 0x40000 ? 3
                    : distance > 0x2000 ? 2
                    : distance > 0x100 ? 1
                    : 0;
                (_old[3], _old[2], _old[1], _old[0]) = (_old[2], _old[1], _old[0], distance);
            }

            _lastLength = length;
            CopyMatch(distance, length);
        }

        _bits.MoveTo(at);
        return symbol;
    }

    private static int Length(int slot, byte[] buffer, ref int at)
    {
        if (slot < 8)
            return slot + 2;
        int count = (slot / 4) - 1,
            extra = (int)(RarBits.Peek(buffer, at) >> (64 - count));
        at += count;
        return 2 + ((4 | (slot & 3)) << count) + extra;
    }

    private long Distance(byte[] buffer, ref int at)
    {
        int slot = _distance.Decode(RarBits.Peek(buffer, at), ref at);
        if (slot < 4)
            return slot + 1;
        int count = (slot / 2) - 1;
        long distance = 1 + ((2L | (uint)(slot & 1)) << count);
        ulong bits = RarBits.Peek(buffer, at);
        if (count < 4)
        {
            at += count;
            return distance + (long)(bits >> (64 - count));
        }

        if (count > 4)
        {
            at += count - 4;
            distance += (long)(bits >> (68 - count)) << 4;
            bits <<= count - 4;
        }

        return distance + _low.Decode(bits, ref at);
    }

    private void ReadBlock()
    {
        _bits.Align();
        int flags = (int)_bits.Read(8),
            sum = (int)_bits.Read(8),
            bytes = ((flags >> 3) & 3) + 1;
        if (bytes == 4)
            throw Damaged();
        int size = 0,
            check = 0x5A ^ flags;
        for (int i = 0; i < bytes; i++)
        {
            int part = (int)_bits.Read(8);
            size |= part << (8 * i);
            check ^= part;
        }

        if (check != sum)
            throw Damaged();
        _feed.Check();
        _isLastBlock = (flags & 0x40) != 0;
        _blockEnd = _bits.Taken + ((size - 1L) * 8) + (flags & 7) + 1;
        if ((flags & 0x80) != 0)
            ReadTables();
        else if (!_hasTables)
            throw Damaged();
    }

    private void ReadTables()
    {
        Span<byte> lengths = stackalloc byte[MainSymbols + DistanceSymbols + LowSymbols + RepeatSymbols];
        RarTables.ReadLengths(_bits, lengths[..LengthSymbols]);
        var code = new RarCode();
        code.Build(lengths[..LengthSymbols]);
        lengths.Clear();
        RarTables.ReadCodes(_bits, code, lengths, isAdded: false);
        if (_bits.Taken > _blockEnd)
            throw Damaged();
        _main.Build(lengths[..MainSymbols]);
        lengths = lengths[MainSymbols..];
        _distance.Build(lengths[..DistanceSymbols]);
        lengths = lengths[DistanceSymbols..];
        _low.Build(lengths[..LowSymbols]);
        _repeat.Build(lengths[LowSymbols..]);
        _hasTables = true;
    }

    private void ReadFilter()
    {
        uint start = Number(),
            length = Number();
        int kind = (int)_bits.Read(3);
        _feed.Check();
        if (length is < 4 or > MaxFilterLength || kind > 3)
            throw RarFilter.Damaged();
        int channels = kind == 0 ? (int)_bits.Read(5) + 1 : 0;
        AddFilter(new RarFilter((RarFilterKind)kind, Position + start, (int)length, channels, IsRepeated: true));

        uint Number()
        {
            int bytes = (int)_bits.Read(2) + 1;
            uint value = 0;
            for (int i = 0; i < bytes; i++)
                value |= _bits.Read(8) << (8 * i);
            return value;
        }
    }

    private static MalformedFileException Damaged() => new("A block of the RAR data is damaged.");
}
