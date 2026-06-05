namespace Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>
/// Tokenizes source code one line at a time into coloured <see cref="CodeToken"/> spans.
/// </summary>
/// <remarks>
/// Implementations must be stateless apart from the supplied <paramref name="state"/> so a
/// single instance can be shared (the registry caches one per language). The contract:
/// <list type="bullet">
///   <item>Emit a token for <b>every non-whitespace character</b> of the line (fall back to
///   <see cref="TokenKind.Default"/> / <see cref="TokenKind.Punctuation"/>) so nothing renders
///   invisibly. Whitespace need not be emitted.</item>
///   <item>Tokens must be ordered and non-overlapping, with offsets inside the line.</item>
///   <item>Read <paramref name="state"/> on entry to resume a multi-line construct, and write it
///   on exit to describe the line's end-state.</item>
/// </list>
/// </remarks>
public interface ISyntaxTokenizer
{
    /// <summary>The language this tokenizer handles.</summary>
    CodeLanguage Language { get; }

    /// <summary>
    /// Words offered for keyword autocompletion in this language (keywords, built-in types, constants).
    /// Empty by default for markup / plain-text tokenizers.
    /// </summary>
    IReadOnlyCollection<string> CompletionWords => [];

    /// <summary>
    /// Append the tokens for <paramref name="line"/> to <paramref name="output"/>, updating
    /// <paramref name="state"/> from the line's entry context to its exit context.
    /// </summary>
    void Tokenize(string line, ref TokenizerState state, List<CodeToken> output);
}
