namespace Darkraise.Text.Html.Parsing.Tokens;

/// <summary>
/// Represents a run of character data between markup tags.
/// </summary>
/// <param name="text">
/// The raw text content. Character references will have been decoded if
/// <see cref="HtmlParserOptions.DecodeEntities"/> is enabled.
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
    public bool IsWhitespace => string.IsNullOrWhiteSpace(Text);
}
