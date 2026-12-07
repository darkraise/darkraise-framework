using Darkraise.IO.Bits;

namespace Darkraise.IO.Compression;

internal static partial class HuffmanCodeBuilder
{
    private const int MaxSupportedLength = 16;

    // Package-merge: optimal lengths of at most maxLength for the symbols with a non-zero frequency. Ties are broken by
    // symbol index (and a leaf before a package of equal weight), so equal inputs give equal lengths.
    public static byte[] BuildLengths(ReadOnlySpan<long> frequencies, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxLength, MaxSupportedLength);

        var lengths = new byte[frequencies.Length];
        var symbols = new List<int>();
        for (int s = 0; s < frequencies.Length; s++)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(frequencies[s]);
            if (frequencies[s] > 0)
                symbols.Add(s);
        }
        if (symbols.Count == 0)
            return lengths;
        if (symbols.Count == 1)
        {
            lengths[symbols[0]] = 1;
            return lengths;
        }
        if (symbols.Count > 1 << maxLength)
            throw new ArgumentOutOfRangeException(
                nameof(maxLength),
                maxLength,
                $"{symbols.Count} symbols do not fit codes of at most {maxLength} bits."
            );

        long[] weights = frequencies.ToArray();
        symbols.Sort((a, b) => weights[a] != weights[b] ? weights[a].CompareTo(weights[b]) : a.CompareTo(b));

        // A node is a leaf (Symbol >= 0) or a package of two nodes from the previous level.
        var nodes = new List<(int Symbol, int Left, int Right)>();
        var leaves = new List<(long Weight, int Node)>(symbols.Count);
        foreach (int symbol in symbols)
        {
            leaves.Add((weights[symbol], nodes.Count));
            nodes.Add((symbol, -1, -1));
        }

        List<(long Weight, int Node)> level = leaves;
        for (int depth = 1; depth < maxLength; depth++)
        {
            var packages = new List<(long Weight, int Node)>(level.Count / 2);
            for (int i = 0; i + 1 < level.Count; i += 2)
            {
                packages.Add((level[i].Weight + level[i + 1].Weight, nodes.Count));
                nodes.Add((-1, level[i].Node, level[i + 1].Node));
            }
            level = Merge(leaves, packages);
        }

        var pending = new Stack<int>();
        for (int i = 0; i < 2 * symbols.Count - 2; i++)
            pending.Push(level[i].Node);
        while (pending.Count > 0)
        {
            var (symbol, left, right) = nodes[pending.Pop()];
            if (symbol >= 0)
            {
                lengths[symbol]++;
            }
            else
            {
                pending.Push(left);
                pending.Push(right);
            }
        }
        return lengths;
    }

    // Canonical codes in increasing length, then symbol index, as the writer emits them: an Lsb code is the Msb code
    // bit-reversed over its length, so LsbBitWriter.Write(code, length) sends its first bit first.
    public static uint[] CanonicalCodes(ReadOnlySpan<byte> lengths, BitOrder order)
    {
        Span<int> counts = stackalloc int[MaxSupportedLength + 1];
        foreach (byte length in lengths)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(length, (byte)MaxSupportedLength, nameof(lengths));
            counts[length]++;
        }
        counts[0] = 0;

        Span<uint> next = stackalloc uint[MaxSupportedLength + 1];
        uint code = 0;
        for (int length = 1; length <= MaxSupportedLength; length++)
        {
            code = (code + (uint)counts[length - 1]) << 1;
            next[length] = code;
            if (counts[length] > 0 && code + (uint)counts[length] > 1u << length)
                throw new ArgumentException("The code lengths are over-subscribed.", nameof(lengths));
        }

        var codes = new uint[lengths.Length];
        for (int s = 0; s < lengths.Length; s++)
        {
            int length = lengths[s];
            if (length == 0)
                continue;
            uint assigned = next[length]++;
            codes[s] = order == BitOrder.Lsb ? Reverse(assigned, length) : assigned;
        }
        return codes;
    }

    private static List<(long Weight, int Node)> Merge(
        List<(long Weight, int Node)> leaves,
        List<(long Weight, int Node)> packages
    )
    {
        var merged = new List<(long Weight, int Node)>(leaves.Count + packages.Count);
        int l = 0;
        int p = 0;
        while (l < leaves.Count || p < packages.Count)
        {
            if (p == packages.Count || (l < leaves.Count && leaves[l].Weight <= packages[p].Weight))
                merged.Add(leaves[l++]);
            else
                merged.Add(packages[p++]);
        }
        return merged;
    }

    private static uint Reverse(uint code, int length)
    {
        uint reversed = 0;
        for (int i = 0; i < length; i++)
        {
            reversed = (reversed << 1) | (code & 1);
            code >>= 1;
        }
        return reversed;
    }
}
