using System.Globalization;
using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Serialization;

/// <summary>
/// Serializes an <see cref="HtmlDocument"/> or individual <see cref="HtmlNode"/> to
/// HTML markup. Supports both compact (minified) and indented output, configurable
/// attribute quoting, and optional-tag omission; text and attribute values are always escaped.
/// </summary>
/// <remarks>
/// <para>
/// Use the static convenience overloads (<see cref="Write(HtmlDocument, HtmlWriterOptions?)"/>,
/// <see cref="Write(HtmlNode, HtmlWriterOptions?)"/>) when a string result is sufficient.
/// Use <see cref="WriteTo(HtmlDocument, TextWriter, HtmlWriterOptions?)"/> or
/// <see cref="WriteToStream"/> for streaming scenarios that avoid large intermediate strings.
/// </para>
/// <para>
/// <see cref="HtmlWriter"/> is stateless — every call is independent and the same instance
/// (or the static methods) may be called from multiple threads simultaneously.
/// </para>
/// </remarks>
public sealed class HtmlWriter
{
    // -------------------------------------------------------------------------
    // Elements whose optional closing tag may be omitted (HTML5 §8.1.2.4).
    // Each entry lists the set of following sibling or parent close events that
    // allow the end tag to be skipped.
    // -------------------------------------------------------------------------

