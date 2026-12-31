using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>An XML file of a book with the places of its elements, and what is wrong with how it is written.</summary>
internal sealed partial class XmlFile
{
    private const int MaxDepth = 256;
    private const int MaxEntityCharacters = 1 << 20;

    private XmlFile(XDocument document, string? publicId, string? systemId, bool hasDoctype) =>
        (Document, PublicId, SystemId, HasDoctype) = (document, publicId, systemId, hasDoctype);

    internal XDocument Document { get; }

    internal XElement Root => Document.Root!;

    internal bool HasDoctype { get; }

    internal string? PublicId { get; }

    internal string? SystemId { get; }

    /// <summary>Reads a file and reports what is wrong; null when it cannot be read.</summary>
    internal static XmlFile? Read(ValidationContext context, string path, byte[] bytes, bool isXhtml = false)
    {
        if (!CheckEncoding(context, path, bytes, isXhtml))
            return null;
        if (VersionPattern().Match(Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 200))) is { Success: true })
        {
            context.Error("HTM-001", path, null, "The file is XML 1.1; only XML 1.0 is allowed.");
            return null;
        }

        try
        {
            string? publicId = null,
                systemId = null;
            bool hasDoctype = false;
            using (var reader = Open(bytes))
            {
                while (reader.Read())
                {
                    context.CancellationToken.ThrowIfCancellationRequested();
                    if (reader.NodeType == XmlNodeType.DocumentType)
                    {
                        hasDoctype = true;
                        (publicId, systemId) = (reader.GetAttribute("PUBLIC"), reader.GetAttribute("SYSTEM"));
                        if (ExternalEntityPattern().IsMatch(reader.Value))
                            context.Error("HTM-003", path, null, "An entity of another file is declared, which is not allowed.");
                    }

                    if (reader.Depth >= MaxDepth)
                    {
                        context.Fatal("RSC-016", path, null, $"Elements are nested deeper than {MaxDepth} levels.");
                        return null;
                    }
                }
            }

            using XmlReader second = Open(bytes);
            return new XmlFile(
                XDocument.Load(second, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace),
                publicId,
                systemId,
                hasDoctype
            );
        }
        catch (XmlException error)
        {
            context.Add(
                new EpubFinding(
                    "RSC-016",
                    EpubSeverity.Fatal,
                    $"The file is no well-formed XML: {error.Message}",
                    path,
                    error.LineNumber,
                    error.LinePosition
                )
            );
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or DecoderFallbackException)
        {
            context.Fatal("RSC-016", path, null, $"The file cannot be read as XML: {error.Message}");
        }

        return null;
    }

    private static XmlReader Open(byte[] bytes) =>
        XmlReader.Create(
            new MemoryStream(bytes),
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Parse,
                XmlResolver = new KnownEntities(),
                MaxCharactersFromEntities = MaxEntityCharacters,
            }
        );

    private static bool CheckEncoding(ValidationContext context, string path, byte[] bytes, bool isXhtml)
    {
        string name = GetEncodingName(bytes);
        if (name == "utf-8")
            return true;
        if (isXhtml)
        {
            context.Error("HTM-058", path, null, $"The document is written in {name} and not in UTF-8.");
            return name.StartsWith("utf-16", StringComparison.Ordinal);
        }

        if (name.StartsWith("utf-16", StringComparison.Ordinal))
        {
            context.Warn("RSC-027", path, null, "The file is written in UTF-16; UTF-8 is better.");
            return true;
        }

        context.Error("RSC-028", path, null, $"The file is written in {name} and not in UTF-8.");
        return name is not "utf-32";
    }

    /// <summary>The encoding that the first bytes of a file show or that it declares, in small letters.</summary>
    internal static string GetEncodingName(ReadOnlySpan<byte> bytes)
    {
        if (bytes is [0, 0, 0xFE, 0xFF, ..] or [0xFF, 0xFE, 0, 0, ..] or [0, 0, 0, (byte)'<', ..] or [(byte)'<', 0, 0, 0, ..])
            return "utf-32";
        if (bytes is [0xFE, 0xFF, ..] or [0xFF, 0xFE, ..] or [0, (byte)'<', ..] or [(byte)'<', 0, ..])
            return "utf-16";
        return EncodingPattern().Match(Encoding.Latin1.GetString(bytes[..Math.Min(bytes.Length, 200)])) is { Success: true } match
            ? match.Groups[1].Value.ToLowerInvariant()
            : "utf-8";
    }

    [GeneratedRegex("""^\W{0,3}<\?xml[^>]*?encoding\s*=\s*["']([^"']+)["']""")]
    private static partial Regex EncodingPattern();

    [GeneratedRegex("""^\W{0,3}<\?xml\s+version\s*=\s*["']1\.1["']""")]
    private static partial Regex VersionPattern();

    [GeneratedRegex("""<!ENTITY\s+(%\s+)?[^\s"'>]+\s+(SYSTEM|PUBLIC)\b""")]
    private static partial Regex ExternalEntityPattern();

    // Nothing is loaded: the entities of XHTML are known, and every other declaration is empty.
    private sealed class KnownEntities : XmlResolver
    {
        private static readonly byte[] s_entities = Encoding.UTF8.GetBytes(
            string.Concat(
                XhtmlEntities
                    .Names.Where(name => name is not ("lt" or "gt" or "amp" or "quot"))
                    .Select(name => $"<!ENTITY {name} \"&#{(int)NamedReferences.Texts[name][0]};\">")
            )
        );

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri) =>
            new(
                relativeUri?.Contains("//DTD XHTML", StringComparison.Ordinal) == true
                || relativeUri?.Contains("/xhtml", StringComparison.OrdinalIgnoreCase) == true
                    ? "known:xhtml"
                    : "known:nothing"
            );

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) =>
            new MemoryStream(absoluteUri.OriginalString == "known:xhtml" ? s_entities : []);
    }
}
