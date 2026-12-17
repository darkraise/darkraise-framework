// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_ans.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// JPEG XL entropy decoding (ISO/IEC 18181-1 Annex C) as the ICC stream uses it: LZ77 parameters, a clustered context
// map, prefix-coded (Brotli-style) or ANS histograms, and hybrid integer configs, followed by the symbol stream. The
// structure follows libjxl 0.11.2 (lib/jxl/dec_ans.cc, ans_common.cc, dec_huffman.cc, dec_context_map.cc). An LZ77
// distance reaching before the first decoded value is clamped to the values decoded, as libjxl does (dec_ans.h), so a
// copy at the start reads zeros; no special distances apply, as in the ICC stream.
internal sealed class JxlEntropyDecoder
{
    private const int LogTabSize = 12;
    private const int TabSize = 1 << LogTabSize;
    private const uint Signature = 0x13;
    private const int PrefixMaxBits = 15;
    private const int AnsMaxAlphabetLog = 8;
    private const int MaxClusters = 256;
    private const int WindowSize = 1 << 20;
    private const int RleLogCount = LogTabSize + 1;

    // The static prefix code of ANS histogram log-counts, indexed by 7 peeked bits: (length, value).
    private static readonly byte[] LogCountCode =
    [
        3,
        10,
        7,
        12,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
        3,
        10,
        5,
        0,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
        3,
        10,
        6,
        11,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
        3,
        10,
        5,
        0,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
        3,
        10,
        7,
        13,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
        3,
        10,
        5,
        0,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
        3,
        10,
        6,
        11,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
        3,
        10,
        5,
        0,
        3,
        7,
        4,
        3,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        5,
        3,
        10,
        4,
        4,
        3,
        7,
        4,
        1,
        3,
        6,
        3,
        8,
        3,
        9,
        4,
        2,
    ];

    // The static prefix code of the code-length code lengths, indexed by 4 peeked bits: (length, value).
    private static readonly byte[] CodeLengthCodeLengthCode =
    [
        2,
        0,
        2,
        4,
        2,
        3,
        3,
        2,
        2,
        0,
        2,
        4,
        2,
        3,
        4,
        1,
        2,
        0,
        2,
        4,
        2,
        3,
        3,
        2,
        2,
        0,
        2,
        4,
        2,
        3,
        4,
        5,
    ];

