using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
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
/// decoded and sanitized the same way, to a nesting depth of 4, the document itself counting 1.
/// </summary>
internal static partial class SvgSanitizer
{
    internal const int MaxDepth = 4;

    private const string SvgMediaType = "image/svg+xml";

    internal static SvgSanitized Sanitize(ReadOnlySpan<byte> document)
    {
        var removed = new List<SvgRemoval>();
        try
        {
            return new SvgSanitized(Run(document, 1, removed), removed, null);
        }
        catch (Refused e)
        {
            return new SvgSanitized(null, removed, e.Message);
        }
    }

    private static byte[] Run(ReadOnlySpan<byte> document, int depth, List<SvgRemoval> removed)
    {
        if (document.Length > SvgDocument.MaxBytes)
            throw new Refused($"The SVG is {document.Length:N0} bytes; at most {SvgDocument.MaxBytes:N0} are read.");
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
                Copy(reader, writer, HasDoctype(text), depth, removed);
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

    private static void Copy(XmlReader reader, XmlWriter writer, bool doctype, int depth, List<SvgRemoval> removed)
    {
        var open = new Stack<string>();
        bool root = true;
        while (reader.Read())
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.ProcessingInstruction:
                    removed.Add(new SvgRemoval(false, $"the processing instruction {reader.Name}"));
                    break;
                case XmlNodeType.Element:
                    if (root && (reader.LocalName != "svg" || reader.NamespaceURI is not ("" or SvgDocument.Namespace)))
                        throw new Refused("The document's root is not an SVG svg element.");
                    if (root && doctype)
                        removed.Add(new SvgRemoval(false, "the document type declaration"));
                    root = false;
                    bool empty = reader.IsEmptyElement;
                    writer.WriteStartElement(reader.Prefix, reader.LocalName, reader.NamespaceURI);
                    CopyAttributes(reader, writer, depth, removed);
                    if (empty)
                        writer.WriteEndElement();
                    else
                        open.Push(reader.LocalName);
                    break;
                case XmlNodeType.EndElement:
                    open.Pop();
                    writer.WriteFullEndElement();
                    break;
                case XmlNodeType.Text:
                    writer.WriteString(InStyle(open) ? CleanStyle(reader.Value, depth, removed) : reader.Value);
                    break;
                case XmlNodeType.CDATA:
                    writer.WriteCData(InStyle(open) ? CleanStyle(reader.Value, depth, removed) : reader.Value);
                    break;
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    writer.WriteWhitespace(reader.Value);
                    break;
            }
        }
        if (root)
            throw new Refused("The document's root is not an SVG svg element.");
    }

    private static bool InStyle(Stack<string> open) => open.TryPeek(out string? name) && name == "style";

    private static void CopyAttributes(XmlReader reader, XmlWriter writer, int depth, List<SvgRemoval> removed)
    {
        if (!reader.MoveToFirstAttribute())
            return;
        do
        {
            string value = reader.Value;
            if (reader.LocalName == "href" && reader.Prefix != "xmlns")
            {
                if (CleanReference(value, depth, removed) is not { } kept)
                    continue;
                value = kept;
            }
            else if (reader.Prefix != "xmlns" && reader.Name != "xmlns")
            {
                value = CleanUrls(value, depth, removed);
            }
            writer.WriteAttributeString(reader.Prefix, reader.LocalName, reader.NamespaceURI, value);
        } while (reader.MoveToNextAttribute());
        reader.MoveToElement();
    }

    // A reference kept as it is (a fragment, a data: URI that is not SVG), a data: SVG sanitized, or null: removed.
    private static string? CleanReference(string reference, int depth, List<SvgRemoval> removed)
    {
        string trimmed = reference.Trim(' ', '\t', '\n', '\r', '\f');
        if (trimmed.StartsWith('#'))
            return reference;
        if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return CleanData(trimmed, depth, removed);
        bool network = WebReference.Resolve(trimmed, "/").Kind == WebReferenceKind.Network;
        removed.Add(new SvgRemoval(network, $"the reference {WebReference.Shown(trimmed)}"));
        return null;
    }

    private static string? CleanData(string uri, int depth, List<SvgRemoval> removed)
    {
        int comma = uri.IndexOf(',');
        string mediaType = (comma < 0 ? uri[5..] : uri[5..comma]).Split(';')[0].Trim();
        if (!mediaType.Equals(SvgMediaType, StringComparison.OrdinalIgnoreCase))
            return uri;
        if (depth + 1 > MaxDepth)
        {
            removed.Add(new SvgRemoval(false, $"an SVG data: URI nested more than {MaxDepth} deep"));
            return null;
        }
        ResourceLoadResult decoded = DataUri.Decode(uri, SvgDocument.MaxBytes);
        if (!decoded.IsLoaded)
        {
            removed.Add(new SvgRemoval(false, "an SVG data: URI that could not be read"));
            return null;
        }
        try
        {
            byte[] inner = Run(decoded.Content.Span, depth + 1, removed);
            return "data:" + SvgMediaType + ";base64," + Convert.ToBase64String(inner);
        }
        catch (Refused)
        {
            removed.Add(new SvgRemoval(false, "an SVG data: URI that is not well-formed"));
            return null;
        }
    }

    // Every url() that is not kept becomes none, which every property taking a url() accepts.
    private static string CleanUrls(string text, int depth, List<SvgRemoval> removed)
    {
        if (text.IndexOf("url(", StringComparison.OrdinalIgnoreCase) < 0)
            return text;
        return UrlPattern()
            .Replace(
                text,
                match =>
                {
                    string address = Address(match);
                    return CleanReference(address, depth, removed) is { } kept
                        ? (ReferenceEquals(kept, address) ? match.Value : $"url(\"{kept}\")")
                        : "none";
                }
            );
    }

    private static string CleanStyle(string text, int depth, List<SvgRemoval> removed)
    {
        if (text.Contains("@import", StringComparison.OrdinalIgnoreCase))
            text = ImportPattern()
                .Replace(
                    text,
                    match =>
                    {
                        string address = Address(match);
                        bool network = WebReference.Resolve(address, "/").Kind == WebReferenceKind.Network;
                        removed.Add(new SvgRemoval(network, $"the @import of {WebReference.Shown(address)}"));
                        return "";
                    }
                );
        return CleanUrls(text, depth, removed);
    }

    private static string Address(Match match)
    {
        for (int group = 1; group < match.Groups.Count; group++)
            if (match.Groups[group].Success)
                return match.Groups[group].Value;
        return "";
    }

    [GeneratedRegex(
        """url\(\s*(?:"([^"]*)"|'([^']*)'|([^)\s"']*))\s*\)""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex UrlPattern();

    [GeneratedRegex(
        """@import\s*(?:url\(\s*(?:"([^"]*)"|'([^']*)'|([^)\s"']*))\s*\)|"([^"]*)"|'([^']*)')[^;]*;?""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex ImportPattern();

    private sealed class Refused(string message) : Exception(message);
}
