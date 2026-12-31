using System.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Text.Html.Parsing;

/// <summary>
/// The primary entry point for parsing HTML markup into an <see cref="HtmlDocument"/> tree.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="HtmlParser"/> ties together the lower-level <see cref="HtmlTokenizer"/> and
/// <see cref="HtmlTreeBuilder"/> components and exposes a set of convenient static factory
/// methods that mirror the stubs declared on <see cref="HtmlDocument"/>.
/// </para>
/// <para>
/// Parsing never throws on malformed input.  Instead the parser performs best-effort error
/// recovery and returns a partial document.  Callers that need to detect whether the source
/// was well-formed should inspect the resulting tree rather than catching exceptions.
/// </para>
/// <para>
/// Encoding detection follows this priority order:
/// <list type="number">
///   <item>An explicit <c>encoding</c> parameter (when non-<see langword="null"/>).</item>
///   <item>A Byte Order Mark (BOM) at the start of the stream.</item>
///   <item>A <c>&lt;meta charset&gt;</c> or <c>&lt;meta http-equiv="Content-Type"&gt;</c>
///         declaration in the first 1 024 bytes of the stream, by the labels of the Encoding standard.</item>
///   <item>The <see cref="HtmlParserOptions.DefaultEncoding"/> specified in the options.</item>
///   <item>UTF-8 as the unconditional fallback.</item>
/// </list>
/// </para>
/// </remarks>
public sealed class HtmlParser
{
    // -------------------------------------------------------------------------
    // Default options singleton
    // -------------------------------------------------------------------------

    /// <summary>
    /// Gets the default <see cref="HtmlParserOptions"/> instance used when no options are supplied.
    /// </summary>
    public static readonly HtmlParserOptions DefaultOptions = new();

    // -------------------------------------------------------------------------
    // Synchronous string parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Parses an HTML string and returns the resulting document.
    /// </summary>
    /// <param name="html">
    /// The raw HTML markup to parse, without the byte order mark it may start with.  Must not be <see langword="null"/>.
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use <see cref="DefaultOptions"/>.
    /// </param>
    /// <returns>
    /// A new <see cref="HtmlDocument"/> representing the parsed document.
    /// The document is never <see langword="null"/>; on catastrophic error an empty document
    /// is returned instead.
    /// </returns>
    public static HtmlDocument Parse(string html, HtmlParserOptions? options = null)
    {
        if (html is null)
        {
            return new HtmlDocument();
        }

        return ParseCore(WithoutMark(html), options ?? DefaultOptions, CancellationToken.None);
    }

