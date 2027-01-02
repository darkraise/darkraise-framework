using System.Buffers.Binary;
using Darkraise.Archives.Compression;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Archives.Rar;

/// <summary>
/// Decodes the data of RAR 2.9 to 4, after <c>archive_read_support_format_rar.c</c> of libarchive (BSD; Andres Mejia). It
/// has two kinds of blocks: matches in a dictionary of 4 MiB, and PPMd.
/// </summary>
internal sealed class Rar4Decoder(long maxMemory) : RarDecoder(WindowBytes)
{
    private const int WindowBytes = 1 << 22;
    private const int MainSymbols = 299;
    private const int DistanceSymbols = 60;
    private const int LowSymbols = 17;
    private const int LengthSymbols = 28;
    private const int CodeSymbols = 20;
    private const int MaxFilterBytes = 0x3C000;
    private const int MaxPrograms = 1024;

    /// <summary>More than the bytes of one symbol and what belongs to it.</summary>
    private const int SymbolBytes = 24;

    private static readonly byte[] s_shortBits = [2, 2, 3, 4, 5, 6, 6, 6];
    private static readonly byte[] s_shortBases = [0, 4, 8, 16, 32, 64, 128, 192];
    private static readonly byte[] s_distanceBits = new byte[DistanceSymbols];
    private static readonly int[] s_distanceBases = new int[DistanceSymbols];

    private readonly byte[] _lengths = new byte[MainSymbols + DistanceSymbols + LowSymbols + LengthSymbols];
    private readonly RarCode _main = new();
    private readonly RarCode _distance = new();
    private readonly RarCode _low = new();
    private readonly RarCode _length = new();
    private readonly int[] _old = new int[4];
    private readonly List<FilterProgram> _programs = [];
    private ByteFeed _feed = null!;
    private RarBits _bits = null!;
    private PpmdRange _range = null!;
    private Ppmd7Model? _model;
    private bool _isModelStarted;
    private int _escape;
    private bool _isPpmd;
    private bool _needsTables;
    private int _lastDistance;
    private int _lastLength;
    private int _lastLow;
    private int _lowRepeats;
    private int _lastProgram;

    static Rar4Decoder()
    {
        int distance = 0;
        for (int i = 0; i < DistanceSymbols; i++)
        {
            int bits =
                i < 4 ? 0
                : i < 36 ? (i / 2) - 1
                : i < 48 ? 16
                : 18;
            s_distanceBits[i] = (byte)bits;
            s_distanceBases[i] = distance;
            distance += 1 << bits;
        }
    }

    private protected override void Begin(ByteFeed feed, bool isSolid)
    {
        (_feed, _bits, _range) = (feed, new RarBits(feed), new PpmdRange(feed, isRar: true));
        if (isSolid)
            return;
        Array.Clear(_old);
        Array.Clear(_lengths);
        _programs.Clear();
        _lastDistance = _lastLength = _lastProgram = 0;
        _escape = 2;
        _isModelStarted = _isPpmd = false;
        _needsTables = true;
    }

    private protected override void Decode(long limit)
    {
        while (Position < limit && !IsEnded)
        {
            if (_needsTables)
                ReadTables();
            if (_isPpmd)
                DecodePpmd(limit);
            else
                DecodeMatches(limit);
        }
    }

    // A solid archive says behind the last byte of a file whether the next one starts with tables.
    private protected override void Finish()
    {
        if (_needsTables || _feed.IsAtEnd)
            return;
        if (_isPpmd)
        {
            if (_model!.Decode(_range) == _escape)
                _needsTables = _model.Decode(_range) is 0 or 2;
            return;
        }

        if (_bits.Read(_main) == 256)
            EndBlock();
    }

    private void EndBlock()
    {
        if (_bits.Read(1) != 0)
        {
            _needsTables = true;
            return;
        }

        _needsTables = _bits.Read(1) != 0;
        IsEnded = true;
    }

    private void DecodeMatches(long limit)
    {
        while (Position < limit && !_needsTables && !IsEnded)
        {
            _feed.Ensure(64);
            switch (DecodeRun(limit))
            {
                case 256:
                    EndBlock();
                    break;
                case 257:
                    ReadFilter(() => (byte)_bits.Read(8));
                    break;
            }
        }
    }

