using System.Buffers;
using System.Text.Unicode;
using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Checking.Rules;

/// <summary>Resolves package hrefs to archive entry names.</summary>
internal static class EpubHref
{
    private static readonly SearchValues<char> SchemeCharacters = SearchValues.Create(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789+-."
    );

    /// <summary>The folder part of an entry path, with its trailing slash; empty at the archive root.</summary>
    public static string FolderOf(string entryPath) => entryPath[..(entryPath.LastIndexOf('/') + 1)];

    /// <summary>True for an href with a URL scheme, which names nothing inside the archive.</summary>
    public static bool IsRemote(string href)
    {
        var colon = href.IndexOf(':');
        return colon > 0 && char.IsAsciiLetter(href[0]) && !href.AsSpan(0, colon).ContainsAnyExcept(SchemeCharacters);
    }

    /// <summary>
    /// The entry path an href names relative to <paramref name="baseFolder"/>, URL-decoded and without its fragment;
    /// null when nothing is left or the path climbs out of the archive.
    /// </summary>
    public static string? Resolve(string baseFolder, string href)
    {
        var hash = href.IndexOf('#');
        var path = Uri.UnescapeDataString(hash >= 0 ? href[..hash] : href);
        var segments = new List<string>();
        foreach (var segment in (path.StartsWith('/') ? path : baseFolder + path).Split('/'))
        {
            switch (segment)
            {
                case "" or ".":
                    break;
                case "..":
                    if (segments.Count == 0)
                    {
                        return null;
                    }

                    segments.RemoveAt(segments.Count - 1);
                    break;
                default:
                    segments.Add(segment);
                    break;
            }
        }

        return segments.Count == 0 ? null : string.Join('/', segments);
    }

    /// <summary>An href for an entry under <paramref name="baseFolder"/>, each segment URL-encoded.</summary>
    public static string Relative(string baseFolder, string entryPath) =>
        string.Join('/', entryPath[baseFolder.Length..].Split('/').Select(Uri.EscapeDataString));
}

/// <summary>The archive's entry names, looked up exactly or ignoring case.</summary>
internal sealed class EntryLookup
{
    private readonly HashSet<string> _exact = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _folded = new(StringComparer.OrdinalIgnoreCase);

    public EntryLookup(IEnumerable<EpubEntryInfo> entries)
    {
        foreach (var entry in entries)
        {
            _exact.Add(entry.Name);
            _folded.TryAdd(entry.Name, entry.Name);
        }
    }

    /// <summary>The entry a resolved path names, and whether only a case-insensitive match found it.</summary>
    public (string? Entry, bool CaseMismatch) Find(string? path) =>
        path is null ? (null, false)
        : _exact.Contains(path) ? (path, false)
        : _folded.TryGetValue(path, out var entry) ? (entry, true)
        : (null, false);
}

/// <summary>
/// Media types told apart by their leading bytes. OpenType and TrueType count as one, the sfnt container, because
/// books declare either for both and readers do not care.
/// </summary>
internal static class MediaTypes
{
    public const int SniffBytes = 4096;

    private const string Sfnt = "sfnt";

