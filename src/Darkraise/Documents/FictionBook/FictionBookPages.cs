using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging;
using Darkraise.IO;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.FictionBook;

/// <summary>
/// Shows a FictionBook as XHTML documents. Each section of a body is a document of its own; one with sections in it that is
/// longer than <see cref="MaxPage"/> is divided again. The notes of a body are one document.
/// </summary>
internal sealed class FictionBookPages
{
    private const int MaxPage = 100_000;
    private const string StylePath = "style.css";

    private const string Style = """
        body { margin: 5%; text-align: justify; }
        h1, h2, h3, h4, h5, h6 { text-align: center; page-break-after: avoid; }
        p { margin: 0; text-indent: 1.5em; }
        p.subtitle, p.title { text-align: center; text-indent: 0; margin: 1em 0; font-weight: bold; }
        p.empty-line, p.image { text-indent: 0; }
        p.image { text-align: center; margin: 1em 0; }
        p.text-author, p.date { text-align: right; text-indent: 0; font-style: italic; }
        p.v { text-indent: 0; }
        img { max-width: 100%; }
        blockquote.epigraph { margin: 1em 0 1em 40%; }
        blockquote.cite, div.annotation { margin: 1em 2em; }
        div.poem { margin: 1em 3em; }
        div.stanza { margin: 1em 0; }
        table { margin: 1em auto; border-collapse: collapse; }
        td, th { border: 1px solid; padding: 0.2em 0.5em; }

        """;

    private readonly string? _language;
    private readonly string _title;
    private readonly List<Page> _pages = [];
    private readonly Dictionary<string, Page> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Binary> _pictures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Binary> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, string> _ids = [];
    private readonly Dictionary<string, (Page Page, string Id)> _targets = new(StringComparer.Ordinal);
    private readonly IdentifierSet _used = new(StringComparer.Ordinal);
    private readonly Dictionary<XElement, int> _lengths = [];
    private readonly HashSet<XElement> _notes = [];

    internal FictionBookPages(XElement root, BookMetadata metadata, CancellationToken cancellationToken)
    {
        (_title, _language) = (
            string.IsNullOrWhiteSpace(metadata.Title) ? "Untitled" : metadata.Title,
            metadata.Languages.FirstOrDefault(Languages.IsValid)
        );
        ReadPictures(root);
        XElement[] bodies = [.. root.Named("body")];
        Measure(bodies, cancellationToken);
        foreach (XElement body in bodies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (body != bodies[0] && (string?)body.Attribute("name") is { Length: > 0 })
                AddNotes(body);
            else
                AddBody(body, bodies);
        }

        if (_pages.Count == 0)
            AddPage(new XElement(Book + "section"), PageKind.Whole, 1, isLinear: true);
        CoverPath = (
            root.First("description").First("title-info").First("coverpage").First("image")
            ?? root.First("coverpage").First("image")
        )
            is { } cover
            ? PictureOf(cover)
            : null;
        Sections = [.. _pages.Select(page => new BookSection(page.Path, MediaTypes.Xhtml) { IsLinear = page.IsLinear })];
        Resources =
        [
            .. Sections.Select(section => new BookResource(section.Path, section.MediaType)),
            new BookResource(StylePath, MediaTypes.Css),
            .. _files.Values.Select(file => new BookResource(file.Path, file.Type)),
        ];
    }

    private enum PageKind
    {
        /// <summary>A section with all that is in it.</summary>
        Whole,

        /// <summary>What a section or a body has before its sections.</summary>
        Head,
        Notes,
    }

    internal IReadOnlyList<BookSection> Sections { get; }

    internal IReadOnlyList<BookResource> Resources { get; }

    internal List<BookNavigationItem> Navigation { get; } = [];

    internal string? CoverPath { get; }

    internal byte[] Read(string path)
    {
        if (_byPath.TryGetValue(path, out Page? page))
            return Encoding.UTF8.GetBytes(Write(page));
        if (path == StylePath)
            return Encoding.UTF8.GetBytes(Style);
        return _files.TryGetValue(path, out Binary? file)
            ? DecodeData(file.Data)
            : throw new MalformedFileException($"The book has no file '{path}'.");
    }