    // Decodes as long as the buffer has enough bytes; gives the symbol it stopped at when that is not a byte or a match.
    private int DecodeRun(long limit)
    {
        byte[] buffer = _feed.Buffer,
            window = Window;
        int at = _bits.At,
            end = (_feed.End - SymbolBytes) * 8,
            symbol = -1;
        while (at < end && Position < limit)
        {
            ulong bits = RarBits.Peek(buffer, at);
            int start = at;
            symbol = _main.Decode(bits, ref at);
            if (symbol < 256)
            {
                window[(int)Position & (WindowBytes - 1)] = (byte)symbol;
                Position++;
                continue;
            }

            if (symbol is 256 or 257)
                break;
            bits <<= at - start;
            int distance,
                length;
            if (symbol == 258)
            {
                if (_lastLength != 0)
                    CopyMatch(_lastDistance, _lastLength);
                continue;
            }

            if (symbol <= 262)
            {
                int index = symbol - 259,
                    before = at;
                distance = _old[index];
                for (; index > 0; index--)
                    _old[index] = _old[index - 1];
                int slot = _length.Decode(bits, ref at);
                length = 2 + Length(slot, bits << (at - before), ref at);
            }
            else
            {
                if (symbol <= 270)
                {
                    int count = s_shortBits[symbol - 263];
                    distance = s_shortBases[symbol - 263] + 1 + (int)(bits >> (64 - count));
                    at += count;
                    length = 2;
                }
                else
                {
                    length = 3 + Length(symbol - 271, bits, ref at);
                    distance = Distance(buffer, ref at);
                    length +=
                        distance >= 0x40000 ? 2
                        : distance >= 0x2000 ? 1
                        : 0;
                }

                (_old[3], _old[2], _old[1]) = (_old[2], _old[1], _old[0]);
            }

            _old[0] = _lastDistance = distance;
            _lastLength = length;
            CopyMatch(distance, length);
        }

        _bits.MoveTo(at);
        return symbol;
    }

    private static int Length(int slot, ulong bits, ref int at)
    {
        if (slot < 8)
            return slot;
        int count = (slot / 4) - 1;
        at += count;
        return ((4 | (slot & 3)) << count) + (int)(bits >> (64 - count));
    }

    private int Distance(byte[] buffer, ref int at)
    {
        int slot = _distance.Decode(RarBits.Peek(buffer, at), ref at),
            count = s_distanceBits[slot],
            distance = s_distanceBases[slot] + 1;
        if (count == 0)
            return distance;
        ulong bits = RarBits.Peek(buffer, at);
        if (slot <= 9)
        {
            at += count;
            return distance + (int)(bits >> (64 - count));
        }

        if (count > 4)
        {
            at += count - 4;
            distance += (int)(bits >> (68 - count)) << 4;
            bits <<= count - 4;
        }

        if (_lowRepeats > 0)
        {
            _lowRepeats--;
            return distance + _lastLow;
        }

        int low = _low.Decode(bits, ref at);
        if (low == 16)
            _lowRepeats = 15;
        else
            _lastLow = low;
        return distance + _lastLow;
    }

    private void DecodePpmd(long limit)
    {
        Ppmd7Model model = _model!;
        while (Position < limit)
        {
            int symbol = Next();
            if (symbol != _escape)
            {
                Write(symbol);
                continue;
            }

            switch (Next())
            {
                case 0:
                    _needsTables = true;
                    return;
                case 2:
                    _needsTables = IsEnded = true;
                    return;
                case 3:
                    ReadFilter(() => (byte)Next());
                    break;
                case 4:
                {
                    int distance = (Next() << 16) | (Next() << 8) | Next();
                    CopyMatch(distance + 2, Next() + 32);
                    break;
                }

                case 5:
                    CopyMatch(1, Next() + 4);
                    break;
                default:
                    Write(symbol);
                    break;
            }
        }

        void Write(int symbol)
        {
            Window[(int)Position & (WindowBytes - 1)] = (byte)symbol;
            Position++;
        }

        int Next()
        {
            int symbol = model.Decode(_range);
            return symbol >= 0 ? symbol : throw new MalformedFileException("The PPMd data of the RAR archive ends too early.");
        }
    }

    private void ReadTables()
    {
        _bits.Align();
        _needsTables = false;
        _isPpmd = _bits.Read(1) != 0;
        if (_isPpmd)
        {
            StartPpmd();
            return;
        }

        _lastLow = _lowRepeats = 0;
        if (_bits.Read(1) == 0)
            Array.Clear(_lengths);
        Span<byte> first = stackalloc byte[CodeSymbols];
        RarTables.ReadLengths(_bits, first);
        var code = new RarCode();
        code.Build(first);
        RarTables.ReadCodes(_bits, code, _lengths, isAdded: true);
        _feed.Check();
        ReadOnlySpan<byte> lengths = _lengths;
        _main.Build(lengths[..MainSymbols]);
        lengths = lengths[MainSymbols..];
        _distance.Build(lengths[..DistanceSymbols]);
        lengths = lengths[DistanceSymbols..];
        _low.Build(lengths[..LowSymbols]);
        _length.Build(lengths[LowSymbols..]);
    }

    private void StartPpmd()
    {
        int flags = (int)_bits.Read(7);
        long memory = 0;
        if ((flags & 0x20) != 0)
            memory = new DictionaryBudget(maxMemory).Take((_bits.Read(8) + 1L) << 20);
        if ((flags & 0x40) != 0)
            _escape = (int)_bits.Read(8);
        _feed.Check();
        if (memory > 0)
        {
            int order = (flags & 0x1F) + 1;
            if (order > 16)
                order = 16 + ((order - 16) * 3);
            if (order == 1)
                throw new MalformedFileException("The RAR data has a PPMd block without an order.");
            _model ??= new Ppmd7Model((uint)memory);
            if (_model.Size != (int)memory)
                _model.Resize((uint)memory, maxMemory);
            _model.Start(order);
            _isModelStarted = true;
        }
        else if (!_isModelStarted)
        {
            throw new MalformedFileException("The RAR data has a PPMd block that goes on with nothing.");
        }

        _range.Start();
    }

