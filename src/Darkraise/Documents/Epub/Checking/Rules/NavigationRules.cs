using System.Xml;
using System.Xml.Linq;

namespace Darkraise.Documents.Epub.Checking.Rules;

/// <summary>
/// The table of contents: EPUB 3 declares a nav document and EPUB 2 an NCX, and every target either names resolves
/// to an entry. Fragments are not checked here; the content rule owns them.
/// </summary>
internal sealed class NavigationRule : IEpubCheckRule
{
    private const string NcxMediaType = "application/x-dtbncx+xml";

    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace Ncx = "http://www.daisy.org/z3986/2005/ncx/";

    public string Name => "Navigation";

    public void Run(EpubCheckContext context, CancellationToken ct)
    {
        if (context.Package is not { } package || package.Document.Root is not { } root)
        {
            return;
        }

        var folder = EpubHref.FolderOf(package.OpfPath);
        var lookup = new EntryLookup(context.Entries);
        var items = root.Elements(PackageNames.Opf + "manifest").Elements(PackageNames.Opf + "item").ToList();

        var nav = NavEntry(package, lookup);
        var tocId = (string?)root.Element(PackageNames.Opf + "spine")?.Attribute("toc");
        var ncx =
            Entry(lookup, folder, items.FirstOrDefault(item => tocId is not null && (string?)item.Attribute("id") == tocId))
            ?? Entry(
                lookup,
                folder,
                items.FirstOrDefault(item =>
                    string.Equals((string?)item.Attribute("media-type"), NcxMediaType, StringComparison.OrdinalIgnoreCase)
                )
            );

        if (package.Version == EpubPackageVersion.Epub3 && nav is null)
        {
            context.Report(
                EpubCheckCodes.NavMissing,
                EpubCheckSeverity.Warning,
                PackageNames.At(package.OpfPath),
                "The EPUB 3 book has no navigation document."
            );
        }

        if (package.Version == EpubPackageVersion.Epub2 && ncx is null)
        {
            context.Report(
                EpubCheckCodes.NcxMissing,
                EpubCheckSeverity.Warning,
                PackageNames.At(package.OpfPath),
                "The EPUB 2 book has no NCX table of contents."
            );
        }

        if (nav is not null)
        {
            // A navigation document that does not parse is the content rule's finding.
            CheckTargets(
                context,
                lookup,
                nav,
                XhtmlEntities.CreateReaderSettings(context.Options),
                document => NavTargets(document, ct),
                ct
            );
        }

        if (ncx is not null)
        {
            // The NCX doctype names a DTD that declares no character entities, so not fetching it loses nothing.
            var settings = XhtmlEntities.CreateReaderSettings(context.Options);
            settings.XmlResolver = null;
            var malformed = CheckTargets(context, lookup, ncx, settings, NcxTargets, ct);

            // EPUB 3 books keep an NCX only for old readers; encrypted bytes say nothing about the text underneath.
            if (malformed is not null && package.Version == EpubPackageVersion.Epub2 && !context.IsEncrypted)
            {
                context.Report(
                    EpubCheckCodes.NcxMissing,
                    EpubCheckSeverity.Warning,
                    PackageNames.At(ncx, malformed),
                    $"The NCX table of contents, {ncx}, cannot be read: {malformed.Message}",
                    new Dictionary<string, string> { ["malformed"] = "true" }
                );
            }
        }
    }

    /// <summary>The entry the manifest declares as the EPUB 3 navigation document, when the book holds it.</summary>
    internal static string? NavEntry(EpubCheckPackage package, EntryLookup lookup) =>
        Entry(
            lookup,
            EpubHref.FolderOf(package.OpfPath),
            package
                .Document.Root?.Elements(PackageNames.Opf + "manifest")
                .Elements(PackageNames.Opf + "item")
                .FirstOrDefault(item =>
                    ((string?)item.Attribute("properties"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("nav")
                    == true
                )
        );

    /// <summary>The links inside a <c>nav</c>, each once however deep navs nest, in one pass over the document.</summary>
    private static IEnumerable<(XElement Element, string Href)> NavTargets(XDocument document, CancellationToken ct)
    {
        XElement? outermost = null;
        XNode? node = document.Root;
        while (node is not null)
        {
            ct.ThrowIfCancellationRequested();
            if (node is XElement element)
            {
                if (outermost is null && element.Name == Xhtml + "nav")
                {
                    outermost = element;
                }
                else if (outermost is not null && element.Name == Xhtml + "a" && (string?)element.Attribute("href") is { } href)
                {
                    yield return (element, href);
                }

                if (element.FirstNode is { } child)
                {
                    node = child;
                    continue;
                }
            }

            while (node is not null)
            {
                if (ReferenceEquals(node, outermost))
                {
                    outermost = null;
                }

                if (node.NextNode is { } next)
                {
                    node = next;
                    break;
                }

                node = node.Parent;
            }
        }
    }

    private static IEnumerable<(XElement Element, string Href)> NcxTargets(XDocument document) =>
        from content in document.Descendants(Ncx + "content")
        let src = (string?)content.Attribute("src")
        where src is not null
        select (content, src!);

    private static string? Entry(EntryLookup lookup, string folder, XElement? item) =>
        (string?)item?.Attribute("href") is { } href && !EpubHref.IsRemote(href)
            ? lookup.Find(EpubHref.Resolve(folder, href)).Entry
            : null;

    /// <returns>Why the document does not parse, or null when it does or was not opened.</returns>
    private static XmlException? CheckTargets(
        EpubCheckContext context,
        EntryLookup lookup,
        string entryPath,
        XmlReaderSettings settings,
        Func<XDocument, IEnumerable<(XElement Element, string Href)>> targets,
        CancellationToken ct
    )
    {
        XDocument document;
        try
        {
            using var stream = context.OpenEntry(entryPath);
            if (stream is null)
            {
                return null;
            }

            if (ContentRule.Decode(ContentRule.ReadAll(stream), out _) is not { } text)
            {
                return new XmlException("Its bytes do not decode in the encoding it declares.");
            }

            document = Parse(text, settings);
        }
        catch (XmlException exception)
        {
            return exception;
        }

        var folder = EpubHref.FolderOf(entryPath);
        foreach (var (element, href) in targets(document))
        {
            ct.ThrowIfCancellationRequested();
            if (href.StartsWith('#') || EpubHref.IsRemote(href))
            {
                continue;
            }

            // A target that resolves only ignoring case still reaches its chapter; the manifest rule reports the case.
            if (lookup.Find(EpubHref.Resolve(folder, href)).Entry is null)
            {
                context.Report(
                    EpubCheckCodes.NavBrokenLink,
                    EpubCheckSeverity.Warning,
                    PackageNames.At(entryPath, element),
                    $"The table of contents links to {href}, which is not in the book.",
                    new Dictionary<string, string> { ["href"] = href }
                );
            }
        }

        return null;
    }

    private static XDocument Parse(string text, XmlReaderSettings settings)
    {
        try
        {
            using var reader = new DepthLimitedXmlReader(XmlReader.Create(new StringReader(text), settings));
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            // A doctype naming a DTD other than XHTML's is refused offline, which says nothing about the document.
            var offline = settings.Clone();
            offline.XmlResolver = null;
            using var reader = new DepthLimitedXmlReader(XmlReader.Create(new StringReader(text), offline));
            return XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
    }
}
