// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_ans.cc, enc_ans.h, ans_common.cc, ans_common.h
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// ANSEncSymbolInfo: how the coder's state moves on for one symbol. The symbol's reverse map is the run of its cluster's
// slots at Start; the frequency is divided by through InverseFrequency.
internal readonly record struct JxlAnsSymbol(ulong InverseFrequency, int Frequency, int Start);

// ANS distributions: normalised counts, their cost, their coding and the tables that code symbols with them. A
// distribution's method is 0 for a flat one, else one more than the shift that says how exactly its counts are coded.
internal static class JxlAnsEncoder
{
    public const int LogTableSize = 12;
    public const int TableSize = 1 << LogTableSize;
    public const int MaxAlphabetSize = 256;

    // The reciprocal's bits: those of the state and of a frequency.
    public const int ReciprocalPrecision = 32 + LogTableSize;

    private const int RunSymbol = LogTableSize + 1;
    private const int MinRun = 4;

    private static readonly float[] Log2 = MakeLog2();

    // What a symbol of each count costs: max(0, 12 - log2(count)).
    private static readonly float[] SymbolBits = Array.ConvertAll(Log2, log => Math.Max(0f, LogTableSize - log));

    // The static prefix code of the counts' logarithms, whose last symbol announces a run.
    private static ReadOnlySpan<byte> LogCountLengths => [5, 4, 4, 4, 4, 4, 3, 3, 3, 3, 3, 6, 7, 7];

    private static ReadOnlySpan<byte> LogCountBits => [17, 11, 15, 3, 9, 7, 4, 2, 5, 6, 0, 33, 1, 65];

    private interface IBitSink
    {
        void Write(int value, int count);
    }

    // FastLog2f as the reference computes it, with a multiply-add that rounds twice.
    public static float FastLog2f(float x) => JxlFastMath.FastLog2f(JxlFloat8.Splat(x)).Value.GetElement(0);

    // ANSPopulationCost: an estimate of the bits of a histogram and its data.
    public static float PopulationCost(ReadOnlySpan<int> histogram) =>
        histogram.Length > MaxAlphabetSize ? float.MaxValue : BestMethod(histogram, JxlHistogramStrategy.Fast).Cost;

    // BuildAndStoreANSEncodingData: chooses the distribution for histogram, fills symbols, one for each of its entries, and
    // the cluster's TableSize slots, the first of which is number firstSlot of all clusters' slots, and writes the
    // distribution to writer when it is not null. Returns the estimated bits of the distribution and the data.
    public static long Build(
        JxlHistogramStrategy strategy,
        ReadOnlySpan<int> histogram,
        int logAlphabetSize,
        Span<JxlAnsSymbol> symbols,
        Span<ushort> slots,
        int firstSlot,
        JxlBitWriter? writer
    )
    {
        var (method, cost) = BestMethod(histogram, strategy);
        Span<int> counts = stackalloc int[MaxAlphabetSize];
        counts = counts[..histogram.Length];
        if (method == 0)
        {
            counts.Fill(TableSize / counts.Length);
            for (int i = 0; i < TableSize % counts.Length; i++)
            {
                counts[i]++;
            }

            if (writer is not null)
            {
                writer.WriteBits(0b10, 2);
                WriteVarLength(writer, counts.Length - 1, 3);
            }
        }
        else
        {
            histogram.CopyTo(counts);
            if (!counts.ContainsAnyExcept(0))
            {
                counts[0] = TableSize;
            }

            Normalized normalized = Normalize(counts, method - 1);
            if (writer is not null)
            {
                var sink = new WriterSink(writer);
                WriteCounts(counts, normalized, method - 1, ref sink);
            }
        }

        FillTables(counts, logAlphabetSize, symbols, slots, firstSlot);
        return (long)cost;
    }

    // StoreVarLenUint8 and StoreVarLenUint16, whose count of bits is written in 3 and 4 bits.
    public static void WriteVarLength(JxlBitWriter writer, int value, int lengthBits)
    {
        var sink = new WriterSink(writer);
        WriteVarLength(value, lengthBits, ref sink);
    }

