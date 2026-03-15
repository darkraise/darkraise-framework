namespace Darkraise.Text.Html.Parsing.Tokens;

/// <summary>
/// Represents a DOCTYPE declaration, e.g. <c>&lt;!DOCTYPE html&gt;</c> or a legacy SGML DOCTYPE.
/// </summary>
/// <param name="name">
/// The DOCTYPE name immediately following <c>&lt;!DOCTYPE</c>, typically <c>html</c>.
/// <see langword="null"/> when the name is missing or could not be parsed.
/// </param>
/// <param name="publicId">
/// The public identifier string declared after the <c>PUBLIC</c> keyword, or
/// <see langword="null"/> when absent.
/// </param>
/// <param name="systemId">
/// The system identifier (URI) declared after the <c>SYSTEM</c> keyword or after the public
/// identifier, or <see langword="null"/> when absent.
/// </param>
/// <param name="forceQuirks">
/// <see langword="true"/> when the parser was forced into quirks mode as a result of this
/// declaration being malformed or absent, matching the HTML5 specification rules.
/// </param>
public sealed class DoctypeToken(string? name, string? publicId, string? systemId, bool forceQuirks)
    : HtmlToken
{
    /// <inheritdoc/>
    public override TokenType Type => TokenType.Doctype;

    /// <summary>
    /// Gets the DOCTYPE name (the identifier immediately after <c>&lt;!DOCTYPE</c>),
    /// or <see langword="null"/> when not present.
    /// </summary>
    public string? Name { get; } = name;

    /// <summary>
    /// Gets the public identifier of the DOCTYPE, or <see langword="null"/> when absent.
    /// Example: <c>-//W3C//DTD HTML 4.01//EN</c>.
    /// </summary>
    public string? PublicId { get; } = publicId;

    /// <summary>
    /// Gets the system identifier (URI) of the DOCTYPE, or <see langword="null"/> when absent.
    /// Example: <c>http://www.w3.org/TR/html4/strict.dtd</c>.
    /// </summary>
    public string? SystemId { get; } = systemId;

    /// <summary>
    /// Gets a value indicating whether this DOCTYPE token forces the document into quirks mode
    /// per the HTML5 parsing specification.
    /// </summary>
    public bool ForceQuirks { get; } = forceQuirks;
}