    /// <summary>The bytes of a picture, as far as they can be read.</summary>
    internal static byte[] DecodeData(XElement data)
    {
        string text = data.Value;
        byte[] bytes = new byte[(text.Length / 4 * 3) + 3];
        if (LenientBase64.TryDecode(text, bytes, out int count))
            return bytes[..count];
        return DecodeLetters(text.Where(IsBase64));
    }

    private static byte[] DecodeLetters(IEnumerable<char> letters)
    {
        string text = string.Concat(letters);
        // One letter alone holds no byte.
        if (text.Length % 4 == 1)
            text = text[..^1];
        byte[] bytes = new byte[(text.Length / 4 * 3) + 3];
        LenientBase64.TryDecode(text.PadRight((text.Length + 3) / 4 * 4, '='), bytes, out int count);
        return bytes[..count];
    }

    private static bool IsBase64(char letter) => char.IsAsciiLetterOrDigit(letter) || letter is '+' or '/';

    private static string TypeOf(XElement data)
    {
        // The first bytes are more to be trusted than what a file says.
        IEnumerable<char> letters = data.DescendantNodes().OfType<XText>().SelectMany(text => text.Value).Take(200);
        byte[] bytes = DecodeLetters(letters.Where(IsBase64).Take(24));
        if (MediaTypes.ImageOf(bytes) is { } type)
            return type;
        string told = MediaTypes.Clean((string?)data.Attribute("content-type"));
        // It says to be of a kind whose first bytes are not there, or nothing that could be a type.
        return MediaTypes.ExtensionsOf(told).Length > 0 || told == "image/jpg" || !IsType(told)
            ? "application/octet-stream"
            : told;
    }

    private static bool IsType(string type) =>
        type.Split('/') is [{ Length: > 0 } kind, { Length: > 0 } name]
        && (kind + name).All(letter => char.IsAsciiLetterOrDigit(letter) || letter is '-' or '+' or '.');

    private void ReadPictures(XElement root)
    {
        var used = new IdentifierSet(StringComparer.OrdinalIgnoreCase);
        foreach (XElement data in root.Named("binary"))
        {
            if ((string?)data.Attribute("id") is not { Length: > 0 } id || _pictures.ContainsKey(id))
                continue;
            string type = TypeOf(data);
            string name = Identify(id, "picture", used),
                extension = MediaTypes.ExtensionsOf(type) is [var first, ..] ? first : "";
            if (extension.Length > 0 && !MediaTypes.ExtensionsOf(type).Contains(FileNames.ExtensionOf(name)))
                name = $"{name}.{extension}";
            string path = $"images/{name}";
            var file = new Binary(path, type, data);
            if (_files.TryAdd(path, file))
                _pictures.Add(id, file);
        }
    }

    private string? PictureOf(XElement image) =>
        image.Link() is { } link
        && _pictures.TryGetValue(link.TrimStart('#'), out Binary? picture)
        && picture.Type.StartsWith("image/", StringComparison.Ordinal)
            ? picture.Path
            : null;

    // The length of the text of each section, with the sections in it.
    private void Measure(XElement[] bodies, CancellationToken cancellationToken)
    {
        foreach (XText text in bodies.DescendantNodes().OfType<XText>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (XElement? one = text.Parent; one is not null; one = one.Parent)
            {
                if (one.Name.LocalName == "section")
                    _lengths[one] = _lengths.GetValueOrDefault(one) + text.Value.Length;
            }
        }
    }

    private void AddBody(XElement body, XElement[] bodies)
    {
        if (body.Elements().Any(one => one.Name.LocalName != "section"))
        {
            Page head = AddPage(body, PageKind.Head, 1, isLinear: true);
            if (body != bodies[0] && TitleOf(body) is { } title)
                Navigation.Add(new BookNavigationItem(title, head.Path, null, []));
        }

        foreach (XElement section in body.Named("section"))
            Navigation.AddRange(AddSection(section, 1));
    }

    private List<BookNavigationItem> AddSection(XElement section, int level)
    {
        bool isDivided = _lengths.GetValueOrDefault(section) > MaxPage && section.Named("section").Any();
        if (!isDivided)
            return List(section, AddPage(section, PageKind.Whole, level, isLinear: true), isStart: true);
        Page? head = section.Elements().Any(one => one.Name.LocalName != "section")
            ? AddPage(section, PageKind.Head, level, isLinear: true)
            : null;
        var children = new List<BookNavigationItem>();
        foreach (XElement child in section.Named("section"))
            children.AddRange(AddSection(child, level + 1));
        return head is not null && TitleOf(section) is { } title
            ? [new BookNavigationItem(title, head.Path, null, children)]
            : children;
    }

