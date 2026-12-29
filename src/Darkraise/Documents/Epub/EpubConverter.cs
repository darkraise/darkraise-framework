using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Documents.FictionBook;

namespace Darkraise.Documents.Epub;

/// <summary>Writes a book of any format as an EPUB 3: its files as they are, and a new package document around them.</summary>
internal static class EpubConverter
{
    private const string PackageName = "package.opf";
    private const string NavigationName = "nav.xhtml";
    private const string NcxName = "toc.ncx";

    private static readonly XNamespace s_opf = "http://www.idpf.org/2007/opf";
    private static readonly XNamespace s_dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace s_ncx = "http://www.daisy.org/z3986/2005/ncx/";
    private static readonly XNamespace s_html = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace s_ocf = "urn:oasis:names:tc:opendocument:xmlns:container";

    internal static void Write(IBook book, Stream stream, CancellationToken cancellationToken)
    {
        BookResource[] files =
        [
            .. book
                .Resources.DistinctBy(file => FileNames.Fold(file.Path))
                // The new book has its own table of contents, and nothing would name the files of a read-aloud one.
                .Where(file => MediaTypes.Clean(file.MediaType) is not (MediaTypes.Ncx or MediaTypes.Smil)),
        ];
        // The files are under a folder of their own where one of them has a name that is needed.
        string folder = files.Any(file => FileNames.Fold(file.Path) is PackageName or NavigationName or NcxName)
            ? "content/"
            : "";
        HashSet<string> paths = [.. files.Select(file => file.Path)];
        BookSection[] sections = [.. book.Sections.Where(section => paths.Contains(section.Path))];
        HashSet<string> pages = [.. sections.Select(section => section.Path)];
        BookNavigationItem[] navigation = [.. Keep(book.Navigation, pages)];
        string title = string.IsNullOrWhiteSpace(book.Metadata.Title) ? "Untitled" : book.Metadata.Title;
        if (navigation.Length == 0)
            navigation = [.. sections.Take(1).Select(section => new BookNavigationItem(title, section.Path, null, []))];
        string identifier =
            IdentifierOf(book.Metadata.Identifiers is [var first, ..] ? first : null) ?? $"urn:uuid:{Guid.NewGuid():D}";

        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true);
        Add("mimetype", "application/epub+zip"u8, CompressionLevel.NoCompression);
        AddXml(
            "META-INF/container.xml",
            new XElement(
                s_ocf + "container",
                new XAttribute("version", "1.0"),
                new XElement(
                    s_ocf + "rootfiles",
                    new XElement(
                        s_ocf + "rootfile",
                        new XAttribute("full-path", $"EPUB/{PackageName}"),
                        new XAttribute("media-type", "application/oebps-package+xml")
                    )
                )
            )
        );
        var manifest = new XElement(
            s_opf + "manifest",
            Item("nav", NavigationName, MediaTypes.Xhtml, "nav"),
            Item("ncx", NcxName, MediaTypes.Ncx, "")
        );
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        // What nothing leads to could not be reached where it is not in the reading order.
        HashSet<string> linked = [.. Flatten(navigation).Select(item => item.Path).OfType<string>()];
        foreach (BookResource file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] bytes = book.ReadResource(file.Path);
            string type = MediaTypes.Clean(file.MediaType);
            // Pictures with the end of another format in their names are not rare, in comics above all.
            if (MediaTypes.IsImage(type) && type != MediaTypes.Svg)
            {
                if (MediaTypes.ImageOf(bytes) is null && EpubPictures.Convert(bytes, cancellationToken) is { } converted)
                    bytes = converted;
                type = MediaTypes.ImageOf(bytes) ?? type;
            }

            string id = string.Create(CultureInfo.InvariantCulture, $"file-{ids.Count + 1}");
            ids.Add(file.Path, id);
            var properties = new SortedSet<string>(StringComparer.Ordinal);
            if (type == MediaTypes.Xhtml)
                AddProperties(file.Path, bytes, properties, linked, cancellationToken);
            if (file.Path == book.CoverPath && type.StartsWith("image/", StringComparison.Ordinal))
                properties.Add("cover-image");
            manifest.Add(Item(id, PathExt.Escape(folder + file.Path), type, string.Join(' ', properties)));
            bool isPacked = type is "image/jpeg" or "image/png" or "image/gif" or "image/webp" or "font/woff" or "font/woff2";
            Add($"EPUB/{folder}{file.Path}", bytes, isPacked ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
        }

