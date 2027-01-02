namespace Darkraise.Text.Html.Parsing.Tokens;

/// <summary>
/// Represents a start (opening) tag token, e.g. <c>&lt;a href="url"&gt;</c> or <c>&lt;br /&gt;</c>.
/// </summary>
/// <param name="tagName">The local name of the element, normalised to lower-case by the tokenizer.</param>
/// <param name="attributes">
/// A dictionary mapping each attribute name to its value.
/// When an attribute is present but has no value the dictionary entry contains an empty string.
/// </param>
/// <param name="isSelfClosing">
/// <see langword="true"/> when the tag ends with <c>/&gt;</c> (XHTML syntax or an explicit self-close).
/// </param>
public sealed class StartTagToken(string tagName, IReadOnlyDictionary<string, string> attributes, bool isSelfClosing) : HtmlToken
{
    /// <inheritdoc/>
    public override TokenType Type => TokenType.StartTag;

    /// <summary>
    /// Gets the local name of the element as it appeared in the source,
    /// normalised to lower-case.
    /// </summary>
    public string TagName { get; } = tagName;

    /// <summary>
    /// Gets a dictionary of attribute name/value pairs present on this tag.
    /// Attribute names are in lower-case. Values have been unquoted and their character
    /// references decoded.
    /// </summary>
    public IReadOnlyDictionary<string, string> Attributes { get; } = attributes;

    /// <summary>
    /// Gets a value indicating whether the tag was written with a self-closing slash
    /// (<c>&lt;tag /&gt;</c>), which means something only in SVG and MathML.
    /// </summary>
    public bool IsSelfClosing { get; } = isSelfClosing;

    /// <summary>Gets whether an attribute was dropped: one given before, or one past the limit.</summary>
    internal bool HasDuplicateAttribute { get; init; }
}
