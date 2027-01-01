using System.Runtime.InteropServices;
using Darkraise.Imaging;

namespace Darkraise.Inference.Tokenization;

/// <summary>Finds the entries that a run of bytes begins with, one byte at a time.</summary>
internal sealed class ByteTrie
{
    /// <summary>Where every search begins.</summary>
    internal const int Root = 0;

    // The nodes are numbered level by level, so the children of a node lie side by side: those of node n are
    // _firstChild[n] up to _firstChild[n + 1].
    private readonly byte[] _labels;
    private readonly int[] _firstChild;
    private readonly int[] _values;

    private ByteTrie(byte[] labels, int[] firstChild, int[] values)
    {
        _labels = labels;
        _firstChild = firstChild;
        _values = values;
    }

    /// <summary>Makes a trie of the entries, whose values are not negative. The list is put into the order of its keys.</summary>
    /// <exception cref="MalformedFileException">Two entries have the same key.</exception>
    internal static ByteTrie Create(List<(byte[] Key, int Value)> entries, CancellationToken cancellationToken)
    {
        entries.Sort((a, b) => a.Key.AsSpan().SequenceCompareTo(b.Key));
        ReadOnlySpan<(byte[] Key, int Value)> sorted = CollectionsMarshal.AsSpan(entries);
        List<byte> labels = [0];
        List<int> firstChild = [];
        List<int> values = [];
        List<(int Start, int End)> level = [(0, sorted.Length)];
        List<(int Start, int End)> below = [];
        for (int depth = 0; level.Count > 0; depth++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach ((int start, int end) in level)
            {
                firstChild.Add(labels.Count);
                int i = start;
                bool ends = i < end && sorted[i].Key.Length == depth;
                values.Add(ends ? sorted[i++].Value : -1);
                if (ends && i < end && sorted[i].Key.Length == depth)
                    throw new MalformedFileException("The vocabulary is damaged: it has the same token twice.");
                while (i < end)
                {
                    int from = i;
                    byte label = sorted[i].Key[depth];
                    while (i < end && sorted[i].Key[depth] == label)
                        i++;
                    labels.Add(label);
                    below.Add((from, i));
                }
            }

            (level, below) = (below, level);
            below.Clear();
        }

        firstChild.Add(labels.Count);
        return new ByteTrie([.. labels], [.. firstChild], [.. values]);
    }

    /// <summary>The node that the byte leads to, or -1.</summary>
    internal int Next(int node, byte label)
    {
        int first = _firstChild[node];
        int found = _labels.AsSpan(first, _firstChild[node + 1] - first).IndexOf(label);
        return found < 0 ? -1 : first + found;
    }

    /// <summary>The value of the entry that ends at the node, or -1.</summary>
    internal int Value(int node) => _values[node];

    /// <summary>The value of the entry that is equal to the text, or -1.</summary>
    internal int Find(ReadOnlySpan<byte> text)
    {
        int node = Root;
        for (int i = 0; i < text.Length && node >= 0; i++)
            node = Next(node, text[i]);
        return node < 0 ? -1 : _values[node];
    }

    /// <summary>The length of the longest entry that the text begins with, or 0.</summary>
    internal int LongestPrefix(ReadOnlySpan<byte> text) => LongestPrefix(text, out _);

    /// <summary>The length of the longest entry that the text begins with, or 0, and its value, or -1.</summary>
    internal int LongestPrefix(ReadOnlySpan<byte> text, out int value)
    {
        int length = 0;
        value = -1;
        int node = Root;
        for (int i = 0; i < text.Length; i++)
        {
            node = Next(node, text[i]);
            if (node < 0)
                break;
            if (_values[node] < 0)
                continue;
            length = i + 1;
            value = _values[node];
        }

        return length;
    }
}
