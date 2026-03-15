namespace Darkraise.Text.Html.XPath;

/// <summary>
/// Represents a single lexical unit (token) produced by the <see cref="XPathLexer"/> from
/// an XPath expression string.
/// </summary>
/// <param name="Type">The kind of the token.</param>
/// <param name="Value">
/// The raw text of the token as it appeared in the source expression.
/// For <see cref="XPathTokenType.StringLiteral"/> tokens this is the content between the
/// delimiting quote characters, not including the quotes themselves.
/// For all other token types this is the verbatim source text.
/// </param>
/// <param name="Position">
/// The zero-based character offset within the source expression at which this token begins.
/// </param>
internal sealed record XPathToken(XPathTokenType Type, string Value, int Position)
{
    /// <summary>
    /// Returns a string representation of this token suitable for diagnostic messages.
    /// </summary>
    public override string ToString() => $"{Type}({Value}) @{Position}";
}
