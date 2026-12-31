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
    public bool PreserveMalformedTags { get; init; }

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
    public bool TrimWhitespace { get; init; }

    /// <summary>
    /// Gets a value indicating whether line breaks are read as browsers read them: every CR LF pair and every lone CR as
    /// LF (WHATWG HTML §13.2.3.5), and without the line feed that follows a <c>pre</c>, <c>listing</c> or
    /// <c>textarea</c> start tag (§13.2.6.4.7). Defaults to <see langword="false"/>, which keeps them all, so that
    /// markup written from the document holds what was read.
    /// </summary>
    public bool BrowserLineBreaks { get; init; }

    /// <summary>
    /// Gets a value indicating whether the markup is a page whose scripts run: what a <c>noscript</c> holds is then its
    /// text, as in <c>iframe</c>, and none of its elements are made (WHATWG HTML §13.2.6.4.4).
    /// </summary>
    internal bool RunsScripts { get; init; }

    /// <summary>
    /// Gets a value indicating whether a <c>template</c> with a <c>shadowrootmode</c> attribute gives the element it is in a shadow
    /// tree (WHATWG HTML §13.2.6.4.4): in a page, and not in markup that a script gave to <c>innerHTML</c>.
    /// </summary>
    internal bool AllowsShadowTrees { get; init; }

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

    /// <summary>
    /// Gets the most characters of markup parsed: what follows is ignored, as if the markup ended there.
    /// Defaults to 67,108,864.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxInputLength
    {
        get => _maxInputLength;
        init => _maxInputLength = AtLeastOne(value);
    }

    /// <summary>
    /// Gets the most nodes a parse creates. The parse stops at the first token after the count reaches it, so a
    /// document holds at most this many nodes plus those one token creates. An attribute counts as a node on the copies
    /// a parse makes of a formatting element (<c>b</c>, <c>font</c>) left open. Defaults to 1,000,000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxNodes
    {
        get => _maxNodes;
        init => _maxNodes = AtLeastOne(value);
    }

    /// <summary>
    /// Gets the most elements open at once, the document element included. An element opened at this depth closes
    /// the deepest open element first, so it becomes that element's next sibling. Defaults to 256.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxDepth
    {
        get => _maxDepth;
        init => _maxDepth = AtLeastOne(value);
    }

    /// <summary>
    /// Gets the most attributes kept on one element; later ones are ignored. Defaults to 1,024.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxAttributesPerElement
    {
        get => _maxAttributesPerElement;
        init => _maxAttributesPerElement = AtLeastOne(value);
    }

    /// <summary>
    /// When true, an exception inside tree construction propagates instead of being skipped with its token, so a
    /// fuzz target sees it.
    /// </summary>
    internal bool RethrowInternalErrors { get; init; }

    private readonly int _maxInputLength = 64 * 1024 * 1024;
    private readonly int _maxNodes = 1_000_000;
    private readonly int _maxDepth = 256;
    private readonly int _maxAttributesPerElement = 1024;

    private static int AtLeastOne(int value)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        return value;
    }
}
