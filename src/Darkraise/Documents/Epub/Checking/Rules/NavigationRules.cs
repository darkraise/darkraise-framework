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

        var nav = Entry(
            lookup,
            folder,
            items.FirstOrDefault(item =>
                ((string?)item.Attribute("properties"))?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("nav") == true
            )
        );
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
            CheckTargets(context, lookup, nav, XhtmlEntities.CreateReaderSettings(context.Options), NavTargets, ct);
        }

        if (ncx is not null)
        {
            // The NCX doctype names a DTD that declares no character entities, so skipping it loses nothing.
            var settings = XhtmlEntities.CreateReaderSettings(context.Options);
            settings.DtdProcessing = DtdProcessing.Ignore;
            settings.XmlResolver = null;
            CheckTargets(context, lookup, ncx, settings, NcxTargets, ct);
        }
    }

    private static IEnumerable<(XElement Element, string Href)> NavTargets(XDocument document) =>
        from anchor in document.Descendants(Xhtml + "nav").Descendants(Xhtml + "a")
        let href = (string?)anchor.Attribute("href")
        where href is not null
        select (anchor, href!);

    private static IEnumerable<(XElement Element, string Href)> NcxTargets(XDocument document) =>
        from content in document.Descendants(Ncx + "content")
        let src = (string?)content.Attribute("src")
        where src is not null
        select (content, src!);

    private static string? Entry(EntryLookup lookup, string folder, XElement? item) =>
        (string?)item?.Attribute("href") is { } href && !EpubHref.IsRemote(href)
            ? lookup.Find(EpubHref.Resolve(folder, href)).Entry
            : null;

    private static void CheckTargets(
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
                return;
            }

            using var reader = XmlReader.Create(stream, settings);
            document = XDocument.Load(reader, LoadOptions.SetLineInfo);
        }
        catch (XmlException)
        {
            // A navigation document that does not parse is the content rule's finding.
            return;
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
    }
}