    private void ReadFilter(Func<byte> next)
    {
        int flags = next(),
            length = (flags & 7) + 1;
        if (length == 7)
            length = next() + 7;
        else if (length == 8)
            length = (next() << 8) | next();
        byte[] code = new byte[length + 8];
        for (int i = 0; i < length; i++)
            code[i] = next();
        _feed.Check();
        var reader = new FilterReader(code, length);

        int index = _lastProgram;
        if ((flags & 0x80) != 0)
        {
            index = (int)reader.Number();
            if (index-- == 0)
            {
                DropFilters();
                _programs.Clear();
                index = 0;
            }

            if ((uint)index > (uint)_programs.Count)
                throw RarFilter.Damaged();
            _lastProgram = index;
        }

        FilterProgram? program = index < _programs.Count ? _programs[index] : null;
        long start = Position + reader.Number() + ((flags & 0x40) != 0 ? 258 : 0);
        uint size = (flags & 0x20) != 0 ? reader.Number() : program?.LastLength ?? 0;
        Span<uint> registers = [0, 0, 0, 0, size, 0, 0];
        if ((flags & 0x10) != 0)
        {
            int mask = reader.Bits(7);
            for (int i = 0; i < registers.Length; i++)
            {
                if ((mask & (1 << i)) != 0)
                    registers[i] = reader.Number();
            }
        }

        if (program is null)
        {
            if (_programs.Count == MaxPrograms)
                throw RarFilter.Damaged();
            uint count = reader.Number();
            if (count is 0 or > 0x10000)
                throw RarFilter.Damaged();
            byte[] bytes = new byte[Math.Min(count, code.Length)];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = (byte)reader.Bits(8);
            if (count > code.Length)
                throw RarFilter.Damaged();
            _programs.Add(program = new FilterProgram(KindOf(bytes)));
        }

        program.LastLength = size;
        if (reader.IsBeyond || registers[4] != size || size is 0 or > MaxFilterBytes)
            throw RarFilter.Damaged();
        AddFilter(FilterOf(program.Kind, start, (int)size, registers));
    }

    private static RarFilter FilterOf(RarFilterKind kind, long start, int size, ReadOnlySpan<uint> registers)
    {
        (uint channels, uint red) = (registers[0], registers[1]);
        bool isPossible = kind switch
        {
            RarFilterKind.Delta or RarFilterKind.Audio => channels is > 0 and <= 128 && size <= MaxFilterBytes / 2,
            RarFilterKind.Rgb => channels > 3 && channels <= size && red <= 2 && size <= MaxFilterBytes / 2,
            _ => true,
        };
        return isPossible ? new RarFilter(kind, start, size, (int)channels, (int)red) : throw RarFilter.Damaged();
    }

    // A filter comes as a program for a small machine. Archives only ever hold the ones of WinRAR itself, which are told
    // by their length and their checksum.
    private static RarFilterKind KindOf(byte[] program) =>
        (program.Length, Crc32.Compute(program)) switch
        {
            (0x1D, 0x0E06077D) => RarFilterKind.Delta,
            (0x35, 0xAD576887) => RarFilterKind.Calls,
            (0x39, 0x3CD7E57E) => RarFilterKind.CallsAndJumps,
            (0x95, 0x1C2C5DC8) => RarFilterKind.Rgb,
            (0xD8, 0xBC85E701) => RarFilterKind.Audio,
            _ => throw new UnsupportedFormatException("The RAR data has a filter program that is not known."),
        };

    private sealed class FilterProgram(RarFilterKind kind)
    {
        internal RarFilterKind Kind { get; } = kind;

        internal uint LastLength { get; set; }
    }

    /// <summary>Reads the bits of a filter's description, which has zeros behind it.</summary>
    private ref struct FilterReader(byte[] data, int length)
    {
        private int _at;

        internal readonly bool IsBeyond => _at > length * 8;

        internal int Bits(int count)
        {
            if (_at > length * 8)
                return 0;
            uint word = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(_at >> 3)) << (_at & 7);
            _at += count;
            return (int)(word >> (32 - count));
        }

        internal uint Number()
        {
            switch (Bits(2))
            {
                case 0:
                    return (uint)Bits(4);
                case 1:
                    int value = Bits(8);
                    return value >= 16 ? (uint)value : 0xFFFFFF00 | (uint)(value << 4) | (uint)Bits(4);
                case 2:
                    return (uint)Bits(16);
                default:
                    return ((uint)Bits(16) << 16) | (uint)Bits(16);
            }
        }
    }
}