    private static readonly byte[] CodeLengthCodeOrder = [1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    private readonly JxlBitReader _reader;
    private readonly byte[] _contextMap;
    private readonly HybridConfig[] _configs;
    private readonly PrefixCode[]? _prefixCodes;
    private readonly AliasEntry[][]? _aliasTables;
    private readonly int _logEntrySize;
    private readonly bool _lz77;
    private readonly uint _lz77MinSymbol;
    private readonly uint _lz77MinLength;
    private readonly HybridConfig _lz77Length;
    private readonly int _lz77Cluster;
    private readonly long _maxSymbols;
    private uint _state;
    private uint[] _window = [];
    private long _decoded;
    private long _toCopy;
    private long _copyFrom;
    private long _symbols;

    private JxlEntropyDecoder(JxlBitReader reader, int contexts, long maxSymbols, bool disallowLz77)
    {
        _reader = reader;
        _maxSymbols = maxSymbols;
        _lz77 = reader.ReadBool();
        if (_lz77)
        {
            if (disallowLz77)
            {
                throw new MalformedFileException("A JPEG XL context map uses LZ77 where it is not allowed.");
            }

            _lz77MinSymbol = reader.ReadU32(JxlU32.Val(224), JxlU32.Val(512), JxlU32.Val(4096), JxlU32.BitsOffset(15, 8));
            _lz77MinLength = reader.ReadU32(JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(2, 5), JxlU32.BitsOffset(8, 9));
            _lz77Length = ReadConfig(reader, 8);
            contexts++;
            _window = new uint[1024];
        }

        _contextMap = new byte[contexts];
        int clusters = contexts > 1 ? ReadContextMap(reader, _contextMap, maxSymbols) : 1;
        _lz77Cluster = _contextMap[^1];

        bool usePrefix = reader.ReadBool();
        int logAlphaSize = usePrefix ? PrefixMaxBits : (int)reader.ReadBits(2) + 5;
        _configs = new HybridConfig[clusters];
        for (int i = 0; i < clusters; i++)
        {
            _configs[i] = ReadConfig(reader, logAlphaSize);
        }

        if (usePrefix)
        {
            var sizes = new int[clusters];
            for (int i = 0; i < clusters; i++)
            {
                sizes[i] = ReadVarLenUint16(reader) + 1;
            }

            _prefixCodes = new PrefixCode[clusters];
            for (int i = 0; i < clusters; i++)
            {
                _prefixCodes[i] = sizes[i] > 1 ? ReadPrefixCode(reader, sizes[i]) : PrefixCode.Single(0);
            }

            _state = Signature << 16;
        }
        else
        {
            _logEntrySize = LogTabSize - logAlphaSize;
            _aliasTables = new AliasEntry[clusters][];
            for (int i = 0; i < clusters; i++)
            {
                int[] counts = ReadHistogram(reader);
                if (counts.Length > 1 << logAlphaSize)
                {
                    throw new MalformedFileException($"A JPEG XL histogram has {counts.Length} symbols, more than its alphabet.");
                }

                _aliasTables[i] = BuildAliasTable(counts, logAlphaSize);
            }

            _state = reader.ReadBits(32);
            if (_state < 1u << 16)
            {
                throw new MalformedFileException($"The JPEG XL ANS state 0x{_state:X} is out of range.");
            }
        }
    }

    // maxSymbols caps the values the stream gives, the context map's included.
    public static JxlEntropyDecoder Read(JxlBitReader reader, int contexts, long maxSymbols)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfLessThan(contexts, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(contexts, MaxClusters);
        ArgumentOutOfRangeException.ThrowIfNegative(maxSymbols);
        return new JxlEntropyDecoder(reader, contexts, maxSymbols, disallowLz77: false);
    }

    public uint ReadHybridUint(int context)
    {
        if ((uint)context >= (uint)(_contextMap.Length - (_lz77 ? 1 : 0)))
        {
            throw new ArgumentOutOfRangeException(nameof(context));
        }

        if (++_symbols > _maxSymbols)
        {
            throw new ImageLimitExceededException($"The JPEG XL entropy stream holds more than {_maxSymbols} values.");
        }

        if (_lz77 && _toCopy > 0)
        {
            return CopyOne();
        }

        int cluster = _contextMap[context];
        uint token = ReadSymbol(cluster);
        if (_lz77 && token >= _lz77MinSymbol)
        {
            _toCopy = ReadHybrid(_lz77Length, token - _lz77MinSymbol) + (long)_lz77MinLength;
            uint distanceToken = ReadSymbol(_lz77Cluster);
            long distance = ReadHybrid(_configs[_lz77Cluster], distanceToken) + 1L;
            _copyFrom = _decoded - Math.Min(Math.Min(distance, _decoded), WindowSize);
            return CopyOne();
        }

        uint value = ReadHybrid(_configs[cluster], token);
        if (_lz77)
        {
            Remember(value);
        }

        return value;
    }

    // The ANS state returns to its initial value once every symbol is read.
    public void CheckFinalState()
    {
        if (_state != Signature << 16)
        {
            throw new MalformedFileException($"The JPEG XL ANS stream ends in state 0x{_state:X}, not 0x130000.");
        }
    }

    private uint CopyOne()
    {
        uint value = _window[_copyFrom++ & (_window.Length - 1)];
        _toCopy--;
        Remember(value);
        return value;
    }

    private void Remember(uint value)
    {
        if (_decoded == _window.Length && _window.Length < WindowSize)
        {
            Array.Resize(ref _window, _window.Length * 2);
        }

        _window[_decoded++ & (_window.Length - 1)] = value;
    }

    private uint ReadSymbol(int cluster)
    {
        if (_prefixCodes is not null)
        {
            return (uint)_prefixCodes[cluster].Decode(_reader);
        }

        var table = _aliasTables![cluster];
        int res = (int)(_state & (TabSize - 1));
        var entry = table[res >> _logEntrySize];
        int position = res & ((1 << _logEntrySize) - 1);
        bool right = position >= entry.Cutoff;
        uint symbol = right ? entry.RightValue : (uint)(res >> _logEntrySize);
        uint offset = (uint)((right ? entry.RightOffset : 0) + position);
        uint frequency = right ? entry.RightFrequency : entry.Frequency;
        _state = frequency * (_state >> LogTabSize) + offset;
        if (_state < 1u << 16)
        {
            _state = (_state << 16) | _reader.ReadBits(16);
        }

        return symbol;
    }

    private uint ReadHybrid(HybridConfig config, uint token)
    {
        if (token < config.SplitToken)
        {
            return token;
        }

        int inToken = config.Msb + config.Lsb;
        int bits = (int)((config.SplitExponent - inToken + ((token - config.SplitToken) >> inToken)) & 31);
        uint low = token & ((1u << config.Lsb) - 1);
        token >>= config.Lsb;
        ulong extra = _reader.ReadBits(bits);
        ulong high = (1UL << config.Msb) | (token & ((1u << config.Msb) - 1));
        return (uint)((((high << bits) | extra) << config.Lsb) | low);
    }

    private static HybridConfig ReadConfig(JxlBitReader reader, int logAlphaSize)
    {
        int split = (int)reader.ReadBits(JxlBitReader.CeilLog2Nonzero((uint)logAlphaSize + 1));
        int msb = 0;
        int lsb = 0;
        if (split != logAlphaSize)
        {
            msb = (int)reader.ReadBits(JxlBitReader.CeilLog2Nonzero((uint)split + 1));
            if (msb > split)
            {
                throw new MalformedFileException("A JPEG XL hybrid integer config has more token bits than its split.");
            }

            lsb = (int)reader.ReadBits(JxlBitReader.CeilLog2Nonzero((uint)(split - msb + 1)));
        }

        if (msb + lsb > split)
        {
            throw new MalformedFileException("A JPEG XL hybrid integer config has more token bits than its split.");
        }

        return new HybridConfig(split, msb, lsb);
    }

    private static int ReadContextMap(JxlBitReader reader, byte[] map, long maxSymbols)
    {
        if (reader.ReadBool())
        {
            int bits = (int)reader.ReadBits(2);
            for (int i = 0; i < map.Length; i++)
            {
                map[i] = (byte)reader.ReadBits(bits);
            }
        }
        else
        {
            bool moveToFront = reader.ReadBool();
            var inner = new JxlEntropyDecoder(reader, 1, maxSymbols, disallowLz77: map.Length <= 2);
            for (int i = 0; i < map.Length; i++)
            {
                uint cluster = inner.ReadHybridUint(0);
                if (cluster >= MaxClusters)
                {
                    throw new MalformedFileException($"A JPEG XL context map names cluster {cluster}.");
                }

                map[i] = (byte)cluster;
            }

            inner.CheckFinalState();
            if (moveToFront)
            {
                InverseMoveToFront(map);
            }
        }

        int clusters = map.Max() + 1;
        var seen = new bool[clusters];
        foreach (byte cluster in map)
        {
            seen[cluster] = true;
        }

        return Array.TrueForAll(seen, s => s)
            ? clusters
            : throw new MalformedFileException("A JPEG XL context map leaves a cluster unused.");
    }

    private static void InverseMoveToFront(byte[] values)
    {
        var order = new byte[256];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = (byte)i;
        }

        for (int i = 0; i < values.Length; i++)
        {
            int index = values[i];
            byte value = order[index];
            values[i] = value;
            Array.Copy(order, 0, order, 1, index);
            order[0] = value;
        }
    }

