using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Checking.Rules;

/// <summary>
/// Each XHTML document in the spine, read once: its encoding, whether it parses, its ids and the entries it links to.
/// A navigation document outside the spine is read for its encoding and form only; the navigation rule owns its links.
/// </summary>
internal sealed partial class ContentRule : IEpubCheckRule
{
    private const string XhtmlMediaType = "application/xhtml+xml";
    private const int DeclarationBytes = 4096;

    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public string Name => "Content";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        // Encrypted bytes say nothing about the text underneath.
        if (context.Package is not { } package || context.IsEncrypted)
        {
            return;
        }

        var settings = XhtmlEntities.CreateReaderSettings(context.Options);
        var lookup = new EntryLookup(context.Entries);
        var spine = SpineDocuments(package, lookup).ToList();
        var nav = NavigationRule.NavEntry(package, lookup);
        foreach (var entry in nav is null || spine.Contains(nav) ? spine : [.. spine, nav])
        {
            ct.ThrowIfCancellationRequested();
            using var stream = context.OpenEntry(entry);
            if (stream is null)
            {
                continue;
            }

            var text = Decode(ReadAll(stream), out var mislabelled);
            if (mislabelled is { } encoding)
            {
                ReportEncoding(context, entry, encoding.Declared, encoding.StrictDecodes);
            }

            if (text is not null && Parse(context, entry, text, settings) is { } document && spine.Contains(entry))
            {
                CheckIdsAndLinks(context, lookup, entry, document, ct);
            }
        }
    }

    private static IEnumerable<string> SpineDocuments(EpubCheckPackage package, EntryLookup lookup)
    {
        var folder = EpubHref.FolderOf(package.OpfPath);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var idref in package.Spine)
        {
            if (
                package.Manifest.TryGetValue(idref, out var item)
                && ((string?)item.Attribute("media-type"))?.Split(';')[0].Trim() is { } mediaType
                && string.Equals(mediaType, XhtmlMediaType, StringComparison.OrdinalIgnoreCase)
                && (string?)item.Attribute("href") is { } href
                && !EpubHref.IsRemote(href)
                && lookup.Find(EpubHref.Resolve(folder, href)).Entry is { } entry
                && seen.Add(entry)
            )
            {
                yield return entry;
            }
        }
    }

    /// <summary>
    /// The document's text, or null when it cannot be decoded. The encoding comes from the BOM, then the XML
    /// declaration, then <c>meta charset</c>; <paramref name="mislabelled"/> is set for anything but sound UTF-8 or
    /// UTF-16, with whether the bytes decode in the encoding they declare.
    /// </summary>
    internal static string? Decode(byte[] bytes, out (string Declared, bool StrictDecodes)? mislabelled)
    {
        mislabelled = null;
        if (bytes is [0xFF, 0xFE, ..] or [0xFE, 0xFF, ..])
        {
            var wide = TryDecode(new UnicodeEncoding(bytes[0] == 0xFE, false, true), bytes.AsSpan(2));
            if (wide is null)
            {
                mislabelled = ("utf-16", false);
            }

            return wide;
        }

        var bom = bytes is [0xEF, 0xBB, 0xBF, ..];
        var declared = bom ? "utf-8" : DeclaredEncoding(bytes);
        if (declared is null || IsUtf8(declared))
        {
            var text = TryDecode(StrictUtf8, bom ? bytes.AsSpan(3) : bytes);
            if (text is null)
            {
                // Bytes that are not UTF-8 under a UTF-8 or absent declaration are some other encoding, unnamed.
                mislabelled = (declared ?? string.Empty, false);
            }

            return text;
        }

        if (declared.StartsWith("utf-16", StringComparison.OrdinalIgnoreCase))
        {
            // The label was read one byte per character, so the bytes cannot be the UTF-16 it names.
            mislabelled = (declared, false);
            return TryDecode(StrictUtf8, bytes);
        }

        var decoded = Lookup(declared) is { } encoding ? TryDecode(encoding, bytes) : null;
        mislabelled = (declared, decoded is not null);
        return decoded;
    }

    private static string? DeclaredEncoding(byte[] bytes)
    {
        var head = Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, DeclarationBytes));
        var match = XmlDeclarationEncoding().Match(head);
        if (!match.Success)
        {
            match = MetaCharset().Match(head);
        }

        return match.Success ? match.Groups[1].Value : null;
    }

    private static bool IsUtf8(string name) =>
        name.Equals("utf-8", StringComparison.OrdinalIgnoreCase) || name.Equals("utf8", StringComparison.OrdinalIgnoreCase);

    private static Encoding? Lookup(string name)
    {
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(
                    name,
                    EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback
                ) ?? Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            // .NET knows UTF-7 by name and refuses to create it.
            return null;
        }
    }

    private static string? TryDecode(Encoding encoding, ReadOnlySpan<byte> bytes)
    {
        try
        {
            return encoding.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static void ReportEncoding(EpubCheckContext context, string entry, string declared, bool strictDecodes) =>
        context.Report(
            EpubCheckCodes.EncodingNotUtf8,
            EpubCheckSeverity.Warning,
            PackageNames.At(entry),
            declared.Length == 0 ? $"{entry} is not UTF-8 and names no encoding."
                : strictDecodes ? $"{entry} is encoded as {declared}, not UTF-8."
                : $"{entry} declares {declared}, but its bytes do not decode in it.",
            new Dictionary<string, string> { ["declared"] = declared, ["strictDecodes"] = strictDecodes ? "true" : "false" }
        );

    /// <summary>
    /// Parses the text; on failure, tells an entity expansion past the bounds from a malformed document by parsing
    /// again without the entity cap, and a refused external DTD from either by parsing without the resolver.
    /// </summary>
    private static XDocument? Parse(EpubCheckContext context, string entry, string text, XmlReaderSettings settings)
    {
        XmlException first;
        try
        {
            return Load(text, settings);
        }
        catch (XmlException exception)
        {
            first = exception;
        }

        // Up to its failure the first parse read at most the text and the entity cap, so a document bound past that
        // replays a malformed document exactly while an expansion stops on the document bound instead, cheaply.
        var uncapped = settings.Clone();
        uncapped.MaxCharactersFromEntities = 0;
        uncapped.MaxCharactersInDocument = Math.Min(
            settings.MaxCharactersInDocument,
            text.Length + (2 * settings.MaxCharactersFromEntities) + 1
        );
        if (!FailsAt(text, uncapped, first))
        {
            context.Report(
                EpubCheckCodes.EntryTooLarge,
                EpubCheckSeverity.Warning,
                PackageNames.At(entry),
                $"{entry} expands its entities past the checker's bound and was not checked.",
                new Dictionary<string, string> { ["limit"] = "entities" }
            );
            return null;
        }

        // A doctype naming a DTD other than XHTML's is refused offline, which says nothing about the document.
        var offline = settings.Clone();
        offline.XmlResolver = null;
        try
        {
            return Load(text, offline);
        }
        catch (XmlException)
        {
            context.Report(
                EpubCheckCodes.XhtmlNotWellFormed,
                EpubCheckSeverity.Error,
                PackageNames.At(entry, first),
                $"{entry} is not well-formed XML: {first.Message}"
            );
            return null;
        }
    }

    private static bool FailsAt(string text, XmlReaderSettings settings, XmlException first)
    {
        try
        {
            Load(text, settings);
            return false;
        }
        catch (XmlException exception)
        {
            // The same input fails the same way unless a bound was involved: an expansion stopped by the entity cap
            // can stop again at the same reference, on the document bound instead.
            return exception.LineNumber == first.LineNumber
                && exception.LinePosition == first.LinePosition
                && exception.Message == first.Message;
        }
    }

    private static XDocument Load(string text, XmlReaderSettings settings)
    {
        // A TextReader makes the reader ignore the declared encoding, which Decode has already applied.
        using var reader = new DepthLimitedXmlReader(XmlReader.Create(new StringReader(text), settings));
        return XDocument.Load(reader, LoadOptions.SetLineInfo);
    }

    private static void CheckIdsAndLinks(
        EpubCheckContext context,
        EntryLookup lookup,
        string entry,
        XDocument document,
        CancellationToken ct
    )
    {
        var folder = EpubHref.FolderOf(entry);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = new HashSet<string>(StringComparer.Ordinal);
        var broken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in document.Descendants())
        {
            ct.ThrowIfCancellationRequested();
            if ((string?)element.Attribute("id") is { } id && !ids.Add(id) && duplicates.Add(id))
            {
                context.Report(
                    EpubCheckCodes.DuplicateIds,
                    EpubCheckSeverity.Warning,
                    PackageNames.At(entry, element),
                    $"The id {id} appears more than once in {entry}.",
                    new Dictionary<string, string> { ["id"] = id }
                );
            }

            foreach (var attribute in element.Attributes())
            {
                if (attribute.Name != "href" && attribute.Name != "src" && attribute.Name != XLink + "href")
                {
                    continue;
                }

                // Fragments are not followed: a link reaches its entry or it does not.
                var href = attribute.Value.Trim();
                if (
                    href.Length == 0
                    || href.StartsWith('#')
                    || EpubHref.IsRemote(href)
                    || lookup.Find(EpubHref.Resolve(folder, href)).Entry is not null
                    || !broken.Add(href)
                )
                {
                    continue;
                }

                context.Report(
                    EpubCheckCodes.BrokenInternalLink,
                    EpubCheckSeverity.Info,
                    PackageNames.At(entry, element),
                    $"{entry} links to {href}, which is not in the book.",
                    new Dictionary<string, string> { ["href"] = href }
                );
            }
        }
    }

    internal static byte[] ReadAll(Stream stream)
    {
        if (stream is MemoryStream memory)
        {
            return memory.ToArray();
        }

        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    [GeneratedRegex("""^\s*<\?xml[^>]*?\bencoding\s*=\s*["']([A-Za-z0-9._:-]+)["']""")]
    private static partial Regex XmlDeclarationEncoding();

    [GeneratedRegex("""<meta\b[^>]*?\bcharset\s*=\s*["']?([A-Za-z0-9._:-]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex MetaCharset();
}
