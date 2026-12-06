// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/utils/huffman_encode_utils.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.IO.Compression;

internal static partial class HuffmanCodeBuilder
{
    private const int LibWebPMaxCodeLength = 15;

    private static ReadOnlySpan<byte> LibWebPReversedBits =>
        [0x0, 0x8, 0x4, 0xc, 0x2, 0xa, 0x6, 0xe, 0x1, 0x9, 0x5, 0xd, 0x3, 0xb, 0x7, 0xf];

    // VP8LCreateHuffmanTree: libwebp's population counts rewritten for run-length coding of the lengths, a Huffman tree
    // whose counts are raised to a doubling minimum until no length passes maxLength, and codes bit-reversed for an
    // Lsb writer. libwebp rewrites the histogram in place; this works on a copy.
    public static void BuildLibWebP(ReadOnlySpan<uint> histogram, int maxLength, Span<byte> lengths, Span<ushort> codes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxLength, LibWebPMaxCodeLength);
        if (lengths.Length != histogram.Length || codes.Length != histogram.Length)
            throw new ArgumentException("The lengths and codes must have one entry per histogram symbol.", nameof(lengths));

        uint[] counts = histogram.ToArray();
        OptimizeHuffmanForRle(counts.Length, new bool[counts.Length], counts);
        lengths.Clear();
        GenerateOptimalTree(counts, maxLength, lengths);
        ConvertBitDepthsToSymbols(lengths, codes);
    }

    private static bool ValuesShouldBeCollapsedToStrideAverage(uint a, uint b) => Math.Abs((int)a - (int)b) < 4;

    private static void OptimizeHuffmanForRle(int length, bool[] goodForRle, uint[] counts)
    {
        // 1) Drop the trailing zeros.
        for (; length >= 0; --length)
        {
            if (length == 0)
                return;
            if (counts[length - 1] != 0)
                break;
        }

        // 2) Mark the runs an rle code already covers: 5 or more zeros, 7 or more of one non-zero count.
        uint symbol = counts[0];
        int stride = 0;
        for (int i = 0; i < length + 1; ++i)
        {
            if (i == length || counts[i] != symbol)
            {
                if ((symbol == 0 && stride >= 5) || (symbol != 0 && stride >= 7))
                {
                    for (int k = 0; k < stride; ++k)
                        goodForRle[i - k - 1] = true;
                }
                stride = 1;
                if (i != length)
                    symbol = counts[i];
            }
            else
            {
                ++stride;
            }
        }

        // 3) Replace strides of close counts by their average.
        uint run = 0;
        uint limit = counts[0];
        uint sum = 0;
        for (int i = 0; i < length + 1; ++i)
        {
            if (
                i == length
                || goodForRle[i]
                || (i != 0 && goodForRle[i - 1])
                || !ValuesShouldBeCollapsedToStrideAverage(counts[i], limit)
            )
            {
                if (run >= 4 || (run >= 3 && sum == 0))
                {
                    uint count = (sum + (run / 2)) / run;
                    if (count < 1)
                        count = 1;
                    if (sum == 0)
                        count = 0;
                    for (uint k = 0; k < run; ++k)
                        counts[i - (int)k - 1] = count;
                }
                run = 0;
                sum = 0;
                if (i < length - 3)
                    limit = (counts[i] + counts[i + 1] + counts[i + 2] + counts[i + 3] + 2) / 4;
                else if (i < length)
                    limit = counts[i];
                else
                    limit = 0;
            }
            ++run;
            if (i != length)
            {
                sum += counts[i];
                if (run >= 4)
                    limit = (sum + (run / 2)) / run;
            }
        }
    }

    private struct LibWebPTree
    {
        public uint TotalCount;
        public int Value;
        public int PoolIndexLeft;
        public int PoolIndexRight;
    }

    // CompareHuffmanTrees: larger count first, then larger value first; values are distinct, so the order is total.
    private static int CompareLibWebPTrees(LibWebPTree t1, LibWebPTree t2)
    {
        if (t1.TotalCount > t2.TotalCount)
            return -1;
        if (t1.TotalCount < t2.TotalCount)
            return 1;
        return t1.Value < t2.Value ? -1 : 1;
    }

    private static void GenerateOptimalTree(uint[] histogram, int treeDepthLimit, Span<byte> bitDepths)
    {
        int treeSizeOrig = 0;
        foreach (uint count in histogram)
        {
            if (count != 0)
                ++treeSizeOrig;
        }
        if (treeSizeOrig == 0)
            return;
        if (treeSizeOrig > 1 << (treeDepthLimit - 1))
            throw new ArgumentOutOfRangeException(
                nameof(treeDepthLimit),
                treeDepthLimit,
                $"{treeSizeOrig} symbols do not fit libwebp's codes of at most {treeDepthLimit} bits."
            );

        var tree = new LibWebPTree[treeSizeOrig];
        var treePool = new LibWebPTree[2 * treeSizeOrig];
        for (uint countMin = 1; ; countMin *= 2)
        {
            int treeSize = treeSizeOrig;
            int idx = 0;
            for (int j = 0; j < histogram.Length; ++j)
            {
                if (histogram[j] != 0)
                {
                    tree[idx] = new LibWebPTree
                    {
                        TotalCount = histogram[j] < countMin ? countMin : histogram[j],
                        Value = j,
                        PoolIndexLeft = -1,
                        PoolIndexRight = -1,
                    };
                    ++idx;
                }
            }

            tree.AsSpan(0, treeSize).Sort(CompareLibWebPTrees);

            if (treeSize > 1)
            {
                int treePoolSize = 0;
                while (treeSize > 1)
                {
                    treePool[treePoolSize++] = tree[treeSize - 1];
                    treePool[treePoolSize++] = tree[treeSize - 2];
                    uint count = treePool[treePoolSize - 1].TotalCount + treePool[treePoolSize - 2].TotalCount;
                    treeSize -= 2;
                    int k;
                    for (k = 0; k < treeSize; ++k)
                    {
                        if (tree[k].TotalCount <= count)
                            break;
                    }
                    tree.AsSpan(k, treeSize - k).CopyTo(tree.AsSpan(k + 1));
                    tree[k] = new LibWebPTree
                    {
                        TotalCount = count,
                        Value = -1,
                        PoolIndexLeft = treePoolSize - 1,
                        PoolIndexRight = treePoolSize - 2,
                    };
                    treeSize++;
                }
                SetBitDepths(tree[0], treePool, bitDepths);
            }
            else
            {
                bitDepths[tree[0].Value] = 1;
            }

            int maxDepth = 0;
            foreach (byte depth in bitDepths)
                maxDepth = Math.Max(maxDepth, depth);
            if (maxDepth <= treeDepthLimit)
                break;
        }
    }

    // SetBitDepths without recursion: a failed pass can build a tree as deep as its symbol count.
    private static void SetBitDepths(LibWebPTree root, LibWebPTree[] pool, Span<byte> bitDepths)
    {
        var pending = new Stack<(LibWebPTree Tree, int Level)>();
        pending.Push((root, 0));
        while (pending.Count > 0)
        {
            var (tree, level) = pending.Pop();
            if (tree.PoolIndexLeft >= 0)
            {
                pending.Push((pool[tree.PoolIndexLeft], level + 1));
                pending.Push((pool[tree.PoolIndexRight], level + 1));
            }
            else
            {
                bitDepths[tree.Value] = (byte)level;
            }
        }
    }

    private static uint ReverseBits(int numBits, uint bits)
    {
        uint retval = 0;
        int i = 0;
        while (i < numBits)
        {
            i += 4;
            retval |= (uint)LibWebPReversedBits[(int)(bits & 0xf)] << (LibWebPMaxCodeLength + 1 - i);
            bits >>= 4;
        }
        retval >>= LibWebPMaxCodeLength + 1 - numBits;
        return retval;
    }

    private static void ConvertBitDepthsToSymbols(ReadOnlySpan<byte> lengths, Span<ushort> codes)
    {
        Span<uint> nextCode = stackalloc uint[LibWebPMaxCodeLength + 1];
        Span<int> depthCount = stackalloc int[LibWebPMaxCodeLength + 1];
        depthCount.Clear();
        foreach (byte codeLength in lengths)
            ++depthCount[codeLength];
        depthCount[0] = 0;
        nextCode[0] = 0;
        uint code = 0;
        for (int i = 1; i <= LibWebPMaxCodeLength; ++i)
        {
            code = (code + (uint)depthCount[i - 1]) << 1;
            nextCode[i] = code;
        }
        for (int i = 0; i < lengths.Length; ++i)
        {
            int codeLength = lengths[i];
            codes[i] = (ushort)ReverseBits(codeLength, nextCode[codeLength]++);
        }
    }

    // VP8LCreateCompressedHuffmanTree: the code lengths as tokens of the code-length alphabet (a length 0-15; 16
    // repeats the previous non-zero length 3-6 times, 17 and 18 run 3-10 and 11-138 zeros), with extra bits per token.
    // The previous length starts at 8. Returns the token count; codes and extraBits need lengths.Length entries.
    public static int CompressLengthsLibWebP(ReadOnlySpan<byte> lengths, Span<byte> codes, Span<byte> extraBits)
    {
        int count = 0;
        int previous = 8;
        int i = 0;
        while (i < lengths.Length)
        {
            int value = lengths[i];
            int k = i + 1;
            while (k < lengths.Length && lengths[k] == value)
                ++k;
            int runs = k - i;
            if (value == 0)
            {
                CodeRepeatedZeros(runs, codes, extraBits, ref count);
            }
            else
            {
                CodeRepeatedValues(runs, codes, extraBits, ref count, value, previous);
                previous = value;
            }
            i += runs;
        }
        return count;
    }

    private static void CodeRepeatedValues(
        int repetitions,
        Span<byte> codes,
        Span<byte> extraBits,
        ref int count,
        int value,
        int previous
    )
    {
        if (value != previous)
        {
            AddToken(codes, extraBits, ref count, value, 0);
            --repetitions;
        }
        while (repetitions >= 1)
        {
            if (repetitions < 3)
            {
                for (int i = 0; i < repetitions; ++i)
                    AddToken(codes, extraBits, ref count, value, 0);
                break;
            }
            if (repetitions < 7)
            {
                AddToken(codes, extraBits, ref count, 16, repetitions - 3);
                break;
            }
            AddToken(codes, extraBits, ref count, 16, 3);
            repetitions -= 6;
        }
    }

    private static void CodeRepeatedZeros(int repetitions, Span<byte> codes, Span<byte> extraBits, ref int count)
    {
        while (repetitions >= 1)
        {
            if (repetitions < 3)
            {
                for (int i = 0; i < repetitions; ++i)
                    AddToken(codes, extraBits, ref count, 0, 0);
                break;
            }
            if (repetitions < 11)
            {
                AddToken(codes, extraBits, ref count, 17, repetitions - 3);
                break;
            }
            if (repetitions < 139)
            {
                AddToken(codes, extraBits, ref count, 18, repetitions - 11);
                break;
            }
            AddToken(codes, extraBits, ref count, 18, 0x7f);
            repetitions -= 138;
        }
    }

    private static void AddToken(Span<byte> codes, Span<byte> extraBits, ref int count, int code, int extra)
    {
        codes[count] = (byte)code;
        extraBits[count] = (byte)extra;
        ++count;
    }
}