        bool isAnyLinear = sections.Any(section => section.IsLinear);
        var spine = new XElement(
            s_opf + "spine",
            new XAttribute("toc", "ncx"),
            book.IsRightToLeft ? new XAttribute("page-progression-direction", "rtl") : null,
            sections
                .DistinctBy(section => section.Path)
                .Select(section => new XElement(
                    s_opf + "itemref",
                    new XAttribute("idref", ids[section.Path]),
                    section.IsLinear || !isAnyLinear || !linked.Contains(section.Path) ? null : new XAttribute("linear", "no"),
                    section.IsFixedLayout ? new XAttribute("properties", "rendition:layout-pre-paginated") : null
                ))
        );
        AddXml(
            $"EPUB/{PackageName}",
            new XElement(
                s_opf + "package",
                new XAttribute("version", "3.0"),
                new XAttribute("unique-identifier", "book-id"),
                WriteMetadata(book.Metadata, title, identifier),
                manifest,
                spine
            )
        );
        AddXml($"EPUB/{NavigationName}", WriteNavigation(navigation, title, folder), hasDoctype: true);
        AddXml($"EPUB/{NcxName}", WriteNcx(navigation, title, identifier, folder));

        void AddXml(string path, XElement root, bool hasDoctype = false) =>
            Add(
                path,
                Encoding.UTF8.GetBytes(
                    $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n{(hasDoctype ? "<!DOCTYPE html>\n" : "")}{root}\n"
                ),
                CompressionLevel.Optimal
            );

