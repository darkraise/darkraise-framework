using System.Text;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Text.Html.Core;

/// <summary>
/// Represents the root of an HTML document tree.
/// </summary>
/// <remarks>
/// <para>
/// An <see cref="HtmlDocument"/> is the owner and root of all nodes in the tree.
/// It provides factory methods for creating new nodes (<see cref="CreateElement"/>,
/// <see cref="CreateTextNode"/>, <see cref="CreateComment"/>) and query methods for
/// finding elements by id, tag name, or CSS class.
/// </para>
/// <para>
/// <see cref="Darkraise.Text.Html.Parsing.HtmlParser.Parse(string, Darkraise.Text.Html.Parsing.HtmlParserOptions)"/>
/// parses markup into a document.
/// </para>
/// </remarks>
public class HtmlDocument : HtmlNode
{
    // -------------------------------------------------------------------------
    // Identity
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override HtmlNodeType NodeType => HtmlNodeType.Document;

    /// <inheritdoc/>
    public override string NodeName => "#document";

    /// <inheritdoc/>
    /// <remarks>Document nodes carry no value; always <see langword="null"/>.</remarks>
    public override string? NodeValue
    {
        get => null;
        set { }
    }

    // -------------------------------------------------------------------------
    // Document-level properties
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the <see cref="HtmlElement"/> that is the document element (the <c>&lt;html&gt;</c> tag),
    /// or <see langword="null"/> if the document has no element children.
    /// </summary>
    public HtmlElement? DocumentElement
    {
        get
        {
            var node = _firstChild;
            while (node is not null)
            {
                if (node is HtmlElement element)
                {
                    return element;
                }

                node = node._nextSibling;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets the first <c>&lt;head&gt;</c> element in the document, or <see langword="null"/>.
    /// </summary>
    public HtmlElement? Head
    {
        get
        {
            var heads = GetElementsByTagName("head");
            return heads.Count > 0 ? heads[0] : null;
        }
    }

    /// <summary>
    /// Gets the first <c>&lt;body&gt;</c> element in the document, or <see langword="null"/>.
    /// </summary>
    public HtmlElement? Body
    {
        get
        {
            var bodies = GetElementsByTagName("body");
            return bodies.Count > 0 ? bodies[0] : null;
        }
    }

    /// <summary>
    /// Gets the <see cref="HtmlDocumentType"/> node declared in this document, or <see langword="null"/>.
    /// </summary>
    public HtmlDocumentType? DocumentType
    {
        get
        {
            var node = _firstChild;
            while (node is not null)
            {
                if (node is HtmlDocumentType docType)
                {
                    return docType;
                }

                node = node._nextSibling;
            }

            return null;
        }
    }

    /// <summary>
    /// Gets or sets the character encoding declared for this document.
    /// Defaults to <see cref="Encoding.UTF8"/>.
    /// </summary>
    public Encoding Encoding { get; set; } = Encoding.UTF8;

    /// <summary>
    /// Whether browsers show the document as those of the last century did, since its document type is missing or an old one
    /// (HTML's "quirks mode").
    /// </summary>
    public bool IsQuirksMode { get; internal set; }

    /// <summary>
    /// Whether a line is as high as what stands on it and no higher: in quirks mode, and in the "limited-quirks mode" of the
    /// transitional document types.
    /// </summary>
    internal bool HasQuirkyLines
    {
        get => IsQuirksMode || _hasQuirkyLines;
        set => _hasQuirkyLines = value;
    }

    private bool _hasQuirkyLines;

    /// <summary>Told of every change to this document's nodes; null for none.</summary>
    internal IHtmlMutationObserver? MutationObserver { get; set; }

    /// <summary>Whether a node of the document ever was the host of a shadow tree.</summary>
    internal bool HasShadowTrees { get; set; }

    /// <summary>What a document that a script made says of itself; null for one that a page shows.</summary>
    internal InertDocument? Inert { get; set; }

    /// <summary>
    /// The document that the contents of this one's <c>template</c> elements belong to (HTML's template contents owner
    /// document); null for this one itself.
    /// </summary>
    internal HtmlDocument? ContentsDocument { get; set; }

    /// <summary>The caps of <see cref="HtmlParserOptions"/> the parse that made this document reached.</summary>
    internal HtmlParseLimits LimitsHit { get; set; }

    /// <summary>How many nodes the parse made, as <see cref="HtmlParserOptions.MaxNodes"/> counts them.</summary>
    internal int ParsedNodes { get; set; }

    /// <summary>How many characters of markup it read.</summary>
    internal int ParsedLength { get; set; }

    /// <summary>The script the markup ended in, which does not run (WHATWG HTML §13.2.6.4.8); null when it closed them.</summary>
    internal HtmlElement? UnclosedScript { get; set; }

    // -------------------------------------------------------------------------
    // Content
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override string InnerText
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var node in ChildNodes)
            {
                sb.Append(node.InnerText);
            }

            return sb.ToString();
        }
    }