    private static int ReadVarLenUint8(JxlBitReader reader) => ReadVarLen(reader, 3);

    private static int ReadVarLenUint16(JxlBitReader reader) => ReadVarLen(reader, 4);

    private static int ReadVarLen(JxlBitReader reader, int lengthBits)
    {
        if (!reader.ReadBool())
        {
            return 0;
        }

        int bits = (int)reader.ReadBits(lengthBits);
        return bits == 0 ? 1 : (int)reader.ReadBits(bits) + (1 << bits);
    }

    private static int[] ReadHistogram(JxlBitReader reader)
    {
        if (reader.ReadBool())
        {
            int count = (int)reader.ReadBits(1) + 1;
            int first = ReadVarLenUint8(reader);
            int second = count == 2 ? ReadVarLenUint8(reader) : first;
            var simple = new int[Math.Max(first, second) + 1];
            if (count == 1)
            {
                simple[first] = TabSize;
            }
            else
            {
                if (first == second)
                {
                    throw new MalformedFileException("A JPEG XL histogram names one symbol twice.");
                }

                simple[first] = (int)reader.ReadBits(LogTabSize);
                simple[second] = TabSize - simple[first];
            }

            return simple;
        }

        if (reader.ReadBool())
        {
            int size = ReadVarLenUint8(reader) + 1;
            var flat = new int[size];
            for (int i = 0; i < size; i++)
            {
                flat[i] = TabSize / size + (i < TabSize % size ? 1 : 0);
            }

            return flat;
        }

        int log = 0;
        while (log < 3 && reader.ReadBool())
        {
            log++;
        }

        int shift = (int)((reader.ReadBits(log) | (1u << log)) - 1);
        if (shift > LogTabSize + 1)
        {
            throw new MalformedFileException($"A JPEG XL histogram has the shift {shift}.");
        }

        int length = ReadVarLenUint8(reader) + 3;
        var counts = new int[length];
        var logCounts = new int[length];
        var same = new int[length];
        int omitLog = -1;
        int omitAt = -1;
        for (int i = 0; i < length; i++)
        {
            logCounts[i] = reader.ReadTableCode(LogCountCode, 7);
            if (logCounts[i] == RleLogCount)
            {
                int run = ReadVarLenUint8(reader);
                same[i] = run + 5;
                i += run + 3;
                continue;
            }

            if (logCounts[i] > omitLog)
            {
                omitLog = logCounts[i];
                omitAt = i;
            }
        }

        if (omitAt < 0)
        {
            throw new MalformedFileException("A JPEG XL histogram has no symbol to derive.");
        }

        int total = 0;
        int previous = 0;
        int repeat = 0;
        for (int i = 0; i < length; i++)
        {
            if (same[i] != 0)
            {
                repeat = same[i] - 1;
                previous = i > 0 ? counts[i - 1] : 0;
            }

            if (repeat > 0)
            {
                counts[i] = previous;
                repeat--;
            }
            else
            {
                int code = logCounts[i];
                if (i == omitAt || code == 0)
                {
                    continue;
                }

                if (code == 1)
                {
                    counts[i] = 1;
                }
                else
                {
                    int precision = Math.Clamp(shift - ((LogTabSize - (code - 1)) >> 1), 0, code - 1);
                    counts[i] = (1 << (code - 1)) + ((int)reader.ReadBits(precision) << (code - 1 - precision));
                }
            }

            total += counts[i];
        }

        counts[omitAt] = TabSize - total;
        return counts[omitAt] > 0
            ? counts
            : throw new MalformedFileException("A JPEG XL histogram's counts pass the table size.");
    }

