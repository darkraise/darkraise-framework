namespace Darkraise.Text.Html.Parsing.Tokens;

/// <summary>
/// Represents an end (closing) tag token, e.g. <c>&lt;/div&gt;</c>.
/// </summary>
/// <param name="tagName">The local name of the element being closed, normalised to lower-case.</param>
public sealed class EndTagToken(string tagName) : HtmlToken
{
    /// <inheritdoc/>
    public override TokenType Type => TokenType.EndTag;

    /// <summary>
    /// Gets the local name of the element being closed, normalised to lower-case.
    /// </summary>
    public string TagName { get; } = tagName;
}
