// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/dec_ans.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.JpegXl.Bitstream;

// JPEG XL entropy decoding (ISO/IEC 18181-1 Annex C): LZ77 parameters, a clustered context map, prefix-coded
// (Brotli-style) or ANS histograms, and hybrid integer configs (the code, which a modular frame's groups share), then
// a symbol stream read through a JxlEntropyDecoder. The structure follows libjxl 0.11.2 (lib/jxl/dec_ans.cc,
// ans_common.cc, dec_huffman.cc, dec_context_map.cc).
internal sealed class JxlEntropyCode
{
    private const int LogTabSize = 12;
    private const int TabSize = 1 << LogTabSize;
    private const int PrefixMaxBits = 15;
    private const int MaxClusters = 256;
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

    private readonly byte[] _contextMap;
    private readonly int[] _degenerate;

    private JxlEntropyCode(JxlBitReader reader, int contexts, long maxSymbols, bool disallowLz77, Action<long>? charge)
    {
        Lz77 = reader.ReadBool();
        if (Lz77)
        {
            if (disallowLz77)
            {
                throw new MalformedFileException("A JPEG XL context map uses LZ77 where it is not allowed.");
            }

            Lz77MinSymbol = reader.ReadU32(JxlU32.Val(224), JxlU32.Val(512), JxlU32.Val(4096), JxlU32.BitsOffset(15, 8));
            Lz77MinLength = reader.ReadU32(JxlU32.Val(3), JxlU32.Val(4), JxlU32.BitsOffset(2, 5), JxlU32.BitsOffset(8, 9));
            Lz77Length = ReadConfig(reader, 8);
            contexts++;
        }

        charge?.Invoke(contexts);
        _contextMap = new byte[contexts];
        int clusters = contexts > 1 ? ReadContextMap(reader, _contextMap, maxSymbols) : 1;
        Lz77Cluster = _contextMap[^1];
        Contexts = contexts - (Lz77 ? 1 : 0);

        bool usePrefix = reader.ReadBool();
        int logAlphaSize = usePrefix ? PrefixMaxBits : (int)reader.ReadBits(2) + 5;
        Configs = new HybridConfig[clusters];
        for (int i = 0; i < clusters; i++)
        {
            Configs[i] = ReadConfig(reader, logAlphaSize);
        }

        _degenerate = new int[clusters];
        Array.Fill(_degenerate, -1);
        if (usePrefix)
        {
            var sizes = new int[clusters];
            for (int i = 0; i < clusters; i++)
            {
                sizes[i] = ReadVarLenUint16(reader) + 1;
                if (sizes[i] > 1 << PrefixMaxBits)
                {
                    throw new MalformedFileException($"A JPEG XL prefix code has {sizes[i]} symbols, more than 32,768.");
                }

                // The code's lengths and its sorted symbols.
                charge?.Invoke(sizes[i] * 5L);
            }

            PrefixCodes = new PrefixCode[clusters];
            for (int i = 0; i < clusters; i++)
            {
                PrefixCodes[i] = sizes[i] > 1 ? ReadPrefixCode(reader, sizes[i]) : PrefixCode.Single(0);
            }
        }
        else
        {
            LogEntrySize = LogTabSize - logAlphaSize;
            // Each cluster's alias table and the counts it is built from.
            charge?.Invoke((long)clusters << (logAlphaSize + 5));
            AliasTables = new AliasEntry[clusters][];
            for (int i = 0; i < clusters; i++)
            {
                int[] counts = ReadHistogram(reader);
                if (counts.Length > 1 << logAlphaSize)
                {
                    throw new MalformedFileException($"A JPEG XL histogram has {counts.Length} symbols, more than its alphabet.");
                }

                AliasTables[i] = BuildAliasTable(counts, logAlphaSize, out _degenerate[i]);
            }
        }
    }

    // The contexts a symbol may be read in, the LZ77 distance context apart.
    public int Contexts { get; }

    public bool Lz77 { get; }

    internal uint Lz77MinSymbol { get; } = 1u << 20;

    internal uint Lz77MinLength { get; }

    internal HybridConfig Lz77Length { get; }

    internal int Lz77Cluster { get; }

    internal HybridConfig[] Configs { get; }

    internal PrefixCode[]? PrefixCodes { get; }

    internal AliasEntry[][]? AliasTables { get; }

    internal int LogEntrySize { get; }