    /// <summary>Declared media types the sniffer can confirm or contradict, each mapped to its family.</summary>
    private static readonly Dictionary<string, string> Families = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = "image/jpeg",
        ["image/jpg"] = "image/jpeg",
        ["image/png"] = "image/png",
        ["image/gif"] = "image/gif",
        ["image/webp"] = "image/webp",
        ["image/svg+xml"] = "image/svg+xml",
        ["application/xhtml+xml"] = "application/xhtml+xml",
        ["text/css"] = "text/css",
        ["application/x-dtbncx+xml"] = "application/x-dtbncx+xml",
        ["font/otf"] = Sfnt,
        ["font/ttf"] = Sfnt,
        ["font/sfnt"] = Sfnt,
        ["application/font-sfnt"] = Sfnt,
        ["application/vnd.ms-opentype"] = Sfnt,
        ["application/x-font-otf"] = Sfnt,
        ["application/x-font-opentype"] = Sfnt,
        ["application/x-font-ttf"] = Sfnt,
        ["application/x-font-truetype"] = Sfnt,
        ["font/woff"] = "font/woff",
        ["application/font-woff"] = "font/woff",
        ["application/x-font-woff"] = "font/woff",
        ["font/woff2"] = "font/woff2",
        ["application/font-woff2"] = "font/woff2",
    };

    /// <summary>The family of a declared media type, ignoring parameters; null when the sniffer cannot judge it.</summary>
    public static string? Family(string? mediaType)
    {
        if (mediaType is null)
        {
            return null;
        }

        var semicolon = mediaType.IndexOf(';');
        return Families.GetValueOrDefault((semicolon >= 0 ? mediaType[..semicolon] : mediaType).Trim());
    }

    /// <summary>The media type an entry's leading bytes show; null when they show none of the known types.</summary>
    public static string? Sniff(ReadOnlySpan<byte> head, bool truncated)
    {
        return head switch
        {
            [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
            [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..] => "image/png",
            [(byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'7' or (byte)'9', (byte)'a', ..] => "image/gif",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] =>
                "image/webp",
            [(byte)'O', (byte)'T', (byte)'T', (byte)'O', ..] => "font/otf",
            [0x00, 0x01, 0x00, 0x00, ..] or [(byte)'t', (byte)'r', (byte)'u', (byte)'e', ..] => "font/ttf",
            [(byte)'w', (byte)'O', (byte)'F', (byte)'F', ..] => "font/woff",
            [(byte)'w', (byte)'O', (byte)'F', (byte)'2', ..] => "font/woff2",
            [0xFE, 0xFF, ..] or [0xFF, 0xFE, ..] => SniffXml(head),
            _ => SniffText(head, truncated),
        };
    }

    private static string? SniffText(ReadOnlySpan<byte> head, bool truncated)
    {
        var text = head.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? head[3..] : head;
        var start = text.IndexOfAnyExcept(" \t\r\n"u8);
        if (start < 0)
        {
            return null;
        }

        if (text[start] == (byte)'<')
        {
            return SniffXml(head);
        }

        // A prefix cut mid-character is still text; anything else that is not UTF-8 is not a style sheet.
        for (var cut = 0; cut <= (truncated ? 3 : 0) && cut < text.Length; cut++)
        {
            var candidate = text[..^cut];
            if (candidate.IndexOf((byte)0) < 0 && Utf8.IsValid(candidate))
            {
                return "text/css";
            }
        }

        return null;
    }

    private static string? SniffXml(ReadOnlySpan<byte> head)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
        };
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(head.ToArray()), settings);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element)
                {
                    return reader.LocalName switch
                    {
                        "html" => "application/xhtml+xml",
                        "svg" => "image/svg+xml",
                        "ncx" => "application/x-dtbncx+xml",
                        _ => null,
                    };
                }
            }
        }
        catch (XmlException) { }

        return null;
    }
}

/// <summary>Manifest items against the archive: present, exactly cased, truthfully typed, and nothing left out.</summary>
internal sealed class ManifestRule : IEpubCheckRule
{
    public string Name => "Manifest";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        if (context.Package is not { } package || package.Document.Root is not { } root)
        {
            return;
        }

        var folder = EpubHref.FolderOf(package.OpfPath);
        var lookup = new EntryLookup(context.Entries);
        var spine = package.Spine.ToHashSet(StringComparer.Ordinal);
        var manifested = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in root.Elements(PackageNames.Opf + "manifest").Elements(PackageNames.Opf + "item"))
        {
            ct.ThrowIfCancellationRequested();
            var href = (string?)item.Attribute("href") ?? string.Empty;
            if (EpubHref.IsRemote(href))
            {
                continue;
            }

            var id = (string?)item.Attribute("id") ?? string.Empty;
            var location = PackageNames.At(package.OpfPath, item);
            var (entry, caseMismatch) = lookup.Find(EpubHref.Resolve(folder, href));
            if (entry is null)
            {
                context.Report(
                    EpubCheckCodes.ManifestHrefMissing,
                    EpubCheckSeverity.Error,
                    location,
                    $"The manifest item {id} points at {href}, which is not in the book.",
                    new Dictionary<string, string>
                    {
                        ["href"] = href,
                        ["id"] = id,
                        ["inSpine"] = spine.Contains(id) ? "true" : "false",
                    }
                );
                continue;
            }

            manifested.Add(entry);
            if (caseMismatch)
            {
                context.Report(
                    EpubCheckCodes.ManifestHrefCaseMismatch,
                    EpubCheckSeverity.Warning,
                    location,
                    $"The manifest item {id} points at {href}, but the entry is cased {entry}.",
                    new Dictionary<string, string> { ["href"] = href, ["id"] = id }
                );
            }

            CheckMediaType(context, item, entry, href, id, location);
        }

        foreach (var entry in context.Entries)
        {
            var name = entry.Name;
            if (
                name.EndsWith('/')
                || name == "mimetype"
                || name.StartsWith("META-INF/", StringComparison.Ordinal)
                || name == package.OpfPath
                || !name.StartsWith(folder, StringComparison.Ordinal)
                || manifested.Contains(name)
            )
            {
                continue;
            }

            context.Report(
                EpubCheckCodes.UnmanifestedEntry,
                EpubCheckSeverity.Info,
                PackageNames.At(name),
                $"{name} is in the book but not in the manifest.",
                new Dictionary<string, string> { ["href"] = EpubHref.Relative(folder, name) }
            );
        }
    }

    private static void CheckMediaType(
        EpubCheckContext context,
        XElement item,
        string entry,
        string href,
        string id,
        EpubCheckLocation location
    )
    {
        // Encrypted and obfuscated bytes say nothing about the type underneath.
        if (context.IsEncrypted || context.ObfuscatedEntries.Contains(entry))
        {
            return;
        }

        var declared = (string?)item.Attribute("media-type");
        var family = MediaTypes.Family(declared);
        if (family is null || context.ReadPrefix(entry, MediaTypes.SniffBytes) is not { } head)
        {
            return;
        }

        var sniffed = MediaTypes.Sniff(head, head.Length == MediaTypes.SniffBytes);
        if (sniffed is null || MediaTypes.Family(sniffed) == family)
        {
            return;
        }

        // Any text sniffs as a style sheet, so it is no evidence against a type that is text itself: the document may
        // only have something before its root element, which the content and navigation rules report.
        if (sniffed == "text/css" && family is ("application/xhtml+xml" or "application/x-dtbncx+xml" or "image/svg+xml"))
        {
            return;
        }

        context.Report(
            EpubCheckCodes.ManifestMediaTypeWrong,
            EpubCheckSeverity.Warning,
            location,
            $"The manifest item {id} is declared {declared}, but {href} is {sniffed}.",
            new Dictionary<string, string>
            {
                ["href"] = href,
                ["id"] = id,
                ["mediaType"] = sniffed,
            }
        );
    }
}