    private void AddNotes(XElement body)
    {
        foreach (XElement section in body.Descendants().Where(one => one.Name.LocalName == "section"))
        {
            if (!section.Named("section").Any())
                _notes.Add(section);
        }

        Page page = AddPage(body, PageKind.Notes, 1, isLinear: false);
        if (TitleOf(body) is { } title)
            Navigation.Add(new BookNavigationItem(title, page.Path, null, []));
    }

    private Page AddPage(XElement source, PageKind kind, int level, bool isLinear)
    {
        var page = new Page(
            string.Create(CultureInfo.InvariantCulture, $"text/{_pages.Count + 1:D4}.xhtml"),
            source,
            kind,
            level,
            isLinear
        );
        _pages.Add(page);
        _byPath.Add(page.Path, page);
        IEnumerable<XElement> parts =
            kind == PageKind.Head
                ? source.Elements().Where(one => one.Name.LocalName != "section").DescendantsAndSelf().Prepend(source)
                : source.DescendantsAndSelf();
        foreach (XElement part in parts)
        {
            if ((string?)part.Attribute("id") is { Length: > 0 } id)
            {
                _ids[part] = Identify(id, "id", _used);
                _targets.TryAdd(id, (page, _ids[part]));
                page.Ids.Add(_ids[part]);
            }
        }

        return page;
    }

    // The entries of a section that is shown whole, and of those in it.
    private List<BookNavigationItem> List(XElement section, Page page, bool isStart)
    {
        string? title = TitleOf(section);
        if (title is not null && !isStart && !_ids.ContainsKey(section))
            _ids[section] = Identify(null, "section", _used);
        var children = new List<BookNavigationItem>();
        foreach (XElement child in section.Named("section"))
            children.AddRange(List(child, page, isStart: false));
        return title is null ? children : [new BookNavigationItem(title, page.Path, isStart ? null : _ids[section], children)];
    }

    private static string? TitleOf(XElement section)
    {
        if (section.First("title") is not { } title)
            return null;
        IEnumerable<string> lines = title
            .Named("p")
            .Select(line =>
                Collapse(
                    string.Concat(
                        line.DescendantNodes().OfType<XText>().Where(text => !IsInNote(text)).Select(text => text.Value)
                    )
                )
            );
        string all = string.Join(' ', lines.Where(line => line.Length > 0));
        return string.IsNullOrWhiteSpace(all) ? null : all;
    }

    private static bool IsInNote(XText text) =>
        text.Ancestors().TakeWhile(one => one.Name.LocalName != "title").Any(one => one.Name.LocalName == "a" && IsNote(one));

    private static bool IsNote(XElement link) => (string?)link.Attribute("type") == "note";

    private string Write(Page page)
    {
        var body = new XElement(Html + "body");
        var writer = new PageWriter(this, page);
        if (page.Kind == PageKind.Whole)
        {
            body.Add(writer.Section(page.Source, page.Level));
        }
        else
        {
            string name = page.Source.Name.LocalName == "body" ? "body" : "section";
            XElement holder =
                name == "body" ? new XElement(Html + "div", new XAttribute("class", "body")) : new XElement(Html + "section");
            writer.Mark(holder, page.Source);
            writer.AddBlocks(
                holder,
                page.Kind == PageKind.Head
                    ? page.Source.Elements().Where(one => one.Name.LocalName != "section")
                    : page.Source.Elements(),
                page.Level
            );
            body.Add(holder);
        }

        // A link still finds the document when what it points to has no place in it.
        HashSet<string> shown = [.. body.Descendants().Attributes("id").Select(id => id.Value)];
        body.Elements()
            .First()
            .AddFirst(
                page.Ids.Where(id => !shown.Contains(id)).Select(id => new XElement(Html + "span", new XAttribute("id", id)))
            );

        var root = new XElement(
            Html + "html",
            new XAttribute(XNamespace.Xmlns + "epub", LooseXml.Ops.NamespaceName),
            _language is null ? null : new XAttribute("lang", _language),
            _language is null ? null : new XAttribute(XNamespace.Xml + "lang", _language),
            Languages.IsRightToLeft(_language) ? new XAttribute("dir", "rtl") : null,
            new XElement(
                Html + "head",
                new XElement(Html + "title", TitleOf(page.Source) ?? _title),
                new XElement(
                    Html + "link",
                    new XAttribute("rel", "stylesheet"),
                    new XAttribute("type", MediaTypes.Css),
                    new XAttribute("href", $"../{StylePath}")
                )
            ),
            body
        );
        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE html>\n{root.ToString(SaveOptions.DisableFormatting)}\n";
    }