    /// <summary>
    /// Parses <paramref name="html"/> as <see cref="Parse(string, HtmlParserOptions)"/> does, checking
    /// <paramref name="cancellationToken"/> in the tokenizer's and the tree builder's loops.
    /// </summary>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled.</exception>
    internal static HtmlDocument Parse(string html, HtmlParserOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(html);
        return ParseCore(WithoutMark(html), options ?? DefaultOptions, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Synchronous stream parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Parses HTML from a <see cref="Stream"/> and returns the resulting document.
    /// </summary>
    /// <param name="stream">The stream to read from.  The stream is not disposed.</param>
    /// <param name="encoding">
    /// The character encoding to use, or <see langword="null"/> to auto-detect from a BOM or
    /// <c>&lt;meta charset&gt;</c> declaration (falling back to UTF-8).
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use <see cref="DefaultOptions"/>.
    /// </param>
    /// <returns>A new <see cref="HtmlDocument"/> representing the parsed document.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="stream"/> is <see langword="null"/>.</exception>
    public static HtmlDocument Parse(Stream stream, Encoding? encoding = null, HtmlParserOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var effectiveOptions = options ?? DefaultOptions;
        var html = ReadStream(stream, encoding, effectiveOptions);
        return ParseCore(html, effectiveOptions, CancellationToken.None);
    }

    // -------------------------------------------------------------------------
    // Synchronous file parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Parses an HTML file at the given path and returns the resulting document.
    /// </summary>
    /// <param name="path">Path to the HTML file.</param>
    /// <param name="encoding">
    /// The character encoding to use, or <see langword="null"/> to auto-detect.
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use <see cref="DefaultOptions"/>.
    /// </param>
    /// <returns>A new <see cref="HtmlDocument"/> representing the parsed document.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="FileNotFoundException">When the file at <paramref name="path"/> does not exist.</exception>
    public static HtmlDocument ParseFile(string path, Encoding? encoding = null, HtmlParserOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(path);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Parse(stream, encoding, options);
    }

    // -------------------------------------------------------------------------
    // Fragment parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Parses an HTML fragment and returns a document containing only the nodes produced
    /// by parsing <paramref name="html"/>.
    /// </summary>
    /// <remarks>
    /// Fragment parsing is useful when you need to parse a snippet of HTML that is not a
    /// complete document (e.g. the value of an <c>innerHTML</c> property).  The optional
    /// <paramref name="context"/> element provides the element context for the fragment:
    /// the parser uses it to determine which implicit auto-closing rules apply.
    /// </remarks>
    /// <param name="html">The HTML fragment markup.  Must not be <see langword="null"/>.</param>
    /// <param name="context">
    /// The element that will contain the fragment, or <see langword="null"/> to parse in a
    /// generic body context.
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use <see cref="DefaultOptions"/>.
    /// </param>
    /// <returns>
    /// A new <see cref="HtmlDocument"/> whose tree contains the parsed fragment.
    /// </returns>
    public static HtmlDocument ParseFragment(string html, HtmlElement? context = null, HtmlParserOptions? options = null)
    {
        if (html is null)
        {
            return new HtmlDocument();
        }

        return ParseFragmentCore(html, context, options ?? DefaultOptions, CancellationToken.None);
    }

    /// <summary>
    /// Parses <paramref name="html"/> as the new children of <paramref name="context"/> (an <c>innerHTML</c>
    /// assignment, or a <c>template</c>'s content), into a fragment owned by the document they are for.
    /// </summary>
    /// <exception cref="OperationCanceledException">When <paramref name="cancellationToken"/> is cancelled.</exception>
    internal static HtmlDocumentFragment ParseFragmentInto(
        string html,
        HtmlElement context,
        HtmlParserOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(html);
        ArgumentNullException.ThrowIfNull(context);

        var parsed = ParseFragmentCore(html, context, options ?? DefaultOptions, cancellationToken);
        var fragment = new HtmlDocumentFragment((context.TemplateContent ?? (HtmlNode)context).OwnerDocument)
        {
            LimitsHit = parsed.LimitsHit,
        };
        if (parsed.Body?.FirstElementChild is { } contextCopy)
        {
            var source = contextCopy.TemplateContent ?? (HtmlNode)contextCopy;
            while (source.FirstChild is { } child)
            {
                fragment.AppendChild(child);
            }
        }

        return fragment;
    }

    private static HtmlDocument ParseFragmentCore(
        string html,
        HtmlElement? context,
        HtmlParserOptions options,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var builder = new HtmlTreeBuilder(options, cancellationToken) { MarkupLength = html.Length };
            var tokenizer = TokenizerFor(builder, html, options, cancellationToken);
            if (context is { IsSvg: false, IsMathMl: false })
            {
                tokenizer.StartInside(context.LocalName);
            }

            var document = builder.BuildFragment(tokenizer.Tokenize(), context);
            document.LimitsHit = tokenizer.LimitsHit | builder.LimitsHit;
            return document;
        }
        catch (Exception exception) when (Recoverable(exception, options))
        {
            return new HtmlDocument();
        }
    }

    private static HtmlTokenizer TokenizerFor(
        HtmlTreeBuilder builder,
        string html,
        HtmlParserOptions options,
        CancellationToken cancellationToken
    ) =>
        new(html, options, cancellationToken)
        {
            InForeignContent = () => builder.InForeignContent,
            OpenedElement = builder.OpenedElement,
        };

    private static bool Recoverable(Exception exception, HtmlParserOptions options) =>
        exception is not OperationCanceledException && !options.RethrowInternalErrors;

    // -------------------------------------------------------------------------
    // Asynchronous stream parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Asynchronously reads a <see cref="Stream"/> and parses its content as HTML.
    /// </summary>
    /// <param name="stream">The stream to read from.  The stream is not disposed.</param>
    /// <param name="encoding">
    /// The character encoding to use, or <see langword="null"/> to auto-detect.
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use <see cref="DefaultOptions"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> whose result is a new <see cref="HtmlDocument"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">When <paramref name="stream"/> is <see langword="null"/>.</exception>
    public static async Task<HtmlDocument> ParseAsync(
        Stream stream,
        Encoding? encoding = null,
        HtmlParserOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(stream);

        var effectiveOptions = options ?? DefaultOptions;
        var html = await ReadStreamAsync(stream, encoding, effectiveOptions, cancellationToken).ConfigureAwait(false);
        return ParseCore(html, effectiveOptions, cancellationToken);
    }

    // -------------------------------------------------------------------------
    // Asynchronous file parsing
    // -------------------------------------------------------------------------

    /// <summary>
    /// Asynchronously reads an HTML file at the given path and parses it.
    /// </summary>
    /// <param name="path">Path to the HTML file.</param>
    /// <param name="encoding">
    /// The character encoding to use, or <see langword="null"/> to auto-detect.
    /// </param>
    /// <param name="options">
    /// Parser configuration, or <see langword="null"/> to use <see cref="DefaultOptions"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>
    /// A <see cref="Task{TResult}"/> whose result is a new <see cref="HtmlDocument"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">When <paramref name="path"/> is <see langword="null"/>.</exception>
    /// <exception cref="FileNotFoundException">When the file at <paramref name="path"/> does not exist.</exception>
    public static async Task<HtmlDocument> ParseFileAsync(
        string path,
        Encoding? encoding = null,
        HtmlParserOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(path);

        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true
        );

        return await ParseAsync(stream, encoding, options, cancellationToken).ConfigureAwait(false);
    }

