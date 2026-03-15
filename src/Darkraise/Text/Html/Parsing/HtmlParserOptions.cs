using System.Text;

namespace Darkraise.Text.Html.Parsing;

/// <summary>
/// Configuration options that control how the HTML parser behaves during tokenization and tree construction.
/// </summary>
public sealed class HtmlParserOptions
{
    /// <summary>
    /// Gets a value indicating whether the parser should attempt to fix improperly nested tags.
    /// When <see langword="true"/>, the parser closes open elements automatically when a misnested
    /// end tag is encountered. Defaults to <see langword="true"/>.
    /// </summary>
    public bool FixNestedTags { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether malformed tags that cannot be recovered should be preserved
    /// as raw text rather than silently discarded. Defaults to <see langword="false"/>.
    /// </summary>
    public bool PreserveMalformedTags { get; init; } = false;

    /// <summary>
    /// Gets a value indicating whether void elements (e.g. <c>&lt;br&gt;</c>, <c>&lt;img&gt;</c>)
    /// are treated as self-closing even when the trailing slash is absent.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool AutoCloseVoidElements { get; init; } = true;

    /// <summary>
    /// Gets a value indicating whether leading and trailing whitespace is trimmed from text nodes.
    /// Pure-whitespace text nodes are discarded when this is <see langword="true"/>.
    /// Defaults to <see langword="false"/>.
    /// </summary>
    public bool TrimWhitespace { get; init; } = false;

    /// <summary>
    /// Gets a value indicating whether HTML character references (e.g. <c>&amp;amp;</c>, <c>&amp;#160;</c>)
    /// are decoded to their corresponding Unicode characters in text and attribute values.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool DecodeEntities { get; init; } = true;

    /// <summary>
    /// Gets the <see cref="StringComparison"/> used when comparing tag names.
    /// Defaults to <see cref="StringComparison.OrdinalIgnoreCase"/> to match HTML5 case-insensitivity rules.
    /// </summary>
    public StringComparison TagNameComparison { get; init; } = StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Gets the encoding used when the document does not declare its own charset via a BOM or meta element.
    /// When <see langword="null"/>, <see cref="Encoding.UTF8"/> is assumed.
    /// </summary>
    public Encoding? DefaultEncoding { get; init; }
}
