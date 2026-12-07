using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Serialization;

/// <summary>
/// Serializes an <see cref="HtmlDocument"/> or individual <see cref="HtmlNode"/> to
/// HTML markup. Supports both compact (minified) and indented output, configurable
/// attribute quoting, entity encoding, and optional-tag omission.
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
    public static string Write(HtmlDocument doc, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();

        var sb = new StringBuilder(4096);
        using var writer = new StringWriter(sb);
        WriteDocumentTo(doc, writer, resolvedOptions);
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
    public static string Write(HtmlNode node, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(node);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();

        var sb = new StringBuilder(512);
        using var writer = new StringWriter(sb);
        WriteNodeTo(node, writer, resolvedOptions, depth: 0, ParentIsRaw(node));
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
    public static void WriteTo(HtmlDocument doc, TextWriter writer, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(doc);

        ArgumentNullException.ThrowIfNull(writer);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();
        WriteDocumentTo(doc, writer, resolvedOptions);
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
    public static void WriteTo(HtmlNode node, TextWriter writer, HtmlWriterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(node);

        ArgumentNullException.ThrowIfNull(writer);

        var resolvedOptions = options ?? HtmlWriterOptions.Default;
        resolvedOptions.Validate();
        WriteNodeTo(node, writer, resolvedOptions, depth: 0, ParentIsRaw(node));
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
    /// </param>
    /// <param name="options">
    /// Serialization options, or <see langword="null"/> to use <see cref="HtmlWriterOptions.Default"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="doc"/> or <paramref name="stream"/> is <see langword="null"/>.
    /// </exception>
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
        WriteDocumentTo(doc, textWriter, resolvedOptions);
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
    /// Text is escaped unless its parent element is a raw-text element.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tree is nested deeper than 1,024 levels.</exception>
    internal static string OuterMarkup(HtmlNode node)
    {
        using var writer = new StringWriter();
        WriteNodeTo(node, writer, HtmlWriterOptions.Default, depth: 0, ParentIsRaw(node));
        return writer.ToString();
    }

    /// <summary>
    /// Writes each child of <paramref name="node"/> with <see cref="HtmlWriterOptions.Default"/> at depth 0; for a
    /// text node, the same as <see cref="OuterMarkup"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The tree is nested deeper than 1,024 levels.</exception>
    internal static string InnerMarkup(HtmlNode node)
    {
        if (node is HtmlTextNode)
        {
            return OuterMarkup(node);
        }

        var isRaw = node is HtmlElement element && HtmlConstants.IsRawTextElement(element.LocalName);
        using var writer = new StringWriter();
        for (var child = node.FirstChild; child is not null; child = child.NextSibling)
        {
            WriteNodeTo(child, writer, HtmlWriterOptions.Default, depth: 0, isRaw);
        }

        return writer.ToString();
    }

    /// <summary>
    /// Returns <paramref name="value"/> escaped for an attribute value quoted with <c>"</c>: <c>&amp;</c>,
    /// <c>&lt;</c>, <c>&gt;</c> and <c>"</c>.
    /// </summary>
    internal static string EscapeAttributeValue(string value)
    {
        using var writer = new StringWriter();
        WriteEncodedAttributeValue(value, writer, '"');
        return writer.ToString();
    }

    private static bool ParentIsRaw(HtmlNode node) =>
        node.ParentNode is HtmlElement parent && HtmlConstants.IsRawTextElement(parent.LocalName);

    // -------------------------------------------------------------------------
    // Core document serialization
    // -------------------------------------------------------------------------

    private static void WriteDocumentTo(HtmlDocument doc, TextWriter writer, HtmlWriterOptions options)
    {
        var node = doc.FirstChild;
        var first = true;

        while (node is not null)
        {
            if (!first && options.Indent)
            {
                writer.Write(options.NewLine);
            }

            WriteNodeTo(node, writer, options, depth: 0, parentIsRaw: false);
            first = false;
            node = node.NextSibling;
        }
    }

    // -------------------------------------------------------------------------
    // Core node dispatch
    // -------------------------------------------------------------------------

    private const int MaxDepth = 1024;

    private static void WriteNodeTo(HtmlNode node, TextWriter writer, HtmlWriterOptions options, int depth, bool parentIsRaw)
    {
        if (depth > MaxDepth)
            throw new InvalidOperationException($"HTML serialization exceeded maximum nesting depth of {MaxDepth}.");

        switch (node.NodeType)
        {
            case HtmlNodeType.Document:
                WriteDocumentTo((HtmlDocument)node, writer, options);
                break;

            case HtmlNodeType.DocumentType:
                WriteDocumentType((HtmlDocumentType)node, writer, options, depth);
                break;

            case HtmlNodeType.Element:
                WriteElement((HtmlElement)node, writer, options, depth, parentIsRaw);
                break;

            case HtmlNodeType.Text:
                WriteTextNode((HtmlTextNode)node, writer, options, parentIsRaw);
                break;

            case HtmlNodeType.Comment:
                WriteComment((HtmlComment)node, writer, options, depth, parentIsRaw);
                break;
        }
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

    private static void WriteElement(
        HtmlElement element,
        TextWriter writer,
        HtmlWriterOptions options,
        int depth,
        bool parentIsRaw
    )
    {
        var isRaw = HtmlConstants.IsRawTextElement(element.LocalName);
        var isVoid = element.IsVoidElement;

        // Indent the opening tag only when the parent is not a raw-text element.
        if (!parentIsRaw)
        {
            WriteIndent(writer, options, depth);
        }

        // Opening tag
        writer.Write('<');
        writer.Write(element.LocalName);
        WriteAttributes(element, writer, options);

        if (isVoid)
        {
            writer.Write(options.SelfCloseVoidElements ? " />" : ">");
            return;
        }

        writer.Write('>');

        // Children
        if (element.HasChildNodes)
        {
            WriteChildren(element, writer, options, depth, isRaw);
        }

        // Closing tag — check optional-tag omission
        if (!options.OmitOptionalTags || !CanOmitClosingTag(element))
        {
            // When indented and the element has block-level children, place the
            // closing tag on its own line at the original depth.
            if (options.Indent && !isRaw && HasBlockChildren(element))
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
    // Children of an element
    // -------------------------------------------------------------------------

    private static void WriteChildren(HtmlElement parent, TextWriter writer, HtmlWriterOptions options, int depth, bool isRaw)
    {
        var childDepth = depth + 1;
        var hasBlockChildren = !isRaw && HasBlockChildren(parent);

        var child = parent.FirstChild;
        var first = true;

        while (child is not null)
        {
            if (options.Indent && hasBlockChildren)
            {
                // Separate block-level children with newlines.
                writer.Write(options.NewLine);
            }

            WriteNodeTo(child, writer, options, childDepth, parentIsRaw: isRaw);

            first = false;
            child = child.NextSibling;
        }

        // Suppress "first used but never assigned" warning — it is used as a
        // safeguard for future extensions; the compiler warning is a false positive
        // because the loop body always assigns it.
        _ = first;
    }

    // -------------------------------------------------------------------------
    // Text node
    // -------------------------------------------------------------------------

    private static void WriteTextNode(HtmlTextNode textNode, TextWriter writer, HtmlWriterOptions options, bool parentIsRaw)
    {
        var text = textNode.Text;

        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        // Raw-text elements (script, style) must not have their content encoded.
        if (parentIsRaw || !options.EncodeEntities)
        {
            writer.Write(text);
        }
        else
        {
            WriteEncodedText(text, writer);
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

    private static void WriteAttributes(HtmlElement element, TextWriter writer, HtmlWriterOptions options)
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

            if (options.EncodeEntities)
            {
                WriteEncodedAttributeValue(attr.Value, writer, options.AttributeQuoteChar);
            }
            else
            {
                writer.Write(attr.Value);
            }

            writer.Write(options.AttributeQuoteChar);
        }
    }

    // -------------------------------------------------------------------------
    // Entity encoding
    // -------------------------------------------------------------------------

    /// <summary>
    /// Encodes characters that are special in HTML text content:
    /// <c>&amp;</c>, <c>&lt;</c>, and <c>&gt;</c>.
    /// </summary>
    private static void WriteEncodedText(ReadOnlySpan<char> text, TextWriter writer)
    {
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var replacement = text[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                _ => null,
            };

            if (replacement is null)
            {
                continue;
            }

            if (i > start)
            {
                writer.Write(text[start..i]);
            }

            writer.Write(replacement);
            start = i + 1;
        }

        if (start < text.Length)
        {
            writer.Write(text[start..]);
        }
    }

    /// <summary>
    /// Encodes characters that are special inside an attribute value:
    /// <c>&amp;</c>, <c>&lt;</c>, <c>&gt;</c>, and the chosen quote character.
    /// </summary>
    private static void WriteEncodedAttributeValue(ReadOnlySpan<char> value, TextWriter writer, char quoteChar)
    {
        var quoteEntity = quoteChar == '"' ? "&quot;" : "&#39;";
        var start = 0;

        for (var i = 0; i < value.Length; i++)
        {
            string? replacement = value[i] switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                var c when c == quoteChar => quoteEntity,
                _ => null,
            };

            if (replacement is null)
            {
                continue;
            }

            if (i > start)
            {
                writer.Write(value[start..i]);
            }

            writer.Write(replacement);
            start = i + 1;
        }

        if (start < value.Length)
        {
            writer.Write(value[start..]);
        }
    }

    // -------------------------------------------------------------------------
    // Indentation helpers
    // -------------------------------------------------------------------------

    private static void WriteIndent(TextWriter writer, HtmlWriterOptions options, int depth)
    {
        if (!options.Indent || depth <= 0)
        {
            return;
        }

        var totalChars = depth * options.IndentSize;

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
        var child = element.FirstChild;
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