    /// <inheritdoc/>
    public override string InnerHtml => HtmlWriter.OuterMarkup(this);

    /// <inheritdoc/>
    public override string OuterHtml => HtmlWriter.OuterMarkup(this);

    // -------------------------------------------------------------------------
    // Factory methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Creates a new <see cref="HtmlElement"/> with the given tag name, owned by this document.
    /// The new node is <em>not</em> inserted into the tree; the caller must attach it explicitly.
    /// </summary>
    /// <param name="tagName">The element tag name (case-insensitive).</param>
    public HtmlElement CreateElement(string tagName)
    {
        var element = new HtmlElement(tagName);
        element.IsReadWithoutScripts = Inert is not null && element.LocalName == "noscript";
        element.SetOwnerDocument(this);
        return element;
    }

    /// <summary>
    /// Creates a new <see cref="HtmlTextNode"/> with the given text, owned by this document.
    /// The new node is <em>not</em> inserted into the tree.
    /// </summary>
    /// <param name="text">The characters of the node, not escaped: they are escaped when the node is written.</param>
    public HtmlTextNode CreateTextNode(string text = "")
    {
        var node = new HtmlTextNode(text);
        node.SetOwnerDocument(this);
        return node;
    }

    /// <summary>
    /// Creates a new <see cref="HtmlComment"/> with the given data, owned by this document.
    /// The new node is <em>not</em> inserted into the tree.
    /// </summary>
    /// <param name="data">The comment body (without <c>&lt;!--</c>/<c>--&gt;</c> delimiters).</param>
    public HtmlComment CreateComment(string data = "")
    {
        var node = new HtmlComment(data);
        node.SetOwnerDocument(this);
        return node;
    }

    /// <summary>
    /// Creates a new <see cref="HtmlDocumentType"/> node owned by this document.
    /// The new node is <em>not</em> inserted into the tree.
    /// </summary>
    /// <param name="name">The doctype name (e.g. <c>html</c>).</param>
    /// <param name="publicId">The public identifier, or an empty string.</param>
    /// <param name="systemId">The system identifier, or an empty string.</param>
    public HtmlDocumentType CreateDocumentType(string name = "html", string publicId = "", string systemId = "")
    {
        var node = new HtmlDocumentType(name, publicId, systemId);
        node.SetOwnerDocument(this);
        return node;
    }

    // -------------------------------------------------------------------------
    // Query methods
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns the first element in the document whose <c>id</c> attribute matches
    /// <paramref name="id"/>, or <see langword="null"/> if no such element exists.
    /// The comparison is case-sensitive.
    /// </summary>
    /// <param name="id">The element id to search for.</param>
    public HtmlElement? GetElementById(string id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        foreach (var element in DescendantElements())
        {
            if (element.Id == id)
            {
                return element;
            }
        }

        return null;
    }