    private static float[] MakeLog2()
    {
        var values = new float[TableSize + 1];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = FastLog2f(i);
        }

        return values;
    }

    // ComputeBestMethod: the first of the cheapest methods the strategy tries.
    private static (int Method, float Cost) BestMethod(ReadOnlySpan<int> histogram, JxlHistogramStrategy strategy)
    {
        int step = strategy switch
        {
            JxlHistogramStrategy.Fast => LogTableSize / 2,
            JxlHistogramStrategy.Approximate => 2,
            _ => 1,
        };
        int method = 0;
        float cost = FlatCost(histogram);
        for (int shift = 0; shift <= LogTableSize; shift += step)
        {
            float shiftCost = Cost(histogram, shift);
            if (shiftCost < cost)
            {
                method = shift + 1;
                cost = shiftCost;
            }
        }

        return (method, cost);
    }

    private static float FlatCost(ReadOnlySpan<int> histogram)
    {
        float total = 0;
        foreach (int count in histogram)
        {
            total += count;
        }

        return LogTableSize + 2 + (total * Math.Max(Log2[histogram.Length], 0f));
    }

    private static float Cost(ReadOnlySpan<int> histogram, int shift)
    {
        Span<int> counts = stackalloc int[MaxAlphabetSize];
        counts = counts[..histogram.Length];
        histogram.CopyTo(counts);
        Normalized normalized = Normalize(counts, shift);
        var size = new SizeSink();
        WriteCounts(counts, normalized, shift, ref size);

        float data = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            if (histogram[i] > 0)
            {
                data += histogram[i] * SymbolBits[counts[i]];
            }
        }

        return size.Bits + data;
    }

    // NormalizeCounts: scales counts to a sum of TableSize, each as exact as shift allows it to be written, none of them
    // falling to 0. One count, Omitted, takes the rest of the sum and is not written.
    private static Normalized Normalize(Span<int> counts, int shift)
    {
        long total = 0;
        int symbols = 0;
        int first = 0;
        int second = 0;
        int end = 0;
        for (int n = 0; n < counts.Length; n++)
        {
            if (counts[n] > 0)
            {
                total += counts[n];
                first = symbols == 0 ? n : first;
                second = symbols == 1 ? n : second;
                symbols++;
                end = n + 1;
            }
        }

        if (symbols == 1)
        {
            counts[first] = TableSize;
        }

        if (symbols <= 1)
        {
            return new Normalized(symbols, first, second, 0);
        }

        float norm = (float)TableSize / total;
        Span<float> targets = stackalloc float[MaxAlphabetSize];
        targets = targets[..end];
        for (int n = 0; n < targets.Length; n++)
        {
            targets[n] = norm * counts[n];
        }

        // Keeping the sum in step as it goes is the second choice, for when the omitted count would not stay positive.
        return
            Rebalance(targets, shift, keepSum: false, counts, out int omitted)
            || Rebalance(targets, shift, keepSum: true, counts, out omitted)
            ? new Normalized(symbols, first, second, omitted)
            : throw new InvalidOperationException("A JPEG XL histogram could not be normalised.");
    }

    // RebalanceHistogram.
    private static bool Rebalance(ReadOnlySpan<float> targets, int shift, bool keepSum, Span<int> counts, out int omitted)
    {
        int sum = 0;
        float exactSum = 0;
        omitted = 0;
        for (int n = 0; n < targets.Length; n++)
        {
            if (targets[n] is > 0 and < 1)
            {
                counts[n] = 1;
                exactSum += targets[n];
                sum++;
            }
        }

        float discount = (TableSize - sum) / (TableSize - exactSum);
        if (discount is not (> 0 and <= 1))
        {
            return false;
        }

        int omittedLog = -1;
        for (int n = 0; n < targets.Length; n++)
        {
            if (targets[n] < 1)
            {
                continue;
            }

            exactSum += targets[n];
            int count = Math.Clamp((int)(targets[n] * discount), 1, TableSize - 1);

            // The nearest count that can be written, or of the two nearest the one that keeps the sum.
            int log = BitOperations.Log2((uint)count);
            int increment = 1 << (log - Precision(log, shift));
            count -= count & (increment - 1);
            int target = keepSum ? (int)exactSum - sum : (int)targets[n];
            if (count == 0 || (target >= count + (increment / 2) && count + increment < TableSize))
            {
                count += increment;
            }

            counts[n] = count;
            sum += count;
            log = BitOperations.Log2((uint)count);
            if (log > omittedLog)
            {
                omitted = n;
                omittedLog = log;
            }
        }

        counts[omitted] -= sum - TableSize;
        return counts[omitted] > 0;
    }

    // GetPopulationCountPrecision: the bits written below the first one of a count of the given logarithm.
    private static int Precision(int logCount, int shift) =>
        Math.Max(0, Math.Min(logCount, shift - ((LogTableSize - logCount) >> 1)));

    // EncodeCounts.
    private static void WriteCounts<TSink>(ReadOnlySpan<int> counts, Normalized normalized, int shift, ref TSink sink)
        where TSink : struct, IBitSink
    {
        if (normalized.Symbols <= 2)
        {
            sink.Write(1, 1);
            sink.Write(normalized.Symbols == 2 ? 1 : 0, 1);
            WriteVarLength(normalized.First, 3, ref sink);
            if (normalized.Symbols == 2)
            {
                WriteVarLength(normalized.Second, 3, ref sink);
                sink.Write(counts[normalized.First], LogTableSize);
            }

            return;
        }

        // Neither one or two symbols nor flat.
        sink.Write(0, 2);

        // At the first of each run of equal counts its length, 255 at most. The omitted count is in no run, because its
        // logarithm may be written higher than it is.
        int omitted = normalized.Omitted;
        Span<int> runs = stackalloc int[MaxAlphabetSize];
        int last = 0;
        for (int i = 1; i < counts.Length; i++)
        {
            if (counts[i] != counts[last] || i + 1 == counts.Length || i - last >= 255 || i == omitted || i == omitted + 1)
            {
                runs[last] = i - last;
                last = i + 1;
            }
        }

        // The omitted count's logarithm is written as the first of the highest.
        Span<int> logCounts = stackalloc int[MaxAlphabetSize];
        int length = omitted + 1;
        int omittedLog = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            if (i != omitted && counts[i] > 0)
            {
                logCounts[i] = BitOperations.Log2((uint)counts[i]) + 1;
                length = Math.Max(length, i + 1);
                omittedLog = Math.Max(omittedLog, logCounts[i] + (i < omitted ? 1 : 0));
            }
        }

        logCounts[omitted] = omittedLog;

        // The shift in an Elias gamma code whose unary part, of at most log2(13) ones, needs no end when it is full.
        int log = BitOperations.Log2((uint)shift + 1);
        sink.Write((1 << log) - 1, log);
        if (log != BitOperations.Log2(LogTableSize + 1))
        {
            sink.Write(0, 1);
        }

        sink.Write(((1 << log) - 1) & (shift + 1), log);
        WriteVarLength(length - 3, 3, ref sink);

        for (int i = 0; i < length; i++)
        {
            if (i > 0 && runs[i - 1] > MinRun)
            {
                sink.Write(LogCountBits[RunSymbol], LogCountLengths[RunSymbol]);
                WriteVarLength(runs[i - 1] - MinRun - 1, 3, ref sink);
                i += runs[i - 1] - 2;
                continue;
            }

            sink.Write(LogCountBits[logCounts[i]], LogCountLengths[logCounts[i]]);
        }

        for (int i = 0; i < length; i++)
        {
            if (i > 0 && runs[i - 1] > MinRun)
            {
                i += runs[i - 1] - 2;
                continue;
            }

            if (logCounts[i] > 1 && i != omitted)
            {
                int bits = Precision(logCounts[i] - 1, shift);
                int dropped = logCounts[i] - 1 - bits;
                Debug.Assert((counts[i] & ((1 << dropped) - 1)) == 0, "The count is not exact at its precision.");
                sink.Write((counts[i] >> dropped) - (1 << bits), bits);
            }
        }
    }

    private static void WriteVarLength<TSink>(int value, int lengthBits, ref TSink sink)
        where TSink : struct, IBitSink
    {
        if (value == 0)
        {
            sink.Write(0, 1);
            return;
        }

        int bits = BitOperations.Log2((uint)value);
        sink.Write(1, 1);
        sink.Write(bits, lengthBits);
        sink.Write(value - (1 << bits), bits);
    }

    // InitAliasTable and ANSBuildInfoTable: the table's slots of each symbol, in the order the decoder's alias table
    // numbers them.
    private static void FillTables(
        ReadOnlySpan<int> counts,
        int logAlphabetSize,
        Span<JxlAnsSymbol> symbols,
        Span<ushort> slots,
        int firstSlot
    )
    {
        Span<int> starts = stackalloc int[MaxAlphabetSize];
        int start = 0;
        for (int i = 0; i < counts.Length; i++)
        {
            ulong frequency = (uint)counts[i];
            ulong inverse = frequency == 0 ? 0 : ((1ul << ReciprocalPrecision) + frequency - 1) / frequency;
            symbols[i] = new JxlAnsSymbol(inverse, counts[i], firstSlot + start);
            starts[i] = start;
            start += counts[i];
        }

        Debug.Assert(start == TableSize, "The counts do not fill the table.");
        if (counts.Contains(TableSize))
        {
            for (int i = 0; i < TableSize; i++)
            {
                slots[i] = (ushort)i;
            }

            return;
        }

        // Each bucket holds slots of its own symbol up to the cutoff and of one other from there.
        int buckets = 1 << logAlphabetSize;
        int bucketSize = TableSize >> logAlphabetSize;
        Span<int> cutoffs = stackalloc int[MaxAlphabetSize];
        Span<int> others = stackalloc int[MaxAlphabetSize];
        Span<int> otherOffsets = stackalloc int[MaxAlphabetSize];
        Span<int> underfull = stackalloc int[MaxAlphabetSize];
        Span<int> overfull = stackalloc int[MaxAlphabetSize];
        int underfullCount = 0;
        int overfullCount = 0;
        for (int i = 0; i < buckets; i++)
        {
            cutoffs[i] = i < counts.Length ? counts[i] : 0;
            if (cutoffs[i] > bucketSize)
            {
                overfull[overfullCount++] = i;
            }
            else if (cutoffs[i] < bucketSize)
            {
                underfull[underfullCount++] = i;
            }
        }

        while (overfullCount > 0)
        {
            int over = overfull[--overfullCount];
            int under = underfull[--underfullCount];
            cutoffs[over] -= bucketSize - cutoffs[under];
            others[under] = over;
            otherOffsets[under] = cutoffs[over] - cutoffs[under];
            if (cutoffs[over] < bucketSize)
            {
                underfull[underfullCount++] = over;
            }
            else if (cutoffs[over] > bucketSize)
            {
                overfull[overfullCount++] = over;
            }
        }

        for (int i = 0; i < buckets; i++)
        {
            int bucket = i * bucketSize;
            for (int slot = 0; slot < bucketSize; slot++)
            {
                int index = slot < cutoffs[i] ? starts[i] + slot : starts[others[i]] + otherOffsets[i] + slot;
                slots[index] = (ushort)(bucket + slot);
            }
        }
    }

    // First and Second are the symbols of a distribution of one or two.
    private readonly record struct Normalized(int Symbols, int First, int Second, int Omitted);

    private struct SizeSink : IBitSink
    {
        public int Bits;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Write(int value, int count) => Bits += count;
    }

    private readonly struct WriterSink(JxlBitWriter writer) : IBitSink
    {
        public void Write(int value, int count) => writer.WriteBits((uint)value, count);
    }
}
