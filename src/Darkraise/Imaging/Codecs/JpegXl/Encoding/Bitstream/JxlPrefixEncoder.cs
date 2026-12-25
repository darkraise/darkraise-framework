// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_huffman.cc, enc_huffman_tree.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// A symbol's prefix code, its first bit lowest; no bits for the only symbol of a code or one that does not occur.
internal readonly record struct JxlPrefixSymbol(ushort Bits, byte Length);

// Prefix codes and their lengths' coding, as Brotli writes them.
internal static class JxlPrefixEncoder
{
    public const int MaxLength = 15;
    public const int MaxAlphabetSize = 4096;

    private const int CodeLengthCodes = 18;
    private const int MaxCodeLengthLength = 5;
    private const byte RepeatPrevious = 16;
    private const byte RepeatZero = 17;

    private static ReadOnlySpan<byte> StorageOrder => [1, 2, 3, 4, 0, 5, 17, 6, 16, 7, 8, 9, 10, 11, 12, 13, 14, 15];

    // The static prefix code of the code length code's own lengths.
    private static ReadOnlySpan<byte> LengthLengthBits => [0, 7, 3, 2, 1, 15];

    private static ReadOnlySpan<byte> LengthLengthLengths => [2, 4, 3, 2, 2, 4];

    // BuildAndStoreHuffmanTree: a code for histogram, whose entry for each symbol goes to symbols, written to writer.
    public static void Build(ReadOnlySpan<int> histogram, Span<JxlPrefixSymbol> symbols, JxlBitWriter writer)
    {
        int count = 0;
        Span<int> first = stackalloc int[4];
        for (int i = 0; i < histogram.Length && count <= 4; i++)
        {
            if (histogram[i] != 0)
            {
                if (count < 4)
                {
                    first[count] = i;
                }

                count++;
            }
        }

        int symbolBits = 32 - BitOperations.LeadingZeroCount((uint)histogram.Length - 1);
        if (count <= 1)
        {
            writer.WriteBits(1, 4);
            writer.WriteBits((uint)first[0], symbolBits);
            symbols.Clear();
            return;
        }

        var lengths = new byte[histogram.Length];
        ChooseLengths(histogram, MaxLength, lengths);
        AssignBits(lengths, symbols);
        if (count <= 4)
        {
            WriteSimpleCode(lengths, first[..count], symbolBits, writer);
        }
        else
        {
            WriteCode(lengths, writer);
        }
    }

    // CreateHuffmanTree: the lengths of a Huffman code for counts, of which at least one is not 0. Where one is longer than
    // limit, the smallest counts are raised until none is.
    private static void ChooseLengths(ReadOnlySpan<int> counts, int limit, Span<byte> lengths)
    {
        // The leaves by rising count and, among equals, falling symbol.
        var leaves = new List<(uint Count, int Order)>(counts.Length);
        for (uint floor = 1; ; floor *= 2)
        {
            leaves.Clear();
            for (int i = counts.Length - 1; i >= 0; i--)
            {
                if (counts[i] != 0)
                {
                    leaves.Add((Math.Max((uint)counts[i], floor - 1), counts.Length - i));
                }
            }

            int n = leaves.Count;
            if (n == 1)
            {
                lengths[counts.Length - leaves[0].Order] = 1;
                return;
            }

            // Two queues hold the nodes without a parent: the leaves, then a sentinel at n, and from n + 1 the inner nodes,
            // which appear in rising order, with a sentinel after the last.
            leaves.Sort();
            var nodes = new (uint Count, int Left, int Right)[(2 * n) + 1];
            for (int k = 0; k < n; k++)
            {
                nodes[k] = (leaves[k].Count, -1, counts.Length - leaves[k].Order);
            }

            nodes[n].Count = uint.MaxValue;
            nodes[n + 1].Count = uint.MaxValue;
            int leaf = 0;
            int inner = n + 1;
            for (int next = n + 1; next < 2 * n; next++)
            {
                int left = nodes[leaf].Count <= nodes[inner].Count ? leaf++ : inner++;
                int right = nodes[leaf].Count <= nodes[inner].Count ? leaf++ : inner++;
                nodes[next] = (nodes[left].Count + nodes[right].Count, left, right);
                nodes[next + 1].Count = uint.MaxValue;
            }

            SetLengths(nodes, (2 * n) - 1, 0, lengths);
            if (!lengths.ContainsAnyExceptInRange((byte)0, (byte)limit))
            {
                return;
            }
        }
    }

    // SetDepth.
    private static void SetLengths((uint Count, int Left, int Right)[] nodes, int node, byte length, Span<byte> lengths)
    {
        var (_, left, right) = nodes[node];
        if (left < 0)
        {
            lengths[right] = length;
            return;
        }

        SetLengths(nodes, left, (byte)(length + 1), lengths);
        SetLengths(nodes, right, (byte)(length + 1), lengths);
    }

    // ConvertBitDepthsToSymbols.
    private static void AssignBits(ReadOnlySpan<byte> lengths, Span<JxlPrefixSymbol> symbols)
    {
        Span<int> perLength = stackalloc int[MaxLength + 1];
        foreach (byte length in lengths)
        {
            perLength[length]++;
        }

        perLength[0] = 0;
        Span<int> nextCode = stackalloc int[MaxLength + 1];
        for (int length = 1; length <= MaxLength; length++)
        {
            nextCode[length] = (nextCode[length - 1] + perLength[length - 1]) << 1;
        }

        // The codes of each length count up from the first, which the loop above leaves in place.
        for (int i = 0; i < lengths.Length; i++)
        {
            int length = lengths[i];
            symbols[i] = length == 0 ? default : new JxlPrefixSymbol(Reverse(nextCode[length]++, length), (byte)length);
        }
    }

