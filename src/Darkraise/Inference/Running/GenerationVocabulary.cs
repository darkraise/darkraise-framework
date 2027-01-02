using Darkraise.Inference.Constraints;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Running;

/// <summary>What the tokens of a model mean while it answers. Thread-safe.</summary>
internal sealed class GenerationVocabulary
{
    private TokenTrie? _trie;

    /// <param name="tokenizer">The tokenizer of the model.</param>
    /// <param name="ends">The tokens that end an answer. One that is not in the vocabulary is left out.</param>
    internal GenerationVocabulary(TextTokenizer tokenizer, IEnumerable<int> ends)
    {
        Tokenizer = tokenizer;
        Ends = ends.Where(token => (uint)token < (uint)tokenizer.VocabularySize).ToHashSet();
        Unwritten =
        [
            .. Enumerable
                .Range(0, tokenizer.VocabularySize)
                .Where(token => tokenizer.BytesOf(token) is null && !Ends.Contains(token)),
        ];
        ReasoningEnd = tokenizer.SpecialTokens.GetValueOrDefault("</think>", -1);
        ReasoningStart = ReasoningEnd < 0 ? -1 : tokenizer.SpecialTokens.GetValueOrDefault("<think>", -1);
    }

    internal TextTokenizer Tokenizer { get; }

    internal IReadOnlySet<int> Ends { get; }

    /// <summary>The numbers that no token has.</summary>
    internal IReadOnlyList<int> Unwritten { get; }

    /// <summary>The mark before the reasoning; -1 when the model has none, or none behind it.</summary>
    internal int ReasoningStart { get; }

    /// <summary>The mark behind the reasoning; -1 when the model has none.</summary>
    internal int ReasoningEnd { get; }

    /// <summary>
    /// The tokens for constraints. Making them takes some time, which the first caller spends. Two that come together both make
    /// them.
    /// </summary>
    internal TokenTrie TrieFor(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _trie) is { } known)
            return known;
        TokenTrie made = new(Tokenizer, Ends, cancellationToken);
        return Interlocked.CompareExchange(ref _trie, made, null) ?? made;
    }
}
