namespace Darkraise.Text.Html.Parsing.Tokens;

/// <summary>
/// Represents a run of character data between markup tags.
/// </summary>
/// <param name="text">
/// The text content. Character references have been decoded, except inside <c>script</c>,
/// <c>style</c> and <c>xmp</c>.
/// </param>
public sealed class TextToken(string text) : HtmlToken
{
    /// <inheritdoc/>
    public override TokenType Type => TokenType.Text;

    /// <summary>
    /// Gets the text content of this node. When <see cref="HtmlParserOptions.TrimWhitespace"/>
    /// is enabled this value has already been trimmed by the tokenizer.
    /// </summary>
    public string Text { get; } = text;

    /// <summary>
    /// Gets a value indicating whether <see cref="Text"/> consists entirely of whitespace
    /// characters (space, tab, CR, LF, or form-feed).
    /// </summary>
    public bool IsWhitespace => IsHtmlWhitespace(Text);

    internal static bool IsHtmlWhitespace(string text) => !text.AsSpan().ContainsAnyExcept(" \t\r\n\f");
}