    private static readonly HashSet<string> OptionalClosingTagElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "colgroup",
        "dd",
        "dt",
        "li",
        "optgroup",
        "option",
        "p",
        "rb",
        "rp",
        "rt",
        "rtc",
        "tbody",
        "td",
        "tfoot",
        "th",
        "thead",
        "tr",
    };

    // -------------------------------------------------------------------------
    // String → string overloads
    // -------------------------------------------------------------------------

    /// <summary>
    /// Serializes the entire <paramref name="doc"/> to an HTML string.
    /// </summary>
    /// <param name="doc">The document to serialize.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <returns>The full HTML markup of the document.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="doc"/> is <see langword="null"/>.</exception>
    /// <exception cref="HtmlDomException">Thrown when the content of a raw-text element (<c>script</c>, <c>iframe</c>) contains its own end tag.</exception>
    public static string Write(HtmlDocument doc, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();

        var sb = new StringBuilder(4096);
        using var writer = new StringWriter(sb);
        WriteDocumentTo(doc, writer, resolvedOptions, probe: null, escapeRefused: false);
        return sb.ToString();
    }

    /// <summary>
    /// Serializes a single <paramref name="node"/> (and its descendants) to an HTML string.
    /// </summary>
    /// <param name="node">The node to serialize.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <returns>The HTML markup of the node.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="node"/> is <see langword="null"/>.</exception>
    /// <exception cref="HtmlDomException">Thrown when the content of a raw-text element (<c>script</c>, <c>iframe</c>) contains its own end tag.</exception>
    public static string Write(HtmlNode node, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(node);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();

        var sb = new StringBuilder(512);
        using var writer = new StringWriter(sb);
        WriteOwnNode(node, writer, resolvedOptions, probe: null, escapeRefused: false);
        return sb.ToString();
    }

    // -------------------------------------------------------------------------
    // TextWriter overloads
    // -------------------------------------------------------------------------

    /// <summary>
    /// Serializes the entire <paramref name="doc"/> to the provided <paramref name="writer"/>.
    /// </summary>
    /// <param name="doc">The document to serialize.</param>
    /// <param name="writer">The destination <see cref="TextWriter"/>.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="doc"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlDomException">Thrown when the content of a raw-text element (<c>script</c>, <c>iframe</c>) contains its own end tag. The markup written before that element stays in the destination; build the string with
    /// <see cref="Write(HtmlDocument, HtmlWriterOptions?)"/> first when the destination must not receive partial output.</exception>
    public static void WriteTo(HtmlDocument doc, TextWriter writer, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);

        ArgumentNullException.ThrowIfNull(writer);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();
        WriteDocumentTo(doc, writer, resolvedOptions, probe: null, escapeRefused: false);
    }

    /// <summary>
    /// Serializes a single <paramref name="node"/> (and its descendants) to the provided
    /// <paramref name="writer"/>.
    /// </summary>
    /// <param name="node">The node to serialize.</param>
    /// <param name="writer">The destination <see cref="TextWriter"/>.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="node"/> or <paramref name="writer"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlDomException">Thrown when the content of a raw-text element (<c>script</c>, <c>iframe</c>) contains its own end tag. The markup written before that element stays in the destination; build the string with
    /// <see cref="Write(HtmlNode, HtmlWriterOptions?)"/> first when the destination must not receive partial output.</exception>
    public static void WriteTo(HtmlNode node, TextWriter writer, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(node);

        ArgumentNullException.ThrowIfNull(writer);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();
        WriteOwnNode(node, writer, resolvedOptions, probe: null, escapeRefused: false);
    }

    // -------------------------------------------------------------------------
    // Stream overload
    // -------------------------------------------------------------------------

    /// <summary>
    /// Serializes the entire <paramref name="doc"/> to the provided <paramref name="stream"/>.
    /// </summary>
    /// <param name="doc">The document to serialize.</param>
    /// <param name="stream">The destination <see cref="Stream"/>.</param>
    /// <param name="encoding">
    /// The character encoding to use when writing to the stream.
    /// When <see langword="null"/>, the document's own <see cref="HtmlDocument.Encoding"/>
    /// is used; if that is also <see langword="null"/>, <see cref="Encoding.UTF8"/> is assumed.
    /// A character of text or of an attribute value that this encoding cannot represent is written as a
    /// numeric character reference (<c>&amp;#x4E2D;</c>); text inside raw-text elements such as
    /// <c>script</c>, comments, names and the doctype are left to the encoding.
    /// </param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="doc"/> or <paramref name="stream"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="HtmlDomException">Thrown when the content of a raw-text element (<c>script</c>, <c>iframe</c>) contains its own end tag. The markup written before that element stays in the destination; build the string with
    /// <see cref="Write(HtmlDocument, HtmlWriterOptions?)"/> first when the destination must not receive partial output.</exception>
    public static void WriteToStream(
        HtmlDocument doc,
        Stream stream,
        Encoding? encoding = null,
        HtmlWriterOptions? options = null
    )
    {
        ArgumentNullException.ThrowIfNull(doc);

        ArgumentNullException.ThrowIfNull(stream);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();

        var effectiveEncoding = encoding ?? doc.Encoding ?? Encoding.UTF8;
        using var textWriter = new StreamWriter(stream, effectiveEncoding, leaveOpen: true);
        WriteDocumentTo(doc, textWriter, resolvedOptions, RepresentabilityProbe.For(effectiveEncoding), escapeRefused: false);
    }

    // -------------------------------------------------------------------------
    // Async string overloads
    // -------------------------------------------------------------------------

    /// <summary>
    /// Asynchronously serializes the entire <paramref name="doc"/> to an HTML string.
    /// </summary>
    /// <param name="doc">The document to serialize.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task whose result is the full HTML markup of the document.</returns>
    public static Task<string> WriteAsync(
        HtmlDocument doc,
        HtmlWriterOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Serialization itself is synchronous (pure string building); wrap in
        // Task.FromResult so callers can await without a thread-pool hop.
        return Task.FromResult(Write(doc, options));
    }

    /// <summary>
    /// Asynchronously serializes a single <paramref name="node"/> (and its descendants)
    /// to an HTML string.
    /// </summary>
    /// <param name="node">The node to serialize.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>A task whose result is the HTML markup of the node.</returns>
    public static Task<string> WriteAsync(
        HtmlNode node,
        HtmlWriterOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Write(node, options));
    }

    // -------------------------------------------------------------------------
    // Async TextWriter overloads
    // -------------------------------------------------------------------------

    /// <summary>
    /// Asynchronously serializes the entire <paramref name="doc"/> to the provided
    /// <paramref name="writer"/>.
    /// </summary>
    /// <param name="doc">The document to serialize.</param>
    /// <param name="writer">The destination <see cref="TextWriter"/>.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <exception cref="HtmlDomException">Thrown when the content of a raw-text element (<c>script</c>, <c>iframe</c>) contains its own end tag.</exception>
    public static async Task WriteToAsync(
        HtmlDocument doc,
        TextWriter writer,
        HtmlWriterOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(doc);

        ArgumentNullException.ThrowIfNull(writer);

        cancellationToken.ThrowIfCancellationRequested();

        // Build the full markup on a StringBuilder first, then flush to the
        // writer in a single async write, avoiding per-node async overhead.
        var html = Write(doc, options);
        await writer.WriteAsync(html.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Asynchronously serializes a single <paramref name="node"/> (and its descendants)
    /// to the provided <paramref name="writer"/>.
    /// </summary>
    /// <param name="node">The node to serialize.</param>
    /// <param name="writer">The destination <see cref="TextWriter"/>.</param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <exception cref="HtmlDomException">Thrown when the content of a raw-text element (<c>script</c>, <c>iframe</c>) contains its own end tag.</exception>
    public static async Task WriteToAsync(
        HtmlNode node,
        TextWriter writer,
        HtmlWriterOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(node);

        ArgumentNullException.ThrowIfNull(writer);

        cancellationToken.ThrowIfCancellationRequested();

        var html = Write(node, options);
        await writer.WriteAsync(html.AsMemory(), cancellationToken).ConfigureAwait(false);
    }

    // -------------------------------------------------------------------------
    // Markup of the node properties
    // -------------------------------------------------------------------------

    /// <summary>
    /// Writes <paramref name="node"/> and its descendants with <see cref="HtmlWriterOptions.Default"/> at depth 0.
    /// Text is escaped unless its parent element is a raw-text element. With an <paramref name="encoding"/> that is
    /// not a Unicode encoding, a character of escaped text or of an attribute value that it cannot represent is
    /// written as a numeric character reference. With <paramref name="escapeRefusedRawText"/>, raw text that holds
    /// its element's own end tag is written escaped instead of refused.
    /// </summary>
    /// <exception cref="HtmlDomException">
    /// Without <paramref name="escapeRefusedRawText"/>, the content of a raw-text (<c>script</c>, <c>iframe</c>)
    /// element holds its own end tag.
    /// </exception>
    internal static string OuterMarkup(HtmlNode node, Encoding? encoding = null, bool escapeRefusedRawText = false)
    {
        using var writer = new StringWriter();
        WriteOwnNode(node, writer, HtmlWriterOptions.Default, RepresentabilityProbe.For(encoding), escapeRefusedRawText);
        return writer.ToString();
    }

    /// <summary>
    /// Writes each child of <paramref name="node"/> with <see cref="HtmlWriterOptions.Default"/> at depth 0; for a
    /// text node, the same as <see cref="OuterMarkup"/>.
    /// </summary>
    internal static string InnerMarkup(HtmlNode node)
    {
        if (node is HtmlTextNode)
        {
            return OuterMarkup(node);
        }

        var rawElement = node is HtmlElement element && HasRawText(element) ? element : null;
        using var writer = new StringWriter();
        for (var child = FirstChildToWrite(node); child is not null; child = child.NextSibling)
        {
            WriteNodeTo(
                child,
                writer,
                HtmlWriterOptions.Default,
                depth: 0,
                rawElement is not null,
                probe: null,
                escapeRefused: false
            );
        }

        var markup = writer.ToString();
        if (rawElement is not null && IsRefusedRawText(markup, rawElement.LocalName))
        {
            throw OwnEndTag(rawElement);
        }

        return markup;
    }

    /// <summary>
    /// Returns <paramref name="value"/> escaped for an attribute value quoted with <c>"</c>: <c>&amp;</c>,
    /// <c>&lt;</c>, <c>&gt;</c> and <c>"</c>.
    /// </summary>
    internal static string EscapeAttributeValue(string value)
    {
        using var writer = new StringWriter();
        WriteEncodedAttributeValue(value, writer, '"', probe: null);
        return writer.ToString();
    }

    private static void WriteOwnNode(
        HtmlNode node,
        TextWriter writer,
        HtmlWriterOptions options,
        RepresentabilityProbe? probe,
        bool escapeRefused
    )
    {
        if (node.ParentNode is not HtmlElement parent || !HasRawText(parent))
        {
            WriteNodeTo(node, writer, options, depth: 0, parentIsRaw: false, probe, escapeRefused);
            return;
        }

        using var buffer = new StringWriter();
        WriteNodeTo(node, buffer, options, depth: 0, parentIsRaw: true, probe, escapeRefused);
        WriteRawContent(parent, buffer.ToString(), writer, escapeRefused);
    }

    // A style or script inside SVG or MathML is read as ordinary markup, so its text is written escaped.
    private static bool HasRawText(HtmlElement element) =>
        !element.IsSvg && !element.IsMathMl && HtmlConstants.IsRawTextElement(element.LocalName);

    private static void WriteRawContent(HtmlElement rawElement, string content, TextWriter writer, bool escapeRefused)
    {
        if (!IsRefusedRawText(content, rawElement.LocalName))
        {
            writer.Write(content);
            return;
        }

        if (!escapeRefused)
        {
            throw OwnEndTag(rawElement);
        }

        foreach (var c in content)
        {
            switch (c)
            {
                case '&':
                    writer.Write("&amp;");
                    break;
                case '<':
                    writer.Write("&lt;");
                    break;
                case '>':
                    writer.Write("&gt;");
                    break;
                default:
                    writer.Write(c);
                    break;
            }
        }
    }

    // Whether raw text would not be read back as it is: it has an end tag of its own, or is a script whose end the comment it
    // opens would hide (HTML §13.2.5.17 to §13.2.5.31, as HtmlTokenizer reads it).
    private static bool IsRefusedRawText(string content, string name)
    {
        if (name != "script" || !content.Contains("<!--", StringComparison.Ordinal))
            return ContainsOwnEndTag(content, name);
        (bool isEscaped, bool isInner) = (false, false);
        for (int i = content.IndexOf("<!--", StringComparison.Ordinal); i < content.Length; i++)
        {
            if (content[i] == '>')
            {
                if (content.AsSpan(0, i).EndsWith("--"))
                    (isEscaped, isInner) = (false, false);
            }
            else if (content[i] != '<')
                continue;
            else if (IsTagAt(content, i, "</", name))
            {
                if (!isInner)
                    return true;
                isInner = false;
            }
            else if (!isEscaped)
                isEscaped = string.CompareOrdinal(content, i, "<!--", 0, 4) == 0;
            else if (IsTagAt(content, i, "<", name))
                isInner = true;
        }
        return isInner || ContainsOwnEndTag(content[..content.IndexOf("<!--", StringComparison.Ordinal)], name);
    }

    private static bool IsTagAt(string content, int at, string opening, string name)
    {
        int after = at + opening.Length + name.Length;
        return after < content.Length
            && string.CompareOrdinal(content, at, opening, 0, opening.Length) == 0
            && string.Compare(content, at + opening.Length, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0
            && content[after] is '\t' or '\n' or '\f' or '\r' or ' ' or '/' or '>';
    }

    private static bool ContainsOwnEndTag(string content, string name)
    {
        for (
            var at = content.IndexOf("</", StringComparison.Ordinal);
            at >= 0;
            at = content.IndexOf("</", at + 2, StringComparison.Ordinal)
        )
        {
            if (IsTagAt(content, at, "</", name))
            {
                return true;
            }
        }

        return false;
    }

    private static HtmlDomException OwnEndTag(HtmlElement rawElement) =>
        new($"The content of a <{rawElement.LocalName}> element contains its own end tag and cannot be written as raw text.");

    // -------------------------------------------------------------------------
    // Core document serialization
    // -------------------------------------------------------------------------

    /// <summary>The first child written for <paramref name="node"/>: a <c>template</c> element writes its content.</summary>
    private static HtmlNode? FirstChildToWrite(HtmlNode node) =>
        node is HtmlElement { CreatedTemplateContent: { } content } ? content.FirstChild : node.FirstChild;

    private static void WriteDocumentTo(
        HtmlNode doc,
        TextWriter writer,
        HtmlWriterOptions options,
        RepresentabilityProbe? probe,
        bool escapeRefused
    )
    {
        var node = doc.FirstChild;
        var first = true;

        while (node is not null)
        {
            if (!first && options.Indent)
            {
                writer.Write(options.NewLine);
            }

            WriteNodeTo(node, writer, options, depth: 0, parentIsRaw: false, probe, escapeRefused);
            first = false;
            node = node.NextSibling;
        }
    }

    // -------------------------------------------------------------------------
    // Core node dispatch
    // -------------------------------------------------------------------------

    private enum ElementPhase
    {
        StartTagDue,
        ChildrenInProgress,
        EndTagDue,
    }

    private struct ElementFrame(HtmlElement element, int depth, bool parentIsRaw)
    {
        internal readonly HtmlElement Element = element;
        internal readonly int Depth = depth;
        internal readonly bool ParentIsRaw = parentIsRaw;
        internal ElementPhase Phase = ElementPhase.StartTagDue;
        internal bool IsRaw;
        internal bool HasBlockChildren;
        internal HtmlNode? NextChild;
        internal TextWriter? Outer;
    }

    private static void WriteNodeTo(
        HtmlNode node,
        TextWriter writer,
        HtmlWriterOptions options,
        int depth,
        bool parentIsRaw,
        RepresentabilityProbe? probe,
        bool escapeRefused
    )
    {
        if (node is not HtmlElement root)
        {
            WriteNonElement(node, writer, options, depth, parentIsRaw, probe, escapeRefused);
            return;
        }

        var frames = new Stack<ElementFrame>();
        frames.Push(new ElementFrame(root, depth, parentIsRaw));

        while (frames.Count > 0)
        {
            var frame = frames.Pop();
            var element = frame.Element;

            switch (frame.Phase)
            {
                case ElementPhase.StartTagDue:
                    if (!WriteStartTag(element, writer, options, frame.Depth, frame.ParentIsRaw, probe))
                    {
                        break;
                    }

                    frame.IsRaw = HasRawText(element);
                    frame.HasBlockChildren = !frame.IsRaw && HasBlockChildren(element);
                    if (frame.IsRaw)
                    {
                        frame.Outer = writer;
                        writer = new StringWriter();
                    }

                    frame.NextChild = FirstChildToWrite(element);
                    frame.Phase = ElementPhase.ChildrenInProgress;
                    frames.Push(frame);
                    break;

                case ElementPhase.ChildrenInProgress:
                    if (frame.NextChild is not { } child)
                    {
                        frame.Phase = ElementPhase.EndTagDue;
                        frames.Push(frame);
                        break;
                    }

                    if (options.Indent && frame.HasBlockChildren)
                    {
                        // Separate block-level children with newlines.
                        writer.Write(options.NewLine);
                    }

                    frame.NextChild = child.NextSibling;
                    frames.Push(frame);

                    if (child is HtmlElement childElement)
                    {
                        frames.Push(new ElementFrame(childElement, frame.Depth + 1, frame.IsRaw));
                    }
                    else
                    {
                        WriteNonElement(child, writer, options, frame.Depth + 1, frame.IsRaw, probe, escapeRefused);
                    }

                    break;

                case ElementPhase.EndTagDue:
                    if (frame.Outer is { } outer)
                    {
                        var content = writer.ToString()!;
                        writer.Dispose();
                        writer = outer;
                        WriteRawContent(element, content, writer, escapeRefused);
                    }

                    WriteEndTag(element, writer, options, frame.Depth, frame.HasBlockChildren);
                    break;
            }
        }
    }

    private static void WriteNonElement(
        HtmlNode node,
        TextWriter writer,
        HtmlWriterOptions options,
        int depth,
        bool parentIsRaw,
        RepresentabilityProbe? probe,
        bool escapeRefused
    )
    {
        switch (node.NodeType)
        {
            case HtmlNodeType.Document:
            case HtmlNodeType.DocumentFragment:
                WriteDocumentTo(node, writer, options, probe, escapeRefused);
                break;

            case HtmlNodeType.DocumentType:
                WriteDocumentType((HtmlDocumentType)node, writer, options, depth);
                break;

            case HtmlNodeType.Text:
                WriteTextNode((HtmlTextNode)node, writer, parentIsRaw, probe);
                break;

            case HtmlNodeType.Comment:
                WriteComment((HtmlComment)node, writer, options, depth, parentIsRaw);
                break;

            case HtmlNodeType.Attribute:
                WriteAttributeNode((HtmlAttribute)node, writer, options, probe);
                break;
        }
    }

    private static void WriteAttributeNode(
        HtmlAttribute attribute,
        TextWriter writer,
        HtmlWriterOptions options,
        RepresentabilityProbe? probe
    )
    {
        writer.Write(attribute.Name);
        writer.Write('=');
        writer.Write(options.AttributeQuoteChar);
        WriteEncodedAttributeValue(attribute.Value, writer, options.AttributeQuoteChar, probe);
        writer.Write(options.AttributeQuoteChar);
    }

    // -------------------------------------------------------------------------
    // DOCTYPE
    // -------------------------------------------------------------------------

    private static void WriteDocumentType(HtmlDocumentType docType, TextWriter writer, HtmlWriterOptions options, int depth)
    {
        WriteIndent(writer, options, depth);
        writer.Write("<!DOCTYPE ");
        writer.Write(docType.Name);

        if (!string.IsNullOrEmpty(docType.PublicId) && !string.IsNullOrEmpty(docType.SystemId))
        {
            writer.Write(" PUBLIC \"");
            writer.Write(docType.PublicId);
            writer.Write("\" \"");
            writer.Write(docType.SystemId);
            writer.Write('"');
        }
        else if (!string.IsNullOrEmpty(docType.PublicId))
        {
            writer.Write(" PUBLIC \"");
            writer.Write(docType.PublicId);
            writer.Write('"');
        }
        else if (!string.IsNullOrEmpty(docType.SystemId))
        {
            writer.Write(" SYSTEM \"");
            writer.Write(docType.SystemId);
            writer.Write('"');
        }

        writer.Write('>');
    }

    // -------------------------------------------------------------------------
    // Element
    // -------------------------------------------------------------------------

    /// <summary>Writes an element's start tag; returns <see langword="false"/> for a void element, which has no more.</summary>
    private static bool WriteStartTag(
        HtmlElement element,
        TextWriter writer,
        HtmlWriterOptions options,
        int depth,
        bool parentIsRaw,
        RepresentabilityProbe? probe
    )
    {
        // Indent the opening tag only when the parent is not a raw-text element.
        if (!parentIsRaw)
        {
            WriteIndent(writer, options, depth);
        }

        writer.Write('<');
        writer.Write(element.LocalName);
        WriteAttributes(element, writer, options, probe);

        if (element.IsVoidElement)
        {
            writer.Write(options.SelfCloseVoidElements ? " />" : ">");
            return false;
        }

        writer.Write('>');
        return true;
    }

    private static void WriteEndTag(
        HtmlElement element,
        TextWriter writer,
        HtmlWriterOptions options,
        int depth,
        bool hasBlockChildren
    )
    {
        // Closing tag — check optional-tag omission
        if (!options.OmitOptionalTags || !CanOmitClosingTag(element))
        {
            // When indented and the element has block-level children, place the
            // closing tag on its own line at the original depth.
            if (options.Indent && hasBlockChildren)
            {
                writer.Write(options.NewLine);
                WriteIndent(writer, options, depth);
            }

            writer.Write("</");
            writer.Write(element.LocalName);
            writer.Write('>');
        }
    }

    // -------------------------------------------------------------------------
    // Text node
    // -------------------------------------------------------------------------

    private static void WriteTextNode(HtmlTextNode textNode, TextWriter writer, bool parentIsRaw, RepresentabilityProbe? probe)
    {
        var text = textNode.Text;

        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        // Raw-text elements (script, style, iframe and the like) must not have their content encoded.
        if (parentIsRaw)
        {
            writer.Write(text);
        }
        else
        {
            WriteEncodedText(text, writer, probe);
        }
    }

    // -------------------------------------------------------------------------
    // Comment
    // -------------------------------------------------------------------------

    private static void WriteComment(
        HtmlComment comment,
        TextWriter writer,
        HtmlWriterOptions options,
        int depth,
        bool parentIsRaw
    )
    {
        if (!parentIsRaw)
        {
            WriteIndent(writer, options, depth);
        }

        writer.Write("<!--");
        writer.Write(comment.Data);
        writer.Write("-->");
    }

    // -------------------------------------------------------------------------
    // Attributes
    // -------------------------------------------------------------------------

    private static void WriteAttributes(
        HtmlElement element,
        TextWriter writer,
        HtmlWriterOptions options,
        RepresentabilityProbe? probe
    )
    {
        IEnumerable<HtmlAttribute> attributes = element.Attributes;

        if (options.SortAttributes)
        {
            attributes = attributes.OrderBy(a => a.Name, StringComparer.Ordinal);
        }

        foreach (var attr in attributes)
        {
            writer.Write(' ');
            writer.Write(attr.Name);

            // Valueless boolean attributes (empty string) are written without a value.
            if (attr.Value.Length == 0)
            {
                continue;
            }

            writer.Write('=');
            writer.Write(options.AttributeQuoteChar);

            WriteEncodedAttributeValue(attr.Value, writer, options.AttributeQuoteChar, probe);

            writer.Write(options.AttributeQuoteChar);
        }
    }

    // -------------------------------------------------------------------------
    // Entity encoding
    // -------------------------------------------------------------------------

    /// <summary>
    /// Encodes characters that are special in HTML text content:
    /// <c>&amp;</c>, <c>&lt;</c>, and <c>&gt;</c>, and each character <paramref name="probe"/> finds the target
    /// encoding cannot represent.
    /// </summary>
    private static void WriteEncodedText(ReadOnlySpan<char> text, TextWriter writer, RepresentabilityProbe? probe)
    {
        var start = 0;
        var i = 0;

        while (i < text.Length)
        {
            var length = 1;
            var replacement = text[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                _ => UnrepresentableReference(text, i, probe, out length),
            };

            if (replacement is not null)
            {
                if (i > start)
                {
                    writer.Write(text[start..i]);
                }

                writer.Write(replacement);
                start = i + length;
            }

            i += length;
        }

        if (start < text.Length)
        {
            writer.Write(text[start..]);
        }
    }

    /// <summary>
    /// Encodes characters that are special inside an attribute value:
    /// <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>, and the chosen quote character, and each character
    /// <paramref name="probe"/> finds the target encoding cannot represent.
    /// </summary>
    private static void WriteEncodedAttributeValue(
        ReadOnlySpan<char> value,
        TextWriter writer,
        char quoteChar,
        RepresentabilityProbe? probe
    )
    {
        var quoteEntity = quoteChar == '"' ? "&quot;" : "&#39;";
        var start = 0;
        var i = 0;

        while (i < value.Length)
        {
            var length = 1;
            string? replacement = value[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                var c when c == quoteChar => quoteEntity,
                _ => UnrepresentableReference(value, i, probe, out length),
            };

            if (replacement is not null)
            {
                if (i > start)
                {
                    writer.Write(value[start..i]);
                }

                writer.Write(replacement);
                start = i + length;
            }

            i += length;
        }

        if (start < value.Length)
        {
            writer.Write(value[start..]);
        }
    }

    /// <summary>
    /// Returns <c>&amp;#x<i>hex</i>;</c> for the code point at <paramref name="index"/> when
    /// <paramref name="probe"/> finds the target encoding cannot represent it, else <see langword="null"/>.
    /// <paramref name="length"/> is the number of <see cref="char"/>s of the code point: 2 for a surrogate pair.
    /// A lone surrogate is left to the encoder.
    /// </summary>
    private static string? UnrepresentableReference(
        ReadOnlySpan<char> text,
        int index,
        RepresentabilityProbe? probe,
        out int length
    )
    {
        length = 1;
        var c = text[index];
        if (probe is null || c <= '\u007F')
        {
            return null;
        }

        int codePoint;
        if (char.IsHighSurrogate(c) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
        {
            length = 2;
            codePoint = char.ConvertToUtf32(c, text[index + 1]);
        }
        else if (char.IsSurrogate(c))
        {
            return null;
        }
        else
        {
            codePoint = c;
        }

        return probe.CanRepresent(codePoint, text.Slice(index, length))
            ? null
            : "&#x" + codePoint.ToString("X", CultureInfo.InvariantCulture) + ";";
    }

    /// <summary>
    /// Answers whether a target encoding can represent a code point, by encoding it once with a fallback that only
    /// records that it was called; the answer is cached per code point. One probe serves one write.
    /// </summary>
    private sealed class RepresentabilityProbe
    {
        private readonly RecordingFallback _fallback = new();
        private readonly Encoder _encoder;
        private readonly byte[] _bytes;
        private readonly Dictionary<int, bool> _answers = [];

        private RepresentabilityProbe(Encoding encoding)
        {
            var clone = (Encoding)encoding.Clone();
            clone.EncoderFallback = _fallback;
            _encoder = clone.GetEncoder();
            _bytes = new byte[clone.GetMaxByteCount(2)];
        }

        /// <summary>Returns a probe for <paramref name="encoding"/>, or <see langword="null"/> for none or a Unicode encoding.</summary>
        internal static RepresentabilityProbe? For(Encoding? encoding) =>
            encoding is null or UTF8Encoding or UnicodeEncoding or UTF32Encoding ? null : new RepresentabilityProbe(encoding);

        internal bool CanRepresent(int codePoint, ReadOnlySpan<char> chars)
        {
            if (_answers.TryGetValue(codePoint, out var known))
            {
                return known;
            }

            _fallback.Called = false;
            _encoder.Reset();
            _encoder.GetBytes(chars, _bytes, flush: true);
            var answer = !_fallback.Called;
            _answers[codePoint] = answer;
            return answer;
        }
    }

    private sealed class RecordingFallback : EncoderFallback
    {
        internal bool Called { get; set; }

        public override int MaxCharCount => 0;

        public override EncoderFallbackBuffer CreateFallbackBuffer() => new Buffer(this);

        private sealed class Buffer(RecordingFallback owner) : EncoderFallbackBuffer
        {
            public override int Remaining => 0;

            public override bool Fallback(char charUnknown, int index)
            {
                owner.Called = true;
                return false;
            }

            public override bool Fallback(char charUnknownHigh, char charUnknownLow, int index)
            {
                owner.Called = true;
                return false;
            }

            public override char GetNextChar() => '\0';

            public override bool MovePrevious() => false;
        }
    }

    // -------------------------------------------------------------------------
    // Indentation helpers
    // -------------------------------------------------------------------------

    private const int MaxIndentDepth = 1024;

    private static void WriteIndent(TextWriter writer, HtmlWriterOptions options, int depth)
    {
        if (!options.Indent || depth <= 0)
        {
            return;
        }

        var totalChars = Math.Min(depth, MaxIndentDepth) * options.IndentSize;

        // Use a stack-allocated span for small indents to avoid string allocations.
        if (totalChars <= 64)
        {
            Span<char> buffer = stackalloc char[totalChars];
            buffer.Fill(options.IndentChar);
            writer.Write(buffer);
        }
        else
        {
            writer.Write(new string(options.IndentChar, totalChars));
        }
    }

    // -------------------------------------------------------------------------
    // Optional closing tag logic (HTML5 §8.1.2.4)
    // -------------------------------------------------------------------------

    private static bool CanOmitClosingTag(HtmlElement element)
    {
        if (!OptionalClosingTagElements.Contains(element.LocalName))
        {
            return false;
        }

        // An optional closing tag may be omitted only when the element is followed
        // by a sibling of the same or compatible type, or when its parent is being closed.
        // For a simple, safe implementation we only omit when the element has no
        // following sibling (the parent close covers it) or when the following sibling
        // is an element with the same tag name.
        var next = element.NextSibling;

        if (next is null)
        {
            // No following sibling: the parent's close covers this end tag.
            return true;
        }

        if (
            next is HtmlElement nextElement
            && nextElement.LocalName.Equals(element.LocalName, StringComparison.OrdinalIgnoreCase)
        )
        {
            // Same-tag sibling follows: the new open tag implicitly closes this one.
            return true;
        }

        return false;
    }

    // -------------------------------------------------------------------------
    // Block-child detection
    // -------------------------------------------------------------------------

    /// <summary>
    /// Returns <see langword="true"/> when the element has at least one child that should
    /// be placed on its own line during indented output. This includes child elements
    /// that are themselves block-level or that contain children, but excludes purely
    /// inline layouts (e.g. a <c>&lt;p&gt;</c> containing only text).
    /// </summary>
    private static bool HasBlockChildren(HtmlElement element)
    {
        var child = FirstChildToWrite(element);
        while (child is not null)
        {
            if (child is HtmlElement childElement)
            {
                // An element child always triggers block layout in the parent.
                _ = childElement; // suppress unused-variable warning
                return true;
            }

            child = child.NextSibling;
        }

        return false;
    }
}