        void Add(string path, ReadOnlySpan<byte> bytes, CompressionLevel level)
        {
            using Stream entry = archive.CreateEntry(path, level).Open();
            entry.Write(bytes);
        }
    }

    private static XElement Item(string id, string href, string type, string properties) =>
        new(
            s_opf + "item",
            new XAttribute("id", id),
            new XAttribute("href", href),
            new XAttribute("media-type", type),
            properties.Length == 0 ? null : new XAttribute("properties", properties)
        );

    private static IEnumerable<BookNavigationItem> Flatten(IEnumerable<BookNavigationItem> items) =>
        items.SelectMany(item => Flatten(item.Children).Prepend(item));

    // What the manifest has to say of a document, and the files it leads to.
    private static void AddProperties(
        string path,
        byte[] bytes,
        SortedSet<string> properties,
        HashSet<string> linked,
        CancellationToken cancellationToken
    )
    {
        XElement? root = LooseXml.Read(FictionBookText.Decode(bytes), s_html, isHtml: true, out _, cancellationToken);
        foreach (XElement element in root?.DescendantsAndSelf() ?? [])
        {
            string name = element.Name.LocalName;
            if (name == "a" && element.Link() is { } target && BookUrl.Resolve(path, target) is { Kind: UrlKind.Local } url)
                linked.Add(url.Path);
            if (name is "svg")
                properties.Add("svg");
            else if (name is "math")
                properties.Add("mathml");
            else if (
                name is "form"
                || (
                    name is "script"
                    && MediaTypes.IsScript(MediaTypes.Clean((string?)element.Attribute("type") ?? "text/javascript"))
                )
            )
                properties.Add("scripted");
            if (
                name is "audio" or "video" or "source" or "track" or "img" or "iframe" or "link"
                && ((string?)element.Attribute("src") ?? (name == "link" ? (string?)element.Attribute("href") : null)) is { } link
                && BookUrl.Resolve("", link).Kind == UrlKind.Remote
            )
                properties.Add("remote-resources");
            if (element.Attributes().Any(one => one.Name.LocalName.StartsWith("on", StringComparison.Ordinal)))
                properties.Add("scripted");
        }
    }

    // The entries that lead to a document, and those that only have such ones in them.
    private static IEnumerable<BookNavigationItem> Keep(IEnumerable<BookNavigationItem> items, HashSet<string> pages)
    {
        foreach (BookNavigationItem item in items)
        {
            BookNavigationItem[] children = [.. Keep(item.Children, pages)];
            bool isThere = item.Path is not null && pages.Contains(item.Path);
            if (isThere || children.Length > 0)
            {
                string title = FictionBookNames.Collapse(LooseXml.Clean(item.Title));
                yield return new BookNavigationItem(
                    string.IsNullOrWhiteSpace(title) ? "…" : title,
                    isThere ? item.Path : null,
                    isThere ? item.Fragment : null,
                    children
                );
            }
        }
    }

    private static string? IdentifierOf(BookIdentifier? identifier)
    {
        if (identifier is null || LooseXml.Clean(identifier.Value).Trim() is not { Length: > 0 } value)
            return null;
        string digits = value.Replace("-", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);
        if (Guid.TryParse(value, out Guid id))
            return $"urn:uuid:{id:D}";
        return
            string.Equals(identifier.Scheme, "ISBN", StringComparison.OrdinalIgnoreCase) && digits.All(char.IsAsciiLetterOrDigit)
            ? $"urn:isbn:{digits}"
            : value;
    }

    private static XElement WriteMetadata(BookMetadata book, string title, string identifier)
    {
        var metadata = new XElement(s_opf + "metadata", new XAttribute(XNamespace.Xmlns + "dc", s_dc.NamespaceName));
        int ids = 0;
        Add("identifier", identifier)!.SetAttributeValue("id", "book-id");
        foreach (BookIdentifier other in book.Identifiers.Skip(1))
            Add("identifier", IdentifierOf(other));
        XElement? main = Add("title", title) ?? Add("title", "Untitled");
        if (Add("title", book.Subtitle) is { } second)
        {
            Refine(main!, "title-type", "main");
            Refine(second, "title-type", "subtitle");
        }

        string[] languages = [.. book.Languages.Where(Languages.IsValid).DefaultIfEmpty("und")];
        foreach (string language in languages)
            Add("language", language);
        foreach (BookContributor person in book.Contributors)
        {
            if (Add(person.Role == BookContributor.Author ? "creator" : "contributor", person.Name) is not { } element)
                continue;
            Refine(element, "role", person.Role, "marc:relators");
            Refine(element, "file-as", person.SortName);
        }

        foreach (string subject in book.Subjects)
            Add("subject", subject);
        Add("description", book.Description);
        Add("publisher", book.Publisher);
        Add("date", book.Published);
        Add("rights", book.Rights);
        if (book.Series is { } series && AddMeta("belongs-to-collection", series.Name) is { } collection)
        {
            Refine(collection, "collection-type", "series");
            Refine(collection, "group-position", series.Position?.ToString(CultureInfo.InvariantCulture));
        }

        AddMeta(
            "dcterms:modified",
            (book.Modified ?? DateTimeOffset.UtcNow).UtcDateTime.ToString(
                "yyyy-MM-dd'T'HH:mm:ss'Z'",
                CultureInfo.InvariantCulture
            )
        );
        return metadata;

        XElement? Add(string name, string? text) => AddText(new XElement(s_dc + name), text);

        XElement? AddMeta(string property, string? text) =>
            AddText(new XElement(s_opf + "meta", new XAttribute("property", property)), text);

        XElement? AddText(XElement element, string? text)
        {
            if (text is null || LooseXml.Clean(text).Trim() is not { Length: > 0 } clean)
                return null;
            element.Value = clean;
            metadata.Add(element);
            return element;
        }

        void Refine(XElement element, string property, string? text, string? scheme = null)
        {
            if (AddMeta(property, text) is not { } meta)
                return;
            if (element.Attribute("id") is null)
                element.SetAttributeValue("id", string.Create(CultureInfo.InvariantCulture, $"meta-{++ids}"));
            meta.SetAttributeValue("refines", $"#{element.Attribute("id")!.Value}");
            meta.SetAttributeValue("scheme", scheme);
        }
    }

    private static XElement WriteNavigation(BookNavigationItem[] items, string title, string folder)
    {
        XNamespace ops = LooseXml.Ops;
        return new XElement(
            s_html + "html",
            new XAttribute(XNamespace.Xmlns + "epub", ops.NamespaceName),
            new XElement(s_html + "head", new XElement(s_html + "title", LooseXml.Clean(title))),
            new XElement(s_html + "body", new XElement(s_html + "nav", new XAttribute(ops + "type", "toc"), List(items)))
        );

        XElement List(IReadOnlyList<BookNavigationItem> entries) =>
            new(
                s_html + "ol",
                entries.Select(entry => new XElement(
                    s_html + "li",
                    entry.Path is null
                        ? new XElement(s_html + "span", entry.Title)
                        : new XElement(s_html + "a", new XAttribute("href", Href(entry, folder)), entry.Title),
                    entry.Children.Count == 0 ? null : List(entry.Children)
                ))
            );
    }

    private static XElement WriteNcx(BookNavigationItem[] items, string title, string identifier, string folder)
    {
        int count = 0;
        int depth = 1;
        var map = new XElement(s_ncx + "navMap", items.Select(item => Point(item, 1)));
        return new XElement(
            s_ncx + "ncx",
            new XAttribute("version", "2005-1"),
            new XElement(
                s_ncx + "head",
                Meta("dtb:uid", identifier),
                Meta("dtb:depth", depth.ToString(CultureInfo.InvariantCulture))
            ),
            new XElement(s_ncx + "docTitle", new XElement(s_ncx + "text", LooseXml.Clean(title))),
            map
        );

        XElement Point(BookNavigationItem item, int level)
        {
            depth = Math.Max(depth, level);
            BookNavigationItem target = item;
            while (target.Path is null)
                target = target.Children[0];
            string id = string.Create(CultureInfo.InvariantCulture, $"point-{++count}");
            return new XElement(
                s_ncx + "navPoint",
                new XAttribute("id", id),
                new XElement(s_ncx + "navLabel", new XElement(s_ncx + "text", item.Title)),
                new XElement(s_ncx + "content", new XAttribute("src", Href(target, folder))),
                item.Children.Select(child => Point(child, level + 1)).ToArray()
            );
        }

        static XElement Meta(string name, string content) =>
            new(s_ncx + "meta", new XAttribute("name", name), new XAttribute("content", content));
    }

    private static string Href(BookNavigationItem item, string folder) =>
        PathExt.Escape(folder + item.Path) + (item.Fragment is { Length: > 0 } id ? $"#{Uri.EscapeDataString(id)}" : "");
}
