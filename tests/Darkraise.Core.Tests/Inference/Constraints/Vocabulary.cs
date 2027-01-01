using System.Text;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Constraints;

/// <summary>Vocabularies that are named token by token, and answers written byte by byte.</summary>
internal static class Vocabulary
{
    /// <summary>A token for each byte, by its value, and behind them the one that ends an answer.</summary>
    public static readonly TokenTrie Bytes = Create([.. Enumerable.Range(0, 256).Select(value => new[] { (byte)value })]);

    public const int EndOfBytes = 256;

    /// <summary>The tokens by their numbers, and behind them the one that ends an answer.</summary>
    public static TokenTrie Create(params byte[]?[] tokens)
    {
        SpecialToken end = new("<|end|>", tokens.Length, IsControl: true);
        TokenizerParts parts = new()
        {
            Special = [end],
            Model = new NoModel(),
            Texts = [.. tokens, "<|end|>"u8.ToArray()],
        };
        return new TokenTrie(new TextTokenizer(parts), [end.Token]);
    }

    /// <summary>Takes a text byte by byte, up to the first one that is not allowed.</summary>
    public static (bool IsAllowed, bool IsComplete) Write(OutputConstraint constraint, ReadOnlySpan<byte> text)
    {
        GrammarMatcher matcher = constraint.Match(Bytes);
        foreach (byte value in text)
        {
            if (!matcher.TryAccept(value))
                return (false, false);
        }

        return (true, matcher.IsComplete);
    }

    public static bool Fits(OutputConstraint constraint, string text) =>
        Write(constraint, Encoding.UTF8.GetBytes(text)).IsComplete;

    /// <summary>The tokens that <see cref="GrammarMatcher.Apply"/> leaves.</summary>
    public static int[] Allowed(GrammarMatcher matcher, int columns)
    {
        float[] logits = new float[columns];
        bool any = matcher.Apply(logits);
        int[] allowed = [.. Enumerable.Range(0, columns).Where(i => logits[i] == 0)];
        Assert.Equal(any, allowed.Length > 0);
        return allowed;
    }

    private sealed class NoModel : TokenModel
    {
        internal override void Encode(ReadOnlySpan<byte> word, List<TokenPiece> pieces, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
