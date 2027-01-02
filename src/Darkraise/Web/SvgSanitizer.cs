using System.Globalization;
using System.Text;
using System.Xml;
using Darkraise.Css;
using Darkraise.Css.Syntax;
using Darkraise.Imaging.Svg;

namespace Darkraise.Web;

/// <summary>Something the sanitizer removed from an SVG, as the report names it.</summary>
/// <param name="Network">Whether it referred to the network.</param>
/// <param name="What">What was removed, such as "the reference http://example.com/a.png".</param>
internal sealed record SvgRemoval(bool Network, string What);

/// <summary>A sanitized SVG document, or why it could not be read; what was removed either way.</summary>
internal sealed record SvgSanitized(byte[]? Document, IReadOnlyList<SvgRemoval> Removed, string? Error);

/// <summary>
/// D12: what an SVG keeps before it reaches a rasterizer. The DOCTYPE (its internal subset and entities), processing
/// instructions, comments, <c>@import</c> in <c>style</c> elements, and every <c>href</c>, <c>xlink:href</c> and
/// <c>url()</c> that is neither a <c>#fragment</c> nor a <c>data:</c> URI are removed; a <c>data:</c> URI holding SVG is
/// decoded and sanitized the same way, to a nesting depth of 4, the document itself counting 1, and any other
/// <c>data:</c> URI is kept only as a PNG, JPEG, GIF, WebP or BMP image whose bytes start as its type says. Style text
/// that still holds an <c>@import</c> or a reference after that, in any spelling the CSS tokenizer reads, is removed, and so
/// is what lies more than <see cref="WebLimits.MaxTreeDepth"/> elements deep.
/// </summary>
internal static class SvgSanitizer
{
    internal const int MaxDepth = 4;

    private const string SvgMediaType = "image/svg+xml";

    internal static SvgSanitized Sanitize(ReadOnlySpan<byte> document)
    {
        var pass = new Pass();
        try
        {
            return new SvgSanitized(Run(document, 1, pass), pass.Removed, null);
        }
        catch (Refused e)
        {
            return new SvgSanitized(null, pass.Removed, e.Message);
        }
    }

    /// <summary>Says why a document of a length over the limit is not read.</summary>
    public static string TooLarge(long length) =>
        string.Create(CultureInfo.InvariantCulture, $"The SVG is {length:N0} bytes; at most {SvgDocument.MaxBytes:N0} are read.");

