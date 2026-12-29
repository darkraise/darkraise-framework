using Darkraise.Text.Html.Parsing;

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
    /// The named character references of the HTML standard: the text of each name, which is written without its
    /// <c>;</c>.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> NamedEntities = NamedReferences.Texts;

    /// <summary>
    /// Returns whether <paramref name="name"/> names an element whose text is raw: <c>script</c>, <c>style</c>,
    /// <c>xmp</c>, <c>iframe</c>, <c>noembed</c> or <c>noframes</c>. Such text is read and written verbatim, with no
    /// character references. The comparison ignores case.
    /// </summary>
    /// <param name="name">The element name.</param>
    internal static bool IsRawTextElement(string name) =>
        name.Equals("script", StringComparison.OrdinalIgnoreCase)
        || name.Equals("style", StringComparison.OrdinalIgnoreCase)
        || name.Equals("xmp", StringComparison.OrdinalIgnoreCase)
        || name.Equals("iframe", StringComparison.OrdinalIgnoreCase)
        || name.Equals("noembed", StringComparison.OrdinalIgnoreCase)
        || name.Equals("noframes", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns whether <paramref name="name"/> names an element whose text is escapable raw text: <c>title</c> or
    /// <c>textarea</c>. Such text ends only at the element's own end tag, and its character references are decoded.
    /// The comparison ignores case.
    /// </summary>
    /// <param name="name">The element name.</param>
    internal static bool IsEscapableTextElement(string name) =>
        name.Equals("title", StringComparison.OrdinalIgnoreCase) || name.Equals("textarea", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Returns whether <paramref name="name"/> names an element whose <c>innerHTML</c> is taken as text, with neither
    /// markup nor character references (WHATWG HTML §13.4). <c>noscript</c> is one because a fragment's parser is asked
    /// for by a script. The comparison ignores case.
    /// </summary>
    /// <param name="name">The element name.</param>
    internal static bool IsFragmentRawTextElement(string name) =>
        IsRawTextElement(name)
        || name.Equals("noscript", StringComparison.OrdinalIgnoreCase)
        || name.Equals("plaintext", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The DOCTYPE declaration used for HTML5 documents.
    /// </summary>
    public const string Html5Doctype = "<!DOCTYPE html>";

    /// <summary>
    /// The MIME type for HTML content.
    /// </summary>
    public const string HtmlMimeType = "text/html";

    /// <summary>
    /// The MIME type for XHTML content.
    /// </summary>
    public const string XhtmlMimeType = "application/xhtml+xml";
}