    /// <summary>
    /// Returns all elements in the document whose tag name matches <paramref name="tagName"/>.
    /// The comparison is case-insensitive.  Pass <c>"*"</c> to return all elements.
    /// </summary>
    /// <param name="tagName">The tag name to match (case-insensitive), or <c>"*"</c> for all elements.</param>
    public IReadOnlyList<HtmlElement> GetElementsByTagName(string tagName)
    {
        if (string.IsNullOrEmpty(tagName))
        {
            return [];
        }

        var matchAll = tagName == "*";
        var result = new List<HtmlElement>();

        foreach (var element in DescendantElements())
        {
            if (matchAll || element.LocalName.Equals(tagName, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(element);
            }
        }

        return result;
    }

    /// <summary>
    /// Returns all elements in the document that have <paramref name="className"/> as one of
    /// their CSS class names.  Multiple class names may be provided separated by whitespace,
    /// in which case only elements that carry <em>all</em> of the listed names are returned.
    /// </summary>
    /// <param name="className">One or more space-separated CSS class names.</param>
    public IReadOnlyList<HtmlElement> GetElementsByClassName(string className)
    {
        if (string.IsNullOrWhiteSpace(className))
        {
            return [];
        }

        var required = className.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (required.Length == 0)
        {
            return [];
        }

        var result = new List<HtmlElement>();

        foreach (var element in DescendantElements())
        {
            var classList = element.ClassList;
            var allMatch = true;

            foreach (var cls in required)
            {
                var found = false;
                foreach (var c in classList)
                {
                    if (string.Equals(c, cls, StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    allMatch = false;
                    break;
                }
            }

            if (allMatch)
            {
                result.Add(element);
            }
        }

        return result;
    }

    // -------------------------------------------------------------------------
    // Parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Parses an HTML string and returns the resulting document.
    /// </summary>
    /// <param name="html">The raw HTML markup to parse.</param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use default options.
    /// </param>
    /// <returns>A new <see cref="HtmlDocument"/> representing the parsed document.</returns>
    public static HtmlDocument Parse(string html, HtmlParserOptions? options = null) => HtmlParser.Parse(html, options);

    /// <summary>
    /// Parses HTML from a <see cref="Stream"/> using the specified encoding.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="encoding">
    /// The character encoding to use.  When <see langword="null"/>, UTF-8 is assumed
    /// unless a BOM or a <c>&lt;meta charset&gt;</c> declaration is present.
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use default options.
    /// </param>
    /// <returns>A new <see cref="HtmlDocument"/> representing the parsed document.</returns>
    public static HtmlDocument Parse(Stream stream, Encoding? encoding = null, HtmlParserOptions? options = null) =>
        HtmlParser.Parse(stream, encoding, options);

    /// <summary>
    /// Parses HTML from a file at the given path.
    /// </summary>
    /// <param name="path">The path to the HTML file.</param>
    /// <param name="encoding">
    /// The character encoding to use, or <see langword="null"/> to auto-detect.
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use default options.
    /// </param>
    /// <returns>A new <see cref="HtmlDocument"/> representing the parsed document.</returns>
    public static HtmlDocument ParseFile(string path, Encoding? encoding = null, HtmlParserOptions? options = null) =>
        HtmlParser.ParseFile(path, encoding, options);

    // -------------------------------------------------------------------------
    // Serialisation
    // -------------------------------------------------------------------------

    /// <summary>
    /// Serialises this document to an HTML string: the same as <see cref="OuterHtml"/>. Text and attribute values
    /// are escaped, and a tree of any nesting depth is written.
    /// </summary>
    public string ToHtml() => OuterHtml;

    /// <summary>
    /// Saves this document to the file at <paramref name="path"/> using <see cref="Encoding"/>.
    /// The markup is <see cref="OuterHtml"/>: text and attribute values are escaped, and a tree of any nesting
    /// depth is written. A character of text or of an attribute value that <see cref="Encoding"/> cannot represent
    /// is written as a numeric character reference (<c>&amp;#x4E2D;</c>); text inside raw-text elements such as <c>script</c> and comments are left to the
    /// encoding.
    /// </summary>
    /// <param name="path">The destination file path.  The file is created or overwritten.</param>
    public void Save(string path)
    {
        File.WriteAllText(path, HtmlWriter.OuterMarkup(this, Encoding), Encoding);
    }

    /// <summary>
    /// Writes this document to the provided <see cref="Stream"/> using <see cref="Encoding"/>.
    /// The markup is <see cref="OuterHtml"/>: text and attribute values are escaped, and a tree of any nesting
    /// depth is written. A character of text or of an attribute value that <see cref="Encoding"/> cannot represent
    /// is written as a numeric character reference (<c>&amp;#x4E2D;</c>); text inside raw-text elements such as <c>script</c> and comments are left to the
    /// encoding.
    /// </summary>
    /// <param name="stream">The stream to write to.</param>
    public void Save(Stream stream)
    {
        using var writer = new StreamWriter(stream, Encoding, leaveOpen: true);
        writer.Write(HtmlWriter.OuterMarkup(this, Encoding));
    }

    /// <summary>
    /// Asynchronously saves this document to the file at <paramref name="path"/>.
    /// The markup is <see cref="OuterHtml"/>: text and attribute values are escaped, and a tree of any nesting
    /// depth is written. A character of text or of an attribute value that <see cref="Encoding"/> cannot represent
    /// is written as a numeric character reference (<c>&amp;#x4E2D;</c>); text inside raw-text elements such as <c>script</c> and comments are left to the
    /// encoding.
    /// </summary>
    /// <param name="path">The destination file path.  The file is created or overwritten.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        await File.WriteAllTextAsync(path, HtmlWriter.OuterMarkup(this, Encoding), Encoding, cancellationToken);
    }

    /// <summary>
    /// Asynchronously writes this document to the provided <see cref="Stream"/>.
    /// The markup is <see cref="OuterHtml"/>: text and attribute values are escaped, and a tree of any nesting
    /// depth is written. A character of text or of an attribute value that <see cref="Encoding"/> cannot represent
    /// is written as a numeric character reference (<c>&amp;#x4E2D;</c>); text inside raw-text elements such as <c>script</c> and comments are left to the
    /// encoding.
    /// </summary>
    /// <param name="stream">The stream to write to.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    public async Task SaveAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        await using var writer = new StreamWriter(stream, Encoding, leaveOpen: true);
        await writer.WriteAsync(HtmlWriter.OuterMarkup(this, Encoding).AsMemory(), cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Cloning
    // -------------------------------------------------------------------------

    /// <inheritdoc/>
    public override HtmlNode Clone(bool deep = true)
    {
        var clone = new HtmlDocument
        {
            Encoding = Encoding,
            IsQuirksMode = IsQuirksMode,
            HasQuirkyLines = HasQuirkyLines,
        };
        clone.SetOwnerDocument(null);

        if (deep)
        {
            var child = _firstChild;
            while (child is not null)
            {
                var childClone = child.Clone(deep: true);
                clone.AppendChild(childClone);
                child = child._nextSibling;
            }
        }

        return clone;
    }

    // -------------------------------------------------------------------------
    // Overrides
    // -------------------------------------------------------------------------

    /// <summary>Returns the full HTML markup of the document.</summary>
    /// <remarks>
    /// Never throws for raw text: where <see cref="OuterHtml"/> would throw <see cref="HtmlDomException"/> because the
    /// content of a raw-text element (<c>script</c>, <c>iframe</c>) holds its own end tag, that content is written with
    /// <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> escaped.
    /// </remarks>
    public override string ToString() => HtmlWriter.OuterMarkup(this, escapeRefusedRawText: true);
}