    // The alias table of ISO/IEC 18181-1 C.2.4 (libjxl InitAliasTable): each of the 2^logAlphaSize buckets holds the
    // slots of its own symbol below Cutoff and of RightValue from Cutoff on.
    private static AliasEntry[] BuildAliasTable(int[] counts, int logAlphaSize)
    {
        int size = counts.Length;
        while (size > 0 && counts[size - 1] == 0)
        {
            size--;
        }

        int[] distribution = size == 0 ? [TabSize] : counts[..size];
        int tableSize = 1 << logAlphaSize;
        int entrySize = TabSize >> logAlphaSize;
        if (distribution.Length > tableSize || distribution.Sum() != TabSize)
        {
            throw new MalformedFileException("A JPEG XL histogram does not fit its alias table.");
        }

        var table = new AliasEntry[tableSize];
        int single = Array.IndexOf(distribution, TabSize);
        if (single >= 0)
        {
            for (int i = 0; i < tableSize; i++)
            {
                table[i] = new AliasEntry(0, (uint)single, 0, entrySize * i, TabSize);
            }

            return table;
        }

        var cutoffs = new int[tableSize];
        var rightValues = new int[tableSize];
        var rightOffsets = new int[tableSize];
        var underfull = new Stack<int>();
        var overfull = new Stack<int>();
        for (int i = 0; i < tableSize; i++)
        {
            cutoffs[i] = i < distribution.Length ? distribution[i] : 0;
            if (cutoffs[i] > entrySize)
            {
                overfull.Push(i);
            }
            else if (cutoffs[i] < entrySize)
            {
                underfull.Push(i);
            }
        }

        while (overfull.TryPop(out int over))
        {
            if (!underfull.TryPop(out int under))
            {
                throw new MalformedFileException("A JPEG XL histogram does not fit its alias table.");
            }

            cutoffs[over] -= entrySize - cutoffs[under];
            rightValues[under] = over;
            rightOffsets[under] = cutoffs[over];
            if (cutoffs[over] < entrySize)
            {
                underfull.Push(over);
            }
            else if (cutoffs[over] > entrySize)
            {
                overfull.Push(over);
            }
        }

        for (int i = 0; i < tableSize; i++)
        {
            int cutoff;
            int rightValue;
            int rightOffset;
            if (cutoffs[i] == entrySize)
            {
                (cutoff, rightValue, rightOffset) = (0, i, 0);
            }
            else
            {
                (cutoff, rightValue, rightOffset) = (cutoffs[i], rightValues[i], rightOffsets[i] - cutoffs[i]);
            }

            int frequency = i < distribution.Length ? distribution[i] : 0;
            int rightFrequency = rightValue < distribution.Length ? distribution[rightValue] : 0;
            table[i] = new AliasEntry(cutoff, (uint)rightValue, (uint)frequency, rightOffset, (uint)rightFrequency);
        }

        return table;
    }