    private static ushort Reverse(int code, int length)
    {
        int reversed = 0;
        for (int i = 0; i < length; i++)
        {
            reversed = (reversed << 1) | ((code >> i) & 1);
        }

        return (ushort)reversed;
    }

    // StoreSimpleHuffmanTree: two to four symbols by name, the shortest codes first.
    private static void WriteSimpleCode(ReadOnlySpan<byte> lengths, Span<int> symbols, int symbolBits, JxlBitWriter writer)
    {
        writer.WriteBits(1, 2);
        writer.WriteBits((uint)symbols.Length - 1, 2);
        for (int i = 0; i < symbols.Length; i++)
        {
            for (int j = i + 1; j < symbols.Length; j++)
            {
                if (lengths[symbols[j]] < lengths[symbols[i]])
                {
                    (symbols[i], symbols[j]) = (symbols[j], symbols[i]);
                }
            }
        }

        foreach (int symbol in symbols)
        {
            writer.WriteBits((uint)symbol, symbolBits);
        }

        if (symbols.Length == 4)
        {
            writer.WriteBool(lengths[symbols[0]] == 1);
        }
    }

    // StoreHuffmanTree: the lengths with their runs, in a prefix code of their own.
    private static void WriteCode(ReadOnlySpan<byte> lengths, JxlBitWriter writer)
    {
        List<(byte Code, byte Extra)> codes = FindRuns(lengths);
        Span<int> histogram = stackalloc int[CodeLengthCodes];
        foreach (var (code, _) in codes)
        {
            histogram[code]++;
        }

        Span<byte> codeLengths = stackalloc byte[CodeLengthCodes];
        ChooseLengths(histogram, MaxCodeLengthLength, codeLengths);
        Span<JxlPrefixSymbol> symbols = stackalloc JxlPrefixSymbol[CodeLengthCodes];
        AssignBits(codeLengths, symbols);
        bool single = CodeLengthCodes - histogram.Count(0) == 1;
        WriteCodeLengthLengths(codeLengths, single, writer);
        foreach (var (code, extra) in codes)
        {
            if (!single)
            {
                writer.WriteBits(symbols[code].Bits, symbols[code].Length);
            }

            if (code >= RepeatPrevious)
            {
                writer.WriteBits(extra, code == RepeatPrevious ? 2 : 3);
            }
        }
    }

    // StoreHuffmanTreeOfHuffmanTreeToBitMask.
    private static void WriteCodeLengthLengths(ReadOnlySpan<byte> lengths, bool single, JxlBitWriter writer)
    {
        int count = CodeLengthCodes;
        while (!single && count > 0 && lengths[StorageOrder[count - 1]] == 0)
        {
            count--;
        }

        int skipped = 0;
        if (lengths[StorageOrder[0]] == 0 && lengths[StorageOrder[1]] == 0)
        {
            skipped = lengths[StorageOrder[2]] == 0 ? 3 : 2;
        }

        writer.WriteBits((uint)skipped, 2);
        for (int i = skipped; i < count; i++)
        {
            int length = lengths[StorageOrder[i]];
            writer.WriteBits(LengthLengthBits[length], LengthLengthLengths[length]);
        }
    }

    // WriteHuffmanTree: the lengths up to the last one that is not 0, runs replaced by repeat codes where that pays.
    private static List<(byte Code, byte Extra)> FindRuns(ReadOnlySpan<byte> lengths)
    {
        int count = lengths.LastIndexOfAnyExcept((byte)0) + 1;
        var (repeatZeros, repeatOthers) = lengths.Length > 50 ? DecideRepeats(lengths[..count]) : (false, false);
        var codes = new List<(byte Code, byte Extra)>(count);
        byte previous = 8;
        for (int i = 0; i < count; )
        {
            byte value = lengths[i];
            int run = (value == 0 ? repeatZeros : repeatOthers) ? RunLength(lengths[i..count]) : 1;
            i += run;
            if (value != 0 && value != previous)
            {
                codes.Add((value, 0));
                previous = value;
                run--;
            }

            // A run that two repeat codes would be needed for by one gives one length up first.
            if (run == (value == 0 ? 11 : 7))
            {
                codes.Add((value, 0));
                run--;
            }

            if (run < 3)
            {
                for (; run > 0; run--)
                {
                    codes.Add((value, 0));
                }

                continue;
            }

            // The run less 3 in digits of base 8 for zeros and 4 for others, each but the last less one, highest first.
            int start = codes.Count;
            int digitBits = value == 0 ? 3 : 2;
            byte repeat = value == 0 ? RepeatZero : RepeatPrevious;
            for (run -= 3; run >= 0; run = (run >> digitBits) - 1)
            {
                codes.Add((repeat, (byte)(run & ((1 << digitBits) - 1))));
            }

            codes.Reverse(start, codes.Count - start);
        }

        return codes;
    }

    // DecideOverRleUse.
    private static (bool Zeros, bool Others) DecideRepeats(ReadOnlySpan<byte> lengths)
    {
        int zeros = 0;
        int others = 0;
        int zeroRuns = 1;
        int otherRuns = 1;
        for (int i = 0; i < lengths.Length; )
        {
            int run = RunLength(lengths[i..]);
            if (lengths[i] == 0 && run >= 3)
            {
                zeros += run;
                zeroRuns++;
            }
            else if (lengths[i] != 0 && run >= 4)
            {
                others += run;
                otherRuns++;
            }

            i += run;
        }

        return (zeros > zeroRuns * 2, others > otherRuns * 2);
    }

    private static int RunLength(ReadOnlySpan<byte> values)
    {
        int end = values.IndexOfAnyExcept(values[0]);
        return end < 0 ? values.Length : end;
    }
}