/// <summary>The reading order: at least one itemref, each naming a manifest item.</summary>
internal sealed class SpineRule : IEpubCheckRule
{
    public string Name => "Spine";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        if (context.Package is not { } package || package.Document.Root is not { } root)
        {
            return;
        }

        var spine = root.Element(PackageNames.Opf + "spine");
        if (package.Spine.Count == 0)
        {
            context.Report(
                EpubCheckCodes.SpineEmpty,
                EpubCheckSeverity.Error,
                spine is null ? PackageNames.At(package.OpfPath) : PackageNames.At(package.OpfPath, spine),
                "The spine lists nothing to read."
            );
            return;
        }

        foreach (var itemref in spine!.Elements(PackageNames.Opf + "itemref"))
        {
            var idref = (string?)itemref.Attribute("idref") ?? string.Empty;
            if (!package.Manifest.ContainsKey(idref))
            {
                context.Report(
                    EpubCheckCodes.SpineIdrefUnknown,
                    EpubCheckSeverity.Error,
                    PackageNames.At(package.OpfPath, itemref),
                    $"The spine names {idref}, which is not in the manifest.",
                    new Dictionary<string, string> { ["id"] = idref }
                );
            }
        }
    }
}

/// <summary>
/// A cover a reader can find: declared by EPUB 3 <c>cover-image</c> or EPUB 2 <c>meta name="cover"</c>, or else
/// guessed from images named cover.
/// </summary>
internal sealed class CoverRule : IEpubCheckRule
{
    public string Name => "Cover";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        if (context.Package is not { } package || package.Document.Root is not { } root)
        {
            return;
        }

        var items = root.Elements(PackageNames.Opf + "manifest").Elements(PackageNames.Opf + "item").ToList();
        var declared =
            items.Any(item =>
                ((string?)item.Attribute("properties"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("cover-image")
                == true
            )
            || root.Elements(PackageNames.Opf + "metadata")
                .Descendants(PackageNames.Opf + "meta")
                .Any(meta =>
                    (string?)meta.Attribute("name") == "cover" && !string.IsNullOrWhiteSpace((string?)meta.Attribute("content"))
                );
        if (declared)
        {
            return;
        }

        var folder = EpubHref.FolderOf(package.OpfPath);
        var lookup = new EntryLookup(context.Entries);
        var candidates = items
            .Where(item =>
                ((string?)item.Attribute("media-type"))?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true
                && (string?)item.Attribute("href") is { } href
                && !EpubHref.IsRemote(href)
                && FileName(href).Contains("cover", StringComparison.OrdinalIgnoreCase)
                && lookup.Find(EpubHref.Resolve(folder, href)).Entry is not null
            )
            .ToList();
        var location = PackageNames.At(package.OpfPath);
        if (candidates is [var only])
        {
            var href = (string)only.Attribute("href")!;
            context.Report(
                EpubCheckCodes.CoverUndeclared,
                EpubCheckSeverity.Info,
                location,
                $"No cover is declared; {href} is the only image named cover.",
                new Dictionary<string, string> { ["href"] = href, ["id"] = (string?)only.Attribute("id") ?? string.Empty }
            );
        }
        else if (candidates.Count > 1)
        {
            context.Report(
                EpubCheckCodes.CoverUndeclaredAmbiguous,
                EpubCheckSeverity.Info,
                location,
                $"No cover is declared, and {candidates.Count} images are named cover.",
                new Dictionary<string, string>
                {
                    ["candidates"] = string.Join(';', candidates.Select(item => (string)item.Attribute("href")!)),
                }
            );
        }
    }

    private static string FileName(string href)
    {
        var path = href.Split('#')[0];
        return Uri.UnescapeDataString(path[(path.LastIndexOf('/') + 1)..]);
    }
}