    // DecodeHistograms: LZ77 parameters, the context map, and one histogram per cluster. maxSymbols caps the values the
    // context map's own stream gives; charge, when given, is told the bytes the context map and the histograms take
    // before each is allocated.
    public static JxlEntropyCode Read(
        JxlBitReader reader,
        int contexts,
        long maxSymbols,
        bool disallowLz77 = false,
        Action<long>? charge = null
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfLessThan(contexts, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(maxSymbols);
        return new JxlEntropyCode(reader, contexts, maxSymbols, disallowLz77, charge);
    }

    public int Cluster(int context) => _contextMap[context];

    // The only symbol an ANS histogram can give (libjxl's degenerate_symbols), or -1; prefix codes have none.
    public int DegenerateSymbol(int cluster) => _degenerate[cluster];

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

    internal static int ReadContextMap(JxlBitReader reader, byte[] map, long maxSymbols)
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
            var inner = JxlEntropyDecoder.Create(Read(reader, 1, maxSymbols, disallowLz77: map.Length <= 2), reader, maxSymbols);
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
    private static AliasEntry[] BuildAliasTable(int[] counts, int logAlphaSize, out int degenerate)
    {
        int size = counts.Length;
        while (size > 0 && counts[size - 1] == 0)
        {
            size--;
        }

        int[] distribution = size == 0 ? [TabSize] : counts[..size];
        degenerate = Array.IndexOf(distribution, TabSize) == distribution.Length - 1 ? distribution.Length - 1 : -1;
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

    internal readonly record struct HybridConfig(int SplitExponent, int Msb, int Lsb)
    {
        public uint SplitToken => 1u << SplitExponent;
    }

    internal readonly record struct AliasEntry(int Cutoff, uint RightValue, uint Frequency, int RightOffset, uint RightFrequency);

    // A canonical prefix code read one bit at a time, the first bit read being the code's most significant.
    internal sealed class PrefixCode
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

        // The one symbol of a code that reads no bits, or -1.
        public int SingleSymbol => _single;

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

// One stream's reader over a JxlEntropyCode (libjxl's ANSSymbolReader): the ANS state, read at creation, and the LZ77
// window. A distance multiplier, the widest channel of a modular stream, turns on the 120 special distances of WebP
// lossless; an LZ77 distance reaching before the first decoded value is clamped to the values decoded, so a copy at the
// start reads zeros.
internal sealed class JxlEntropyDecoder
{
    private const int LogTabSize = 12;
    private const int TabSize = 1 << LogTabSize;
    private const uint Signature = 0x13;
    private const int WindowSize = 1 << 20;
    private const int NumSpecialDistances = 120;

    // kSpecialDistances (dec_ans.h): (x, y) offsets of the WebP lossless distance codes.
    internal static ReadOnlySpan<sbyte> SpecialDistances =>
        [
            0,
            1,
            1,
            0,
            1,
            1,
            -1,
            1,
            0,
            2,
            2,
            0,
            1,
            2,
            -1,
            2,
            2,
            1,
            -2,
            1,
            2,
            2,
            -2,
            2,
            0,
            3,
            3,
            0,
            1,
            3,
            -1,
            3,
            3,
            1,
            -3,
            1,
            2,
            3,
            -2,
            3,
            3,
            2,
            -3,
            2,
            0,
            4,
            4,
            0,
            1,
            4,
            -1,
            4,
            4,
            1,
            -4,
            1,
            3,
            3,
            -3,
            3,
            2,
            4,
            -2,
            4,
            4,
            2,
            -4,
            2,
            0,
            5,
            3,
            4,
            -3,
            4,
            4,
            3,
            -4,
            3,
            5,
            0,
            1,
            5,
            -1,
            5,
            5,
            1,
            -5,
            1,
            2,
            5,
            -2,
            5,
            5,
            2,
            -5,
            2,
            4,
            4,
            -4,
            4,
            3,
            5,
            -3,
            5,
            5,
            3,
            -5,
            3,
            0,
            6,
            6,
            0,
            1,
            6,
            -1,
            6,
            6,
            1,
            -6,
            1,
            2,
            6,
            -2,
            6,
            6,
            2,
            -6,
            2,
            4,
            5,
            -4,
            5,
            5,
            4,
            -5,
            4,
            3,
            6,
            -3,
            6,
            6,
            3,
            -6,
            3,
            0,
            7,
            7,
            0,
            1,
            7,
            -1,
            7,
            5,
            5,
            -5,
            5,
            7,
            1,
            -7,
            1,
            4,
            6,
            -4,
            6,
            6,
            4,
            -6,
            4,
            2,
            7,
            -2,
            7,
            7,
            2,
            -7,
            2,
            3,
            7,
            -3,
            7,
            7,
            3,
            -7,
            3,
            5,
            6,
            -5,
            6,
            6,
            5,
            -6,
            5,
            8,
            0,
            4,
            7,
            -4,
            7,
            7,
            4,
            -7,
            4,
            8,
            1,
            8,
            2,
            6,
            6,
            -6,
            6,
            8,
            3,
            5,
            7,
            -5,
            7,
            7,
            5,
            -7,
            5,
            8,
            4,
            6,
            7,
            -6,
            7,
            7,
            6,
            -7,
            6,
            8,
            5,
            7,
            7,
            -7,
            7,
            8,
            6,
            8,
            7,
        ];

    private readonly JxlEntropyCode _code;
    private readonly JxlBitReader _reader;
    private readonly JxlEntropyCode.AliasEntry[][]? _aliasTables;
    private readonly JxlEntropyCode.HybridConfig[] _configs;
    private readonly int _logEntrySize;
    private readonly bool _lz77;
    private readonly long _maxSymbols;
    private readonly uint[] _special;
    private uint _state;
    private uint[] _window = [];
    private uint _decoded;
    private uint _toCopy;
    private uint _copyFrom;
    private long _symbols;

    private JxlEntropyDecoder(JxlEntropyCode code, JxlBitReader reader, long maxSymbols, int distanceMultiplier)
    {
        _code = code;
        _reader = reader;
        _aliasTables = code.AliasTables;
        _configs = code.Configs;
        _logEntrySize = code.LogEntrySize;
        _lz77 = code.Lz77;
        _maxSymbols = maxSymbols;
        _state = Signature << 16;
        if (code.AliasTables is not null)
        {
            _state = reader.ReadBits(32);
            if (_state < 1u << 16)
            {
                throw new MalformedFileException($"The JPEG XL ANS state 0x{_state:X} is out of range.");
            }
        }

        _special = [];
        if (code.Lz77)
        {
            _window = new uint[1024];
            if (distanceMultiplier != 0)
            {
                _special = new uint[NumSpecialDistances];
                for (int i = 0; i < NumSpecialDistances; i++)
                {
                    int distance = SpecialDistances[2 * i] + (distanceMultiplier * SpecialDistances[(2 * i) + 1]);
                    _special[i] = (uint)Math.Max(distance, 1);
                }
            }
        }
    }

    public bool UsesLz77 => _code.Lz77;

    // A code read from reader, then its reader (the context map's stream, the ICC stream, the permutations).
    public static JxlEntropyDecoder Read(JxlBitReader reader, int contexts, long maxSymbols, Action<long>? charge = null)
    {
        var code = JxlEntropyCode.Read(reader, contexts, maxSymbols, charge: charge);
        return Create(code, reader, maxSymbols);
    }

    public static JxlEntropyDecoder Create(JxlEntropyCode code, JxlBitReader reader, long maxSymbols, int distanceMultiplier = 0)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentOutOfRangeException.ThrowIfNegative(maxSymbols);
        ArgumentOutOfRangeException.ThrowIfNegative(distanceMultiplier);
        return new JxlEntropyDecoder(code, reader, maxSymbols, distanceMultiplier);
    }

    public uint ReadHybridUint(int context)
    {
        if ((uint)context >= (uint)_code.Contexts)
        {
            throw new ArgumentOutOfRangeException(nameof(context));
        }

        return ReadHybridUintClustered(_code.Cluster(context));
    }

    public uint ReadHybridUintClustered(int cluster)
    {
        if (++_symbols > _maxSymbols)
        {
            throw new LimitExceededException($"The JPEG XL entropy stream holds more than {_maxSymbols} values.");
        }

        if (!_lz77)
        {
            return ReadHybrid(_configs[cluster], ReadSymbol(cluster));
        }

        if (_toCopy > 0)
        {
            return CopyOne();
        }

        uint token = ReadSymbol(cluster);
        if (token >= _code.Lz77MinSymbol)
        {
            _toCopy = unchecked(ReadHybrid(_code.Lz77Length, token - _code.Lz77MinSymbol) + _code.Lz77MinLength);
            int distanceCluster = _code.Lz77Cluster;
            uint distance = ReadHybrid(_code.Configs[distanceCluster], ReadSymbol(distanceCluster));
            ulong far = distance < _special.Length ? _special[distance] : (ulong)distance + 1 - (ulong)_special.Length;
            far = Math.Min(Math.Min(far, _decoded), WindowSize);
            _copyFrom = _decoded - (uint)far;
            if (_toCopy < _code.Lz77MinLength)
            {
                // libjxl's count wrapped past 2^32: no value now, the wrapped count is copied by the next reads.
                return 0;
            }

            return CopyOne();
        }

        uint value = ReadHybrid(_code.Configs[cluster], token);
        Remember(value);
        return value;
    }

    // IsSingleValueAndAdvance: when the cluster's ANS histogram gives one plain value whatever the state, the next
    // count values are that value, read without touching the state; a pending LZ77 copy stays pending, as in libjxl.
    public bool IsSingleValueAndAdvance(int cluster, long count, out uint value)
    {
        value = 0;
        if (_code.AliasTables is not { } tables)
        {
            return false;
        }

        var (symbol, _, frequency) = Lookup(tables[cluster], _state & (TabSize - 1));
        if (frequency != TabSize || _code.Configs[cluster].SplitToken <= symbol || symbol >= _code.Lz77MinSymbol)
        {
            return false;
        }

        value = symbol;
        if (_code.Lz77)
        {
            for (long i = 0; i < count; i++)
            {
                Remember(symbol);
            }
        }

        return true;
    }

    // IsHuffRleOnly: prefix codes whose LZ77 distance is always 1, so a copy repeats the last value.
    public bool IsHuffRleOnly =>
        _code.Lz77
        && _code.PrefixCodes is { } codes
        && codes[_code.Lz77Cluster].SingleSymbol == 1
        && _code.Configs[_code.Lz77Cluster].SplitToken <= 1;

    // ReadHybridUintClusteredHuffRleOnly: a value, or the length of a run repeating the last one. The LZ77 window is
    // not kept, as in libjxl.
    public void ReadHuffRleOnly(int cluster, ref uint value, ref uint run)
    {
        uint token = (uint)_code.PrefixCodes![cluster].Decode(_reader);
        if (token >= _code.Lz77MinSymbol)
        {
            run = unchecked(ReadHybrid(_code.Lz77Length, token - _code.Lz77MinSymbol) + _code.Lz77MinLength - 1);
            return;
        }

        value = ReadHybrid(_code.Configs[cluster], token);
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
        if (_aliasTables is not { } tables)
        {
            return (uint)_code.PrefixCodes![cluster].Decode(_reader);
        }

        var (symbol, offset, frequency) = Lookup(tables[cluster], _state & (TabSize - 1));
        _state = frequency * (_state >> LogTabSize) + offset;
        if (_state < 1u << 16)
        {
            _state = (_state << 16) | _reader.ReadBits(16);
        }

        return symbol;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private (uint Symbol, uint Offset, uint Frequency) Lookup(JxlEntropyCode.AliasEntry[] table, uint res)
    {
        int logEntrySize = _logEntrySize;
        ref readonly JxlEntropyCode.AliasEntry entry = ref table[res >> logEntrySize];
        int position = (int)(res & ((1u << logEntrySize) - 1));
        // All ones for the bucket's other value: no branch, since which one it is cannot be predicted.
        int right = (entry.Cutoff - 1 - position) >> 31;
        uint bucket = res >> logEntrySize;
        uint symbol = bucket ^ ((bucket ^ entry.RightValue) & (uint)right);
        uint offset = (uint)((entry.RightOffset & right) + position);
        return (symbol, offset, entry.Frequency ^ ((entry.Frequency ^ entry.RightFrequency) & (uint)right));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private uint ReadHybrid(JxlEntropyCode.HybridConfig config, uint token) =>
        token < config.SplitToken ? token : ReadExtra(config, token);

    private uint ReadExtra(JxlEntropyCode.HybridConfig config, uint token)
    {
        int inToken = config.Msb + config.Lsb;
        int bits = (int)((config.SplitExponent - inToken + ((token - config.SplitToken) >> inToken)) & 31);
        uint low = token & ((1u << config.Lsb) - 1);
        token >>= config.Lsb;
        ulong extra = _reader.ReadBits(bits);
        ulong high = (1UL << config.Msb) | (token & ((1u << config.Msb) - 1));
        return (uint)((((high << bits) | extra) << config.Lsb) | low);
    }
}
