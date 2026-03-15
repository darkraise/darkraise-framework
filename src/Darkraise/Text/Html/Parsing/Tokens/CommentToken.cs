namespace Darkraise.Text.Html.Parsing.Tokens;

/// <summary>
/// Represents an HTML comment, e.g. <c>&lt;!-- this is a comment --&gt;</c>.
/// </summary>
/// <param name="data">
/// The raw content of the comment, excluding the surrounding <c>&lt;!--</c> and <c>--&gt;</c> delimiters.
/// </param>
public sealed class CommentToken(string data) : HtmlToken
{
    /// <inheritdoc/>
    public override TokenType Type => TokenType.Comment;

    /// <summary>
    /// Gets the text content of the comment, without the <c>&lt;!--</c> and <c>--&gt;</c> delimiters.
    /// </summary>
    public string Data { get; } = data;
}