    // -------------------------------------------------------------------------
    // Core pipeline
    // -------------------------------------------------------------------------

    private static HtmlDocument ParseCore(string html, HtmlParserOptions options, CancellationToken cancellationToken)
    {
        try
        {
            var builder = new HtmlTreeBuilder(options, cancellationToken) { MarkupLength = html.Length };
            var tokenizer = TokenizerFor(builder, html, options, cancellationToken);
            var document = builder.Build(tokenizer.Tokenize());
            document.LimitsHit = tokenizer.LimitsHit | builder.LimitsHit;
            document.ParsedNodes = builder.NodeCount;
            document.ParsedLength = Math.Min(html.Length, options.MaxInputLength);

            // Propagate the declared or defaulted encoding onto the document
            var declared = options.DefaultEncoding;
            if (declared is not null)
            {
                document.Encoding = declared;
            }

            return document;
        }
        catch (Exception exception) when (Recoverable(exception, options))
        {
            // Last-resort recovery: return an empty document rather than propagating.
            return new HtmlDocument();
        }
    }

    // -------------------------------------------------------------------------
    // Stream reading with encoding detection
    // -------------------------------------------------------------------------

    private static string WithoutMark(string html) => html.StartsWith('\uFEFF') ? html[1..] : html;

    private static string ReadStream(Stream stream, Encoding? explicitEncoding, HtmlParserOptions options)
    {
        // Buffer the entire stream so that we can sniff the BOM and the meta charset.
        var bytes = ReadAllBytes(stream);
        return Decode(bytes, explicitEncoding, options);
    }

    private static async Task<string> ReadStreamAsync(
        Stream stream,
        Encoding? explicitEncoding,
        HtmlParserOptions options,
        CancellationToken cancellationToken
    )
    {
        var bytes = await ReadAllBytesAsync(stream, cancellationToken).ConfigureAwait(false);
        return Decode(bytes, explicitEncoding, options);
    }

    private static string Decode(byte[] bytes, Encoding? explicitEncoding, HtmlParserOptions options)
    {
        var (markEncoding, markLength) = DetectMark(bytes);
        var encoding = ResolveEncoding(bytes, explicitEncoding, markEncoding, options);
        return encoding.GetString(bytes, markLength, bytes.Length - markLength);
    }

    // -------------------------------------------------------------------------
    // Encoding resolution
    // -------------------------------------------------------------------------

    /// <summary>
    /// Determines the effective <see cref="Encoding"/> to use for the given raw byte content.
    /// </summary>
    private static Encoding ResolveEncoding(
        byte[] bytes,
        Encoding? explicitEncoding,
        Encoding? markEncoding,
        HtmlParserOptions options
    )
    {
        // 1. Explicit encoding takes priority.
        if (explicitEncoding is not null)
        {
            return explicitEncoding;
        }

        // 2. The byte order mark's encoding.
        if (markEncoding is not null)
        {
            return markEncoding;
        }

        // 3. Meta charset sniff (scan at most the first 1 024 bytes decoded as Latin-1 to
        //    avoid multi-byte issues before the charset is known).
        var sniffLength = Math.Min(bytes.Length, 1024);
        var sniffText = Encoding.Latin1.GetString(bytes, 0, sniffLength);
        var metaEncoding = DetectMetaCharset(sniffText);
        if (metaEncoding is not null)
        {
            return metaEncoding;
        }

        // 4. Options default.
        if (options.DefaultEncoding is not null)
        {
            return options.DefaultEncoding;
        }

        // 5. UTF-8 fallback.
        return Encoding.UTF8;
    }