    private static PrefixCode ReadPrefixCode(JxlBitReader reader, int alphabetSize)
    {
        uint kind = reader.ReadBits(2);
        if (kind == 1)
        {
            return ReadSimplePrefixCode(reader, alphabetSize);
        }

        var lengthCodeLengths = new byte[CodeLengthCodeOrder.Length];
        int space = 32;
        int codes = 0;
        for (int i = (int)kind; i < CodeLengthCodeOrder.Length && space > 0; i++)
        {
            byte length = reader.ReadTableCode(CodeLengthCodeLengthCode, 4);
            lengthCodeLengths[CodeLengthCodeOrder[i]] = length;
            if (length != 0)
            {
                space -= 32 >> length;
                codes++;
            }
        }

        if (codes != 1 && space != 0)
        {
            throw new MalformedFileException("A JPEG XL prefix code's code-length code is incomplete.");
        }

        var lengthCode = PrefixCode.FromLengths(lengthCodeLengths);
        var lengths = new byte[alphabetSize];
        int symbol = 0;
        byte previousLength = 8;
        int repeat = 0;
        byte repeatLength = 0;
        int room = 32768;
        while (symbol < alphabetSize && room > 0)
        {
            int code = lengthCode.Decode(reader);
            if (code < 16)
            {
                repeat = 0;
                lengths[symbol++] = (byte)code;
                if (code != 0)
                {
                    previousLength = (byte)code;
                    room -= 32768 >> code;
                }

                continue;
            }

            int extraBits = code - 14;
            byte newLength = code == 16 ? previousLength : (byte)0;
            if (repeatLength != newLength)
            {
                repeat = 0;
                repeatLength = newLength;
            }

            int oldRepeat = repeat;
            if (repeat > 0)
            {
                repeat = (repeat - 2) << extraBits;
            }

            repeat += (int)reader.ReadBits(extraBits) + 3;
            int delta = repeat - oldRepeat;
            if (symbol + delta > alphabetSize)
            {
                throw new MalformedFileException("A JPEG XL prefix code repeats past its alphabet.");
            }

            Array.Fill(lengths, repeatLength, symbol, delta);
            symbol += delta;
            if (repeatLength != 0)
            {
                room -= delta << (15 - repeatLength);
            }
        }

        return room == 0
            ? PrefixCode.FromLengths(lengths)
            : throw new MalformedFileException("A JPEG XL prefix code is incomplete.");
    }

