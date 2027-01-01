using Darkraise.Inference.Constraints;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference.Running;

/// <summary>What the tokens of a model mean while it answers. Immutable.</summary>
internal sealed class GenerationVocabulary
{
    private readonly Lazy<TokenTrie> _trie;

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
        ReasoningStart = tokenizer.SpecialTokens.GetValueOrDefault("<think>", -1);
        ReasoningEnd = tokenizer.SpecialTokens.GetValueOrDefault("</think>", -1);
        // This mode keeps no exception, so a shortage of memory fails one request and not all that follow.
        _trie = new Lazy<TokenTrie>(() => new TokenTrie(tokenizer, Ends), LazyThreadSafetyMode.PublicationOnly);
    }

    internal TextTokenizer Tokenizer { get; }

    internal IReadOnlySet<int> Ends { get; }

    /// <summary>The numbers that no token has.</summary>
    internal IReadOnlyList<int> Unwritten { get; }

    /// <summary>The mark before the reasoning; -1 when the model has none.</summary>
    internal int ReasoningStart { get; }

    /// <summary>The mark behind the reasoning; -1 when the model has none.</summary>
    internal int ReasoningEnd { get; }

    /// <summary>For constraints. Making it takes some time, which the first caller waits for.</summary>
    internal TokenTrie Trie => _trie.Value;
}