    /// <summary>
    /// Detects a Byte Order Mark at the start of <paramref name="bytes"/>: its encoding and its length, or
    /// <see langword="null"/> and 0 when no BOM is present.
    /// </summary>
    private static (Encoding? Encoding, int Length) DetectMark(ReadOnlySpan<byte> bytes) =>
        bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => (Encoding.UTF8, 3),
            [0x00, 0x00, 0xFE, 0xFF, ..] => (Encoding.GetEncoding("utf-32BE"), 4),
            [0xFF, 0xFE, 0x00, 0x00, ..] => (Encoding.UTF32, 4),
            [0xFE, 0xFF, ..] => (Encoding.BigEndianUnicode, 2),
            [0xFF, 0xFE, ..] => (Encoding.Unicode, 2),
            _ => (null, 0),
        };

    /// <summary>
    /// Searches the first portion of the HTML text for a <c>&lt;meta charset&gt;</c> or
    /// <c>&lt;meta http-equiv="Content-Type"&gt;</c> declaration and returns the declared
    /// encoding, or <see langword="null"/> when none is found.
    /// </summary>
    private static Encoding? DetectMetaCharset(string sniffText)
    {
        // Locate all <meta ...> tags in the sniff window.
        var searchFrom = 0;
        while (true)
        {
            var metaStart = sniffText.IndexOf("<meta", searchFrom, StringComparison.OrdinalIgnoreCase);
            if (metaStart < 0)
            {
                break;
            }

            var metaEnd = sniffText.IndexOf('>', metaStart);
            if (metaEnd < 0)
            {
                break;
            }

            var metaTag = sniffText.AsSpan(metaStart, metaEnd - metaStart + 1);
            var charsetName = ExtractCharset(metaTag);
            if (charsetName is not null && EncodingLabels.FindInMarkup(charsetName) is { } declared)
            {
                return declared;
            }

            searchFrom = metaEnd + 1;
        }

        return null;
    }

    /// <summary>
    /// Extracts a charset name from a <c>&lt;meta&gt;</c> tag span, handling both
    /// <c>charset="value"</c> and <c>content="text/html; charset=value"</c> forms.
    /// Returns <see langword="null"/> when no charset is found.
    /// </summary>
    private static string? ExtractCharset(ReadOnlySpan<char> metaTag)
    {
        // Form 1: charset="value" or charset=value
        var charsetIndex = IndexOfIgnoreCase(metaTag, "charset");
        if (charsetIndex >= 0)
        {
            var after = metaTag[(charsetIndex + 7)..].TrimStart();
            if (!after.IsEmpty && after[0] == '=')
            {
                after = after[1..].TrimStart();
                return ExtractAttributeValue(after);
            }
        }

        return null;
    }

    /// <summary>
    /// Reads an (optionally quoted) attribute value from the start of <paramref name="span"/>.
    /// </summary>
    private static string? ExtractAttributeValue(ReadOnlySpan<char> span)
    {
        if (span.IsEmpty)
        {
            return null;
        }

        if (span[0] is '"' or '\'')
        {
            var quote = span[0];
            var end = span[1..].IndexOf(quote);
            if (end < 0)
            {
                return null;
            }

            return span[1..(end + 1)].ToString();
        }

        // Unquoted: read until whitespace, '>', ';' or the quote that ends the content attribute around it
        var i = 0;
        while (i < span.Length && !char.IsWhiteSpace(span[i]) && span[i] is not ('>' or ';' or '"' or '\''))
        {
            i++;
        }

        return i > 0 ? span[..i].ToString() : null;
    }

    private static int IndexOfIgnoreCase(ReadOnlySpan<char> haystack, string needle)
    {
        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            if (haystack.Slice(i, needle.Length).Equals(needle.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    // -------------------------------------------------------------------------
    // Stream helpers
    // -------------------------------------------------------------------------

    private static byte[] ReadAllBytes(Stream stream)
    {
        if (stream is MemoryStream ms)
        {
            return ms.ToArray();
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadAllBytesAsync(Stream stream, CancellationToken cancellationToken)
    {
        if (stream is MemoryStream ms)
        {
            return ms.ToArray();
        }

        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }
}
