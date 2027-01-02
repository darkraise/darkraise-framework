namespace Darkraise.Inference.Tokenization;

/// <summary>
/// The tokens of Gemma's vocabulary that are pieces of plain text. Its files list them with the signs that steer the model, but
/// a model has learned to see them in every text, and they mean nothing else there.
/// </summary>
internal static class ContentTokens
{
    private const int LongestRun = 31;

    private static readonly HashSet<string> Tags = MakeTags();

    /// <summary>Marks the tokens among others, in which a <c>\u2581</c> may stand for a space.</summary>
    internal static List<SpecialToken> Mark(IReadOnlyCollection<SpecialToken> tokens)
    {
        // A file can list a run with both characters, and only one of them can have the text.
        HashSet<string> texts = new(tokens.Select(token => token.Text), StringComparer.Ordinal);
        return
        [
            .. tokens.Select(token =>
            {
                string text = token.Text.Replace(SentencePieceModel.Space, ' ');
                return token.IsControl || !IsContent(text) || (text != token.Text && !texts.Add(text))
                    ? token
                    : token with
                    {
                        Text = text,
                        IsContent = true,
                    };
            }),
        ];
    }

    private static bool IsContent(string text) =>
        Tags.Contains(text)
        || text.Length is > 0 and <= LongestRun && text[0] is '\n' or '\t' or ' ' && text.AsSpan().TrimStart(text[0]).IsEmpty;

    private static HashSet<string> MakeTags()
    {
        string[] pairs =
        [
            "table caption thead tbody tfoot tr th td h1 h2 h3 h4 h5 h6 blockquote strong em b i u s sub sup code",
            "a html body img span bbox ul li div iframe footer",
        ];
        return [.. pairs.SelectMany(names => names.Split(' ')).SelectMany(name => new[] { $"<{name}>", $"</{name}>" })];
    }
}