    private static PrefixCode ReadSimplePrefixCode(JxlBitReader reader, int alphabetSize)
    {
        int maxBits = alphabetSize > 1 ? JxlBitReader.CeilLog2Nonzero((uint)alphabetSize) : 0;
        int count = (int)reader.ReadBits(2) + 1;
        var symbols = new int[count];
        for (int i = 0; i < count; i++)
        {
            symbols[i] = (int)reader.ReadBits(maxBits);
            if (symbols[i] >= alphabetSize || Array.IndexOf(symbols, symbols[i], 0, i) >= 0)
            {
                throw new MalformedFileException($"A JPEG XL simple prefix code names the symbol {symbols[i]} wrongly.");
            }
        }

        if (count == 1)
        {
            return PrefixCode.Single(symbols[0]);
        }

        // The lengths of Brotli's simple codes; within one length, the canonical code orders symbols by value.
        byte[] shape = count switch
        {
            2 => [1, 1],
            3 => [1, 2, 2],
            _ => reader.ReadBool() ? [1, 2, 3, 3] : [2, 2, 2, 2],
        };
        var lengths = new byte[alphabetSize];
        for (int i = 0; i < count; i++)
        {
            lengths[symbols[i]] = shape[i];
        }

        return PrefixCode.FromLengths(lengths);
    }

    private readonly record struct HybridConfig(int SplitExponent, int Msb, int Lsb)
    {
        public uint SplitToken => 1u << SplitExponent;
    }

    private readonly record struct AliasEntry(int Cutoff, uint RightValue, uint Frequency, int RightOffset, uint RightFrequency);

    // A canonical prefix code read one bit at a time, the first bit read being the code's most significant.
    private sealed class PrefixCode
    {
        private readonly int _single;
        private readonly int[] _counts = [];
        private readonly int[] _symbols = [];

        private PrefixCode(int single) => _single = single;

        private PrefixCode(int[] counts, int[] symbols)
        {
            _single = -1;
            _counts = counts;
            _symbols = symbols;
        }

        public static PrefixCode Single(int symbol) => new(symbol);

        public static PrefixCode FromLengths(byte[] lengths)
        {
            var counts = new int[PrefixMaxBits + 1];
            int used = 0;
            int last = 0;
            for (int i = 0; i < lengths.Length; i++)
            {
                if (lengths[i] != 0)
                {
                    counts[lengths[i]]++;
                    used++;
                    last = i;
                }
            }

            if (used <= 1)
            {
                return new PrefixCode(last);
            }

            var offsets = new int[PrefixMaxBits + 2];
            for (int length = 1; length <= PrefixMaxBits; length++)
            {
                offsets[length + 1] = offsets[length] + counts[length];
            }

            var symbols = new int[used];
            for (int i = 0; i < lengths.Length; i++)
            {
                if (lengths[i] != 0)
                {
                    symbols[offsets[lengths[i]]++] = i;
                }
            }

            return new PrefixCode(counts, symbols);
        }

        public int Decode(JxlBitReader reader)
        {
            if (_single >= 0)
            {
                return _single;
            }

            int code = 0;
            int first = 0;
            int index = 0;
            for (int length = 1; length <= PrefixMaxBits; length++)
            {
                code |= (int)reader.ReadBits(1);
                int count = _counts[length];
                if (code - count < first)
                {
                    return _symbols[index + (code - first)];
                }

                index += count;
                first = (first + count) << 1;
                code <<= 1;
            }

            throw new MalformedFileException("A JPEG XL prefix code read no symbol in 15 bits.");
        }
    }
}
