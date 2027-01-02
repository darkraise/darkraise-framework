using System.Runtime.InteropServices;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Constraints;

/// <summary>
/// The tokens of a vocabulary as a tree over the bytes that they write, to ask a grammar about all of them at once. Immutable.
/// </summary>
internal sealed class TokenTrie
{
    // No text of a grammar needs a longer one, and it bounds the depth of the tree.
    private const int LongestToken = 1_024;

    private readonly TextTokenizer _tokenizer;
    private readonly Node[] _nodes;
    private readonly int[] _tokens;
    private readonly HashSet<int> _ends;

    /// <param name="tokenizer">The tokenizer of the model.</param>
    /// <param name="ends">The tokens that end an answer. One that is not in the vocabulary is left out.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal TokenTrie(TextTokenizer tokenizer, IEnumerable<int> ends, CancellationToken cancellationToken = default)
    {
        _tokenizer = tokenizer;
        _ends = [.. ends.Where(token => (uint)token < (uint)tokenizer.VocabularySize)];
        List<(byte[] Bytes, int Token)> sorted = [];
        for (int token = 0; token < tokenizer.VocabularySize; token++)
        {
            if (BytesOf(token) is { } bytes)
                sorted.Add((bytes, token));
        }

        cancellationToken.ThrowIfCancellationRequested();
        sorted.Sort((a, b) => a.Bytes.AsSpan().SequenceCompareTo(b.Bytes));
        _tokens = new int[sorted.Count];
        List<Node> nodes = [new Node(0, 0, 0, 0)];
        List<int> open = [0];
        byte[] last = [];
        for (int i = 0; i < sorted.Count; i++)
        {
            if (i % 4_096 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            (byte[] bytes, _tokens[i]) = sorted[i];
            int shared = bytes.AsSpan().CommonPrefixLength(last);
            Close(shared);
            for (int depth = shared + 1; depth <= bytes.Length; depth++)
            {
                open.Add(nodes.Count);
                nodes.Add(new Node(0, i, (ushort)depth, bytes[depth - 1]));
            }

            Depth = Math.Max(Depth, bytes.Length);
            last = bytes;
        }

        Close(0);
        nodes.Add(new Node(0, sorted.Count, 0, 0));
        _nodes = [.. nodes];

        void Close(int depth)
        {
            foreach (int node in CollectionsMarshal.AsSpan(open)[(depth + 1)..])
                CollectionsMarshal.AsSpan(nodes)[node].Next = nodes.Count;
            CollectionsMarshal.SetCount(open, depth + 1);
        }
    }

    /// <summary>The bytes of the longest token.</summary>
    internal int Depth { get; }

    /// <summary>The words of 64 bits that a mask of the vocabulary has.</summary>
    internal int MaskLength => (_tokenizer.VocabularySize + 63) / 64;

    /// <summary>The nodes, each before those below it: first the root, and at the end one more that is none.</summary>
    internal ReadOnlySpan<Node> Nodes => _nodes;

    /// <summary>The tokens in the order of their nodes.</summary>
    internal ReadOnlySpan<int> Tokens => _tokens;

    internal IReadOnlyCollection<int> Ends => _ends;

    internal bool IsEnd(int token) => _ends.Contains(token);

    /// <summary>What a token writes, or null when it can be no part of a constrained answer.</summary>
    internal byte[]? BytesOf(int token) =>
        !IsEnd(token) && !_tokenizer.IsControl(token) && _tokenizer.BytesOf(token) is { Length: > 0 and <= LongestToken } bytes
            ? bytes
            : null;

    /// <summary>A beginning that tokens share.</summary>
    /// <param name="next">The place of the first node that is not below this one.</param>
    /// <param name="firstToken">The first token that ends here; the last one is before that of the following node.</param>
    /// <param name="depth">The bytes up to here.</param>
    /// <param name="label">The last of them.</param>
    internal struct Node(int next, int firstToken, ushort depth, byte label)
    {
        internal int Next = next;
        internal readonly int FirstToken = firstToken;
        internal readonly ushort Depth = depth;
        internal readonly byte Label = label;
    }
}