    private static byte[] Run(ReadOnlySpan<byte> document, int depth, Pass pass)
    {
        if (document.Length > SvgDocument.MaxBytes)
            throw new Refused(TooLarge(document.Length));
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            MaxCharactersInDocument = SvgDocument.MaxBytes,
        };
        var output = new MemoryStream();
        var writerSettings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            OmitXmlDeclaration = true,
            NewLineHandling = NewLineHandling.None,
        };
        try
        {
            // Text, never bytes, as SvgDocument.Read does: a byte-order mark selects UTF-16, anything else is UTF-8.
            string text;
            using (
                var decoder = new StreamReader(
                    new MemoryStream(document.ToArray(), writable: false),
                    Encoding.UTF8,
                    detectEncodingFromByteOrderMarks: true
                )
            )
                text = decoder.ReadToEnd();
            using var reader = XmlReader.Create(new StringReader(text), settings);
            using (var writer = XmlWriter.Create(output, writerSettings))
                Copy(reader, writer, HasDoctype(text), depth, pass);
        }
        catch (XmlException e)
        {
            throw new Refused($"The SVG is not well-formed XML: {e.Message}");
        }
        return output.ToArray();
    }

    // The reader skips a document type declaration without a node; one in the prolog is found in the text.
    private static bool HasDoctype(string text)
    {
        int doctype = text.IndexOf("<!DOCTYPE", StringComparison.Ordinal);
        if (doctype < 0)
            return false;
        for (int at = text.IndexOf('<'); at >= 0 && at + 1 < text.Length; at = text.IndexOf('<', at + 1))
            if (char.IsLetter(text[at + 1]) || text[at + 1] is '_' or ':')
                return doctype < at;
        return true;
    }

    private static void Copy(XmlReader reader, XmlWriter writer, bool doctype, int depth, Pass pass)
    {
        var open = new Stack<string>();
        bool root = true;
        bool tooDeep = false;
        while (reader.Read())
        {
            // A rasterizer may take stack for every level.
            int level = reader.NodeType is XmlNodeType.Element or XmlNodeType.EndElement ? reader.Depth + 1 : reader.Depth;
            if (level > WebLimits.MaxTreeDepth)
            {
                tooDeep = true;
                continue;
            }
            switch (reader.NodeType)
            {
                case XmlNodeType.ProcessingInstruction:
                    pass.Removed.Add(new SvgRemoval(false, $"the processing instruction {reader.Name}"));
                    break;
                case XmlNodeType.Element:
                    if (root && (reader.LocalName != "svg" || reader.NamespaceURI is not ("" or SvgDocument.Namespace)))
                        throw new Refused("The document's root is not an SVG svg element.");
                    if (root && doctype)
                        pass.Removed.Add(new SvgRemoval(false, "the document type declaration"));
                    root = false;
                    bool empty = reader.IsEmptyElement;
                    writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                    CopyAttributes(reader, writer, depth, pass);
                    if (empty)
                        writer.WriteEndElement();
                    else if (reader.LocalName == "style")
                    {
                        // A style sheet is the element's whole text, as a rasterizer joins it: cleaned at once.
                        writer.WriteString(CleanStyle(StyleText(reader, pass), depth, pass));
                        writer.WriteFullEndElement();
                    }
                    else
                        open.Push(reader.LocalName);
                    break;
                case XmlNodeType.EndElement:
                    open.Pop();
                    writer.WriteFullEndElement();
                    break;
                case XmlNodeType.Text:
                    writer.WriteString(reader.Value);
                    break;
                case XmlNodeType.CDATA:
                    writer.WriteCData(reader.Value);
                    break;
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    writer.WriteWhitespace(reader.Value);
                    break;
            }
        }
        if (root)
            throw new Refused("The document's root is not an SVG svg element.");
        if (tooDeep)
            pass.Removed.Add(new SvgRemoval(false, $"the content nested more than {WebLimits.MaxTreeDepth} elements deep"));
    }

    // The text and CDATA of a style element up to its end, which is read; elements inside it are removed.
    private static string StyleText(XmlReader reader, Pass pass)
    {
        var text = new StringBuilder();
        int nested = 0;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Element:
                    pass.Removed.Add(new SvgRemoval(false, $"the element {reader.Name} inside a style element"));
                    if (!reader.IsEmptyElement)
                        nested++;
                    break;
                case XmlNodeType.EndElement when nested == 0:
                    return text.ToString();
                case XmlNodeType.EndElement:
                    nested--;
                    break;
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    text.Append(reader.Value);
                    break;
                case XmlNodeType.ProcessingInstruction:
                    pass.Removed.Add(new SvgRemoval(false, $"the processing instruction {reader.Name}"));
                    break;
            }
        }
        return text.ToString();
    }

    private static void CopyAttributes(XmlReader reader, XmlWriter writer, int depth, Pass pass)
    {
        if (!reader.MoveToFirstAttribute())
            return;
        do
        {
            string value = reader.Value;
            if (reader.LocalName == "href" && reader.Prefix != "xmlns")
            {
                if (CleanReference(value, depth, pass) is not { } kept)
                    continue;
                value = kept;
            }
            else if (reader.Prefix != "xmlns" && reader.Name != "xmlns")
            {
                value = CleanUrls(value, depth, pass);
            }
            writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, value);
        } while (reader.MoveToNextAttribute());
        reader.MoveToElement();
    }

    // A reference kept as it is (a fragment, a data: URI that is not SVG), a data: SVG sanitized, or null: removed.
    private static string? CleanReference(string reference, int depth, Pass pass)
    {
        string trimmed = reference.Trim(' ', '\t', '\n', '\r', '\f');
        if (trimmed.StartsWith('#'))
            return reference;
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return CleanData(trimmed, depth, pass);
        bool network = WebReference.Resolve(trimmed, "/").Kind == WebReferenceKind.Network;
        pass.Removed.Add(new SvgRemoval(network, $"the reference {WebReference.Shown(trimmed)}"));
        return null;
    }

    private static string? CleanData(string uri, int depth, Pass pass)
    {
        int comma = uri.IndexOf(',');
        string mediaType = (comma < 0 ? uri[5..] : uri[5..comma]).Split(';')[0].Trim();
        if (!mediaType.Equals(SvgMediaType, StringComparison.OrdinalIgnoreCase))
        {
            if (IsCheckedRaster(uri, mediaType))
                return uri;
            pass.Removed.Add(new SvgRemoval(false, "a data: URI that is not a PNG, JPEG, GIF, WebP, BMP or SVG image"));
            return null;
        }
        if (depth + 1 > MaxDepth)
        {
            pass.Removed.Add(new SvgRemoval(false, $"an SVG data: URI nested more than {MaxDepth} deep"));
            return null;
        }
        ResourceLoadResult decoded = DataUri.Decode(uri, SvgDocument.MaxBytes);
        if (!decoded.IsLoaded)
        {
            pass.Removed.Add(new SvgRemoval(false, "an SVG data: URI that could not be read"));
            return null;
        }
        try
        {
            byte[] inner = Run(decoded.Content.Span, depth + 1, pass);
            string sanitized = "data:" + SvgMediaType + ";base64," + Convert.ToBase64String(inner);
            pass.Produced.Add(sanitized);
            return sanitized;
        }
        catch (Refused)
        {
            pass.Removed.Add(new SvgRemoval(false, "an SVG data: URI that is not well-formed"));
            return null;
        }
    }

    // A raster data: URI is kept only when its media type is one the codecs read and its bytes start as that format
    // does, so a rasterizer that sniffs content never meets SVG or XML under another name.
    private static bool IsCheckedRaster(string uri, string mediaType)
    {
        byte[][]? signatures = mediaType.ToLowerInvariant() switch
        {
            "image/png" =>
            [
                [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            ],
            "image/jpeg" =>
            [
                [0xFF, 0xD8, 0xFF],
            ],
            "image/gif" =>
            [
                [.. "GIF87a"u8],
                [.. "GIF89a"u8],
            ],
            "image/webp" =>
            [
                [.. "RIFF"u8],
            ],
            "image/bmp" =>
            [
                [.. "BM"u8],
            ],
            _ => null,
        };
        if (signatures is null)
            return false;
        ResourceLoadResult decoded = DataUri.Decode(uri, SvgDocument.MaxBytes);
        if (!decoded.IsLoaded)
            return false;
        ReadOnlySpan<byte> bytes = decoded.Content.Span;
        if (
            mediaType.Equals("image/webp", StringComparison.OrdinalIgnoreCase)
            && (bytes.Length < 12 || !bytes[8..12].SequenceEqual("WEBP"u8))
        )
            return false;
        foreach (byte[] signature in signatures)
            if (bytes.StartsWith(signature))
                return true;
        return false;
    }

    // Every url() that is not kept becomes none, which every property taking a url() accepts.
    private static string CleanUrls(string text, int depth, Pass pass)
    {
        var cleaned = new StringBuilder();
        int copied = 0;
        int from = 0;
        while (text.IndexOf("url(", from, StringComparison.OrdinalIgnoreCase) is >= 0 and var at)
        {
            if (!TryReadUrl(text, at + 4, out string address, out int end))
            {
                // A start before the last three characters of an unquoted address would read on to the same end.
                from = Math.Max(at + 4, end - 4);
                continue;
            }
            string? kept = CleanReference(address, depth, pass);
            if (!ReferenceEquals(kept, address))
            {
                cleaned.Append(text, copied, at - copied).Append(kept is null ? "none" : $"url(\"{kept}\")");
                copied = end;
            }
            from = end;
        }
        return Verified(cleaned.Append(text, copied, text.Length - copied).ToString(), pass);
    }

    // The address of a url( whose argument starts at an index, quoted or not, and the index after its ")"; false, with
    // the index where an unquoted address ends (else the argument's start), when the text there is not a whole url().
    private static bool TryReadUrl(string text, int start, out string address, out int end)
    {
        int at = SkipSpace(text, start);
        bool quoted = TryReadQuoted(text, at, out address, out end);
        if (!quoted)
        {
            end = at;
            while (end < text.Length && text[end] is not (')' or '"' or '\'') && !char.IsWhiteSpace(text[end]))
                end++;
            address = text[at..end];
        }
        int close = SkipSpace(text, end);
        if (close == text.Length || text[close] != ')')
        {
            if (quoted)
                end = start;
            return false;
        }
        end = close + 1;
        return true;
    }

    private static bool TryReadQuoted(string text, int at, out string value, out int end)
    {
        (value, end) = ("", at);
        if (at == text.Length || text[at] is not ('"' or '\''))
            return false;
        int close = text.IndexOf(text[at], at + 1);
        if (close < 0)
            return false;
        (value, end) = (text[(at + 1)..close], close + 1);
        return true;
    }

    private static int SkipSpace(string text, int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
            at++;
        return at;
    }

    // After that, the CSS tokenizer (which decodes escapes and drops comments) must find no @import and no
    // reference but kept ones, whatever their spelling; otherwise the whole text is removed.
    private static string Verified(string text, Pass pass)
    {
        if (text.AsSpan().IndexOfAny('(', '@') < 0)
            return text;
        List<CssToken> tokens = CssTokenizer.Tokenize(text, CancellationToken.None).Tokens;
        int inReference = 0;
        foreach (CssToken token in tokens)
        {
            string? offending = token.Kind switch
            {
                CssTokenKind.AtKeyword when token.Value.Equals("import", StringComparison.OrdinalIgnoreCase) => "@import",
                CssTokenKind.Url when !Kept(token.Value, pass) => token.Value,
                CssTokenKind.BadUrl => "url(",
                CssTokenKind.String when inReference > 0 && !Kept(token.Value, pass) => token.Value,
                _ => null,
            };
            if (offending is not null)
            {
                bool network = WebReference.Resolve(offending.Trim(), "/").Kind == WebReferenceKind.Network;
                pass.Removed.Add(new SvgRemoval(network, "a style holding a reference in a spelling it could not clean"));
                return "";
            }
            if (token.Kind == CssTokenKind.Function)
            {
                if (inReference > 0 || ReferenceFunctions.Contains(token.Value))
                    inReference++;
            }
            else if (token.Kind == CssTokenKind.OpenParenthesis && inReference > 0)
                inReference++;
            else if (token.Kind == CssTokenKind.CloseParenthesis && inReference > 0)
                inReference--;
        }
        return text;
    }

    private static bool Kept(string address, Pass pass)
    {
        string trimmed = address.Trim(' ', '\t', '\n', '\r', '\f');
        if (trimmed.StartsWith('#'))
            return true;
        if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;
        if (pass.Produced.Contains(trimmed))
            return true;
        int comma = trimmed.IndexOf(',');
        string mediaType = (comma < 0 ? trimmed[5..] : trimmed[5..comma]).Split(';')[0].Trim();
        return !mediaType.Equals(SvgMediaType, StringComparison.OrdinalIgnoreCase) && IsCheckedRaster(trimmed, mediaType);
    }

    // The functions whose string arguments are URLs (CSS Values 4 §4.5, CSS Images 4 §2).
    private static readonly HashSet<string> ReferenceFunctions = new(StringComparer.OrdinalIgnoreCase)
    {
        "url",
        "src",
        "image",
        "image-set",
        "-webkit-image-set",
        "cross-fade",
    };

    // Every @import is removed with the rest of its rule.
    private static string CleanStyle(string text, int depth, Pass pass)
    {
        const string Import = "@import";
        var cleaned = new StringBuilder();
        int copied = 0;
        int from = 0;
        while (text.IndexOf(Import, from, StringComparison.OrdinalIgnoreCase) is >= 0 and var at)
        {
            int argument = SkipSpace(text, at + Import.Length);
            bool url = string.Compare(text, argument, "url(", 0, 4, StringComparison.OrdinalIgnoreCase) == 0;
            if (
                url
                    ? !TryReadUrl(text, argument + 4, out string address, out int end)
                    : !TryReadQuoted(text, argument, out address, out end)
            )
            {
                // As in CleanUrls: only an @import whose url( ends where this address does can read anything else.
                from = Math.Max(at + Import.Length, end - 4 - Import.Length);
                continue;
            }
            bool network = WebReference.Resolve(address, "/").Kind == WebReferenceKind.Network;
            pass.Removed.Add(new SvgRemoval(network, $"the @import of {WebReference.Shown(address)}"));
            cleaned.Append(text, copied, at - copied);
            int semicolon = text.IndexOf(';', end);
            from = copied = semicolon < 0 ? text.Length : semicolon + 1;
        }
        return CleanUrls(cleaned.Append(text, copied, text.Length - copied).ToString(), depth, pass);
    }

    private sealed class Refused(string message) : Exception(message);

    // What one sanitization removed, and the SVG data: URIs it wrote, which are clean.
    private sealed class Pass
    {
        internal List<SvgRemoval> Removed { get; } = [];

        internal HashSet<string> Produced { get; } = new(StringComparer.Ordinal);
    }
}