    private sealed record Binary(string Path, string Type, XElement Data);

    private sealed record Page(string Path, XElement Source, PageKind Kind, int Level, bool IsLinear)
    {
        public List<string> Ids { get; } = [];
    }

    private sealed class PageWriter(FictionBookPages book, Page page)
    {
        // Whether what stands around an element may run from right to left.
        private bool _mayTurn = Languages.IsRightToLeft(book._language);

        internal XElement Section(XElement source, int level)
        {
            bool isNote = book._notes.Contains(source);
            var section = new XElement(
                Html + (isNote ? "aside" : "section"),
                isNote ? new XAttribute(LooseXml.Ops + "type", "footnote") : null
            );
            Mark(section, source);
            AddBlocks(section, source.Elements(), level);
            return section;
        }

        /// <summary>Gives an element the identifier and the language that a part of the book has.</summary>
        internal void Mark(XElement element, XElement source)
        {
            if (book._ids.TryGetValue(source, out string? id))
                element.SetAttributeValue("id", id);
            if ((string?)source.Attribute(XNamespace.Xml + "lang") is { Length: > 0 } language && Languages.IsValid(language))
            {
                element.SetAttributeValue("lang", language);
                element.SetAttributeValue(XNamespace.Xml + "lang", language);
                bool isRightToLeft = Languages.IsRightToLeft(language);
                _mayTurn |= isRightToLeft;
                if (_mayTurn)
                    element.SetAttributeValue("dir", isRightToLeft ? "rtl" : "ltr");
            }
        }

        internal void AddBlocks(XElement target, IEnumerable<XElement> blocks, int level)
        {
            foreach (XElement block in blocks)
            {
                string name = block.Name.LocalName;
                switch (name)
                {
                    case "section":
                        target.Add(Section(block, level + 1));
                        break;
                    case "title":
                        AddTitle(target, block, level);
                        break;
                    case "epigraph" or "cite":
                        AddHolder(target, block, "blockquote", level);
                        break;
                    case "annotation" or "poem" or "stanza":
                        AddHolder(target, block, "div", level);
                        break;
                    case "empty-line":
                        target.Add(Paragraph(name, "\u00A0"));
                        break;
                    case "image":
                        if (Image(block) is { } image)
                            target.Add(Paragraph(name, image));
                        break;
                    case "table":
                        AddTable(target, block);
                        break;
                    case "p":
                        AddLine(target, block, null);
                        break;
                    default:
                        AddLine(target, block, name is "subtitle" or "v" or "text-author" or "date" ? name : null);
                        break;
                }
            }
        }

        private static XElement Paragraph(string kind, object content) => new(Html + "p", new XAttribute("class", kind), content);

        private void AddTitle(XElement target, XElement title, int level)
        {
            string parent = title.Parent!.Name.LocalName;
            bool isHeading = parent is "body" or "section" && !book._notes.Contains(title.Parent);
            XElement heading = isHeading
                ? new XElement(Html + $"h{Math.Min(level, 6)}")
                : new XElement(Html + "p", new XAttribute("class", "title"));
            Mark(heading, title);
            foreach (XElement line in title.Named("p"))
            {
                if (heading.Nodes().Any())
                    heading.Add(new XElement(Html + "br"));
                XElement holder = heading;
                if (book._ids.ContainsKey(line))
                {
                    heading.Add(holder = new XElement(Html + "span"));
                    Mark(holder, line);
                }

                AddInline(holder, line, isInLink: false);
            }

            if (heading.Nodes().Any())
                target.Add(heading);
        }

        private void AddHolder(XElement target, XElement source, string name, int level)
        {
            var holder = new XElement(Html + name, new XAttribute("class", source.Name.LocalName));
            Mark(holder, source);
            AddBlocks(holder, source.Elements(), level);
            target.Add(holder);
        }

