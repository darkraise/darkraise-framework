namespace Darkraise.Text.Html.Serialization;

/// <summary>
/// Configuration options that control how the <see cref="HtmlWriter"/> serializes an HTML document or node.
/// </summary>
public sealed class HtmlWriterOptions
{
    /// <summary>
    /// Gets the default options instance.
    /// Produces compact, single-line output with double-quoted attributes and entity encoding enabled.
    /// </summary>
    public static HtmlWriterOptions Default { get; } = new();

    /// <summary>
    /// Gets the options instance that produces human-readable indented output.
    /// Uses four spaces per indent level with system default line endings.
    /// </summary>
    public static HtmlWriterOptions Indented { get; } = new() { Indent = true };

    // -------------------------------------------------------------------------
    // Whitespace
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets or sets a value indicating whether the output should be indented.
    /// When <see langword="true"/>, each nested level is prefixed with
    /// <see cref="IndentSize"/> repetitions of <see cref="IndentChar"/> and
    /// child nodes are separated by <see cref="NewLine"/>.
    /// Defaults to <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// Indentation is suppressed inside raw-text elements (<c>&lt;script&gt;</c>,
    /// <c>&lt;style&gt;</c>) and inside elements that contain only inline content,
    /// so that whitespace-sensitive rendering is not affected.
    /// </remarks>
    public bool Indent { get; init; } = false;

    /// <summary>
    /// Gets or sets the character used to build a single indent unit.
    /// Must be either a space (<c>' '</c>) or a horizontal tab (<c>'\t'</c>).
    /// Defaults to <c>' '</c> (space).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown during validation when the value is neither a space nor a tab.
    /// </exception>
    public char IndentChar { get; init; } = ' ';

    /// <summary>
    /// Gets or sets the number of <see cref="IndentChar"/> characters that make up one indent level.
    /// Must be a positive integer. Defaults to <c>4</c>.
    /// </summary>
    public int IndentSize { get; init; } = 4;

    /// <summary>
    /// Gets or sets the newline sequence inserted between nodes when <see cref="Indent"/> is
    /// <see langword="true"/>. Defaults to <see cref="Environment.NewLine"/>.
    /// </summary>
    public string NewLine { get; init; } = Environment.NewLine;

    // -------------------------------------------------------------------------
    // Void elements
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets or sets a value indicating whether void elements (e.g. <c>&lt;br&gt;</c>,
    /// <c>&lt;img&gt;</c>) are serialized with a self-closing slash, producing output
    /// such as <c>&lt;br /&gt;</c> instead of <c>&lt;br&gt;</c>.
    /// Defaults to <see langword="false"/> (HTML5 style).
    /// </summary>
    public bool SelfCloseVoidElements { get; init; } = false;

    // -------------------------------------------------------------------------
    // Attributes
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets or sets the character used to wrap attribute values.
    /// Must be either a double-quote (<c>'"'</c>) or a single-quote (<c>'\''</c>).
    /// Defaults to <c>'"'</c>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown during validation when the value is neither <c>'"'</c> nor <c>'\''</c>.
    /// </exception>
    public char AttributeQuoteChar { get; init; } = '"';

    /// <summary>
    /// Gets or sets a value indicating whether attributes are emitted in alphabetical order
    /// by attribute name (ordinal, case-sensitive). When <see langword="false"/>, attributes
    /// are emitted in the order they appear in the element's attribute collection.
    /// Defaults to <see langword="false"/>.
    /// </summary>
    public bool SortAttributes { get; init; } = false;

    // -------------------------------------------------------------------------
    // Encoding
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets or sets a value indicating whether HTML special characters in text content
    /// and attribute values are replaced with named or numeric character references.
    /// The characters always encoded are <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>,
    /// and whichever quote character is selected by <see cref="AttributeQuoteChar"/>.
    /// Defaults to <see langword="true"/>.
    /// </summary>
    public bool EncodeEntities { get; init; } = true;

    // -------------------------------------------------------------------------
    // Optional tags
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets or sets a value indicating whether optional closing tags defined by the HTML5
    /// specification (e.g. <c>&lt;/p&gt;</c>, <c>&lt;/li&gt;</c>, <c>&lt;/td&gt;</c>)
    /// may be omitted when they are redundant. Defaults to <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// This option only affects elements whose end tags are explicitly listed as optional
    /// by HTML5. Mandatory end tags are always emitted.
    /// </remarks>
    public bool OmitOptionalTags { get; init; } = false;

    // -------------------------------------------------------------------------
    // Validation
    // -------------------------------------------------------------------------

    /// <summary>
    /// Validates the option values and throws if any combination is invalid.
    /// Called internally by <see cref="HtmlWriter"/> before serialization begins.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when any option value is out of range.</exception>
    internal void Validate()
    {
        if (IndentChar is not ' ' and not '\t')
        {
            throw new ArgumentException(
                $"'{nameof(IndentChar)}' must be a space or tab character.",
                nameof(IndentChar));
        }

        if (IndentSize <= 0)
        {
            throw new ArgumentException(
                $"'{nameof(IndentSize)}' must be greater than zero.",
                nameof(IndentSize));
        }

        if (AttributeQuoteChar is not '"' and not '\'')
        {
            throw new ArgumentException(
                $"'{nameof(AttributeQuoteChar)}' must be a double-quote or single-quote character.",
                nameof(AttributeQuoteChar));
        }
    }
}
