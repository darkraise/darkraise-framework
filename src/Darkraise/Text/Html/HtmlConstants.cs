namespace Darkraise.Text.Html;

/// <summary>
/// Constants for the HTML DOM model, including void element names, block-level element names,
/// and the standard named character entity map.
/// </summary>
public static class HtmlConstants
{
    /// <summary>
    /// The set of HTML5 void elements — elements that must not have a closing tag and cannot
    /// contain child nodes.
    /// </summary>
    public static readonly IReadOnlySet<string> VoidElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "area",
        "base",
        "br",
        "col",
        "embed",
        "hr",
        "img",
        "input",
        "link",
        "meta",
        "param",
        "source",
        "track",
        "wbr",
    };

    /// <summary>
    /// The set of HTML5 block-level elements. Block elements generate a line break before and
    /// after themselves in normal flow layout.
    /// </summary>
    public static readonly IReadOnlySet<string> BlockElements = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "address",
        "article",
        "aside",
        "blockquote",
        "canvas",
        "dd",
        "details",
        "dialog",
        "div",
        "dl",
        "dt",
        "fieldset",
        "figcaption",
        "figure",
        "footer",
        "form",
        "h1",
        "h2",
        "h3",
        "h4",
        "h5",
        "h6",
        "header",
        "hgroup",
        "hr",
        "li",
        "main",
        "nav",
        "noscript",
        "ol",
        "p",
        "pre",
        "section",
        "summary",
        "table",
        "tbody",
        "td",
        "tfoot",
        "th",
        "thead",
        "tr",
        "ul",
    };

    /// <summary>
    /// The named characters of HTML and what they stand for, one or two characters. The names have neither the ampersand
    /// nor the semicolon.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> NamedEntities = HtmlEntities.All;

    /// <summary>
    /// Returns whether <paramref name="name"/> names an element whose text is raw: <c>script</c>, <c>style</c>, <c>xmp</c>,
    /// <c>iframe</c>, <c>noembed</c>, <c>noframes</c> or <c>plaintext</c>. Such text is read and written verbatim, with no character references. The comparison ignores case.
    /// </summary>
    /// <param name="name">The element name.</param>
    internal static bool IsRawTextElement(string name) => s_rawText.Contains(name);

    private static readonly HashSet<string> s_rawText = new(
        ["script", "style", "xmp", "iframe", "noembed", "noframes", "plaintext"],
        StringComparer.OrdinalIgnoreCase
    );
}