        private void AddLine(XElement target, XElement source, string? kind)
        {
            var line = new XElement(Html + "p", kind is null ? null : new XAttribute("class", kind));
            Mark(line, source);
            AddInline(line, source, isInLink: false);
            target.Add(line);
        }

        private void AddTable(XElement target, XElement source)
        {
            var table = new XElement(Html + "table");
            Mark(table, source);
            foreach (XElement row in source.Named("tr"))
            {
                var line = new XElement(Html + "tr");
                AddAlignment(line, row);
                foreach (XElement cell in row.Elements().Where(one => one.Name.LocalName is "td" or "th"))
                {
                    var one = new XElement(Html + cell.Name.LocalName);
                    Mark(one, cell);
                    foreach (string span in (ReadOnlySpan<string>)["colspan", "rowspan"])
                    {
                        if (
                            int.TryParse(
                                (string?)cell.Attribute(span),
                                NumberStyles.None,
                                CultureInfo.InvariantCulture,
                                out int count
                            ) && count is > 1 and <= 1000
                        )
                            one.SetAttributeValue(span, count.ToString(CultureInfo.InvariantCulture));
                    }

                    AddAlignment(one, cell);
                    AddInline(one, cell, isInLink: false);
                    line.Add(one);
                }

                if (line.HasElements)
                    table.Add(line);
            }

            if (table.HasElements)
                target.Add(table);
        }

        private static void AddAlignment(XElement target, XElement source)
        {
            string? across = (string?)source.Attribute("align"),
                down = (string?)source.Attribute("valign");
            string style =
                (across is "left" or "right" or "center" ? $"text-align: {across};" : "")
                + (down is "top" or "middle" or "bottom" ? $"vertical-align: {down};" : "");
            if (style.Length > 0)
                target.SetAttributeValue("style", style);
        }

        private void AddInline(XElement target, XElement source, bool isInLink)
        {
            foreach (XNode node in source.Nodes())
            {
                if (node is XText text)
                {
                    target.Add(new XText(text.Value));
                    continue;
                }

                if (node is not XElement element)
                    continue;
                string name = element.Name.LocalName;
                if (name == "image")
                {
                    target.Add(Image(element));
                    continue;
                }

                string? known = Inline.FirstOrDefault(one => one.Book == name).Html;
                XElement part =
                    known is not null ? new XElement(Html + known)
                    : name == "a" && !isInLink ? Anchor(element)
                    : new XElement(Html + "span");
                if (name == "style" && (string?)element.Attribute("name") is { Length: > 0 } kind)
                    part.SetAttributeValue("class", kind);
                Mark(part, element);
                AddInline(part, element, isInLink || name == "a");
                target.Add(part);
            }
        }

        private XElement Anchor(XElement source)
        {
            string? link = source.Link();
            string? href = null;
            if (link is ['#', ..])
            {
                if (book._targets.TryGetValue(link[1..], out (Page Page, string Id) target))
                    href = (target.Page == page ? "" : target.Page.Path["text/".Length..]) + "#" + target.Id;
            }
            else if (
                link is not null
                && Uri.TryCreate(link, UriKind.Absolute, out Uri? address)
                && address.Scheme is "http" or "https" or "mailto"
                && BookUrl.Resolve(page.Path, address.AbsoluteUri).Kind != UrlKind.Invalid
            )
            {
                href = address.AbsoluteUri;
            }

            return href is null
                ? new XElement(Html + "span")
                : new XElement(
                    Html + "a",
                    new XAttribute("href", href),
                    IsNote(source) ? new XAttribute(LooseXml.Ops + "type", "noteref") : null
                );
        }

        private XElement? Image(XElement source)
        {
            if (book.PictureOf(source) is not { } path)
                return null;
            var image = new XElement(
                Html + "img",
                new XAttribute("src", $"../{Uri.EscapeDataString(path).Replace("%2F", "/", StringComparison.Ordinal)}"),
                new XAttribute("alt", (string?)source.Attribute("alt") ?? "")
            );
            if ((string?)source.Attribute("title") is { Length: > 0 } title)
                image.SetAttributeValue("title", title);
            Mark(image, source);
            return image;
        }
    }
}
