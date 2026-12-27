using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging;
using static Darkraise.Documents.FictionBook.FictionBookNames;

namespace Darkraise.Documents.FictionBook;

/// <summary>
/// Makes a FictionBook of the XHTML documents of another book. Documents, <c>section</c> elements and headings become sections
/// in each other, as the table of contents has them; notes that a link names as such become the body of notes.
/// </summary>
internal sealed partial class FictionBookBuilder(IBook book, CancellationToken cancellation)
{
    private const int MaxLevel = 32;

    private static readonly Dictionary<string, string> s_inline = new(StringComparer.Ordinal)
    {
        ["strong"] = "strong",
        ["b"] = "strong",
        ["em"] = "emphasis",
        ["i"] = "emphasis",
        ["cite"] = "emphasis",
        ["dfn"] = "emphasis",
        ["var"] = "emphasis",
        ["s"] = "strikethrough",
        ["strike"] = "strikethrough",
        ["del"] = "strikethrough",
        ["sub"] = "sub",
        ["sup"] = "sup",
        ["code"] = "code",
        ["kbd"] = "code",
        ["samp"] = "code",
        ["tt"] = "code",
    };

    private static readonly HashSet<string> s_left =
    [
        .. "head script style template audio video canvas rp noscript object iframe".Split(' '),
    ];

    // What stands on lines of its own.
    private static readonly HashSet<string> s_blocks =
    [
        .. (
            "address article aside blockquote body center dd details div dl dt fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 "
            + "header hgroup hr html li main menu nav ol p pre section summary table tbody td tfoot th thead tr ul caption"
        ).Split(' '),
    ];

    private readonly List<Part> _parts = [];
    private readonly List<XElement> _notes = [];
    private readonly HashSet<XElement> _noteSet = [];
    private readonly Dictionary<XElement, List<string>> _noteHolders = [];
    private readonly Dictionary<XElement, XElement> _moved = [];
    private readonly Dictionary<string, object> _targets = new(StringComparer.Ordinal);
    private readonly List<(XElement Link, string Key)> _links = [];
    private readonly HashSet<string> _noteKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _noteSources = new(StringComparer.Ordinal);
    private readonly IdentifierSet _used = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _pictures = new(StringComparer.Ordinal);
    private readonly List<XElement> _binaries = [];
    private readonly Dictionary<object, string> _ids = new(ReferenceEqualityComparer.Instance);

    // Identifiers that wait for the next thing that can have one.
    private List<string> _waiting = [];
    private string _path = "";
    private string? _notesTitle;
    private Dictionary<string, BookResource>? _files;

    private CancellationToken Cancellation => cancellation;

    /// <summary>The lines of a piece of XHTML, without markup.</summary>
    internal static IEnumerable<string> ReadLines(XElement root)
    {
        var line = new StringBuilder();
        foreach (XNode node in root.DescendantNodes())
        {
            if (node is XText text)
            {
                line.Append(text.Value);
            }
            else if (node is XElement element && (element.Name.LocalName == "br" || s_blocks.Contains(element.Name.LocalName)))
            {
                yield return line.ToString();
                line.Clear();
            }
        }

        yield return line.ToString();
    }

    internal XElement Build()
    {
        var documents = new List<(BookSection Section, XElement Body)>();
        foreach (BookSection section in book.Sections.DistinctBy(section => section.Path))
        {
            if (ReadBody(section) is { } body)
                documents.Add((section, body));
        }

        foreach ((BookSection section, XElement body) in documents)
            FindNotes(FileNames.Normalize(section.Path), body);
        foreach ((BookSection section, XElement body) in documents)
            FindNoteHolders(FileNames.Normalize(section.Path), body);
        var levels = new Dictionary<string, (int Level, string Title)>(StringComparer.Ordinal);
        AddLevels(levels, book.Navigation, 1);
        foreach ((BookSection section, XElement body) in documents)
        {
            cancellation.ThrowIfCancellationRequested();
            AddDocument(section, body, levels);
        }

        XElement[] sections = [.. _parts.SelectMany(Write)];
        ResolveLinks();
        string? cover = book.CoverPath is { } path ? PictureOf(path) : null;
        if (sections.Length == 0)
            sections = [new XElement(Book + "section", new XElement(Book + "empty-line"))];
        var empty = new BookMetadata();
        return new XElement(
            Book + "FictionBook",
            FictionBookMetadata.Write(null, book.Metadata, empty, cover),
            new XElement(Book + "body", sections),
            _notes.Count == 0
                ? null
                : new XElement(
                    Book + "body",
                    new XAttribute("name", "notes"),
                    _notesTitle is null ? null : new XElement(Book + "title", new XElement(Book + "p", _notesTitle)),
                    _notes
                ),
            _binaries
        );
    }

    private XElement? ReadBody(BookSection section)
    {
        string type = MediaTypes.Clean(section.MediaType);
        if (type.StartsWith("image/", StringComparison.Ordinal))
            return new XElement(
                Html + "body",
                new XElement(Html + "img", new XAttribute("src", $"/{Epub.PathExt.Escape(section.Path)}"))
            );
        XElement? root = LooseXml.Read(
            FictionBookText.Decode(book.ReadResource(section.Path)),
            Html,
            isHtml: true,
            out _,
            cancellation
        );
        return root?.Name.LocalName == "body" ? root : root.First("body") ?? root;
    }

    private static void AddLevels(Dictionary<string, (int, string)> levels, IEnumerable<BookNavigationItem> items, int level)
    {
        foreach (BookNavigationItem item in items)
        {
            if (item.Path is { } path)
                levels.TryAdd(FileNames.Normalize(path), (Math.Min(level, MaxLevel), item.Title));
            AddLevels(levels, item.Children, level + 1);
        }
    }

    // What the links to notes lead to, which often are written far from them.
    private void FindNotes(string path, XElement body)
    {
        foreach (XElement link in body.Descendants().Where(one => one.Name.LocalName == "a"))
        {
            if (
                !HasKind(link, "noteref")
                || KeyOf(path, link.Link()) is not { } key
                || !key.Contains('#', StringComparison.Ordinal)
            )
                continue;
            _noteKeys.Add(key);
            // A note leads back to its link, to what is in it or to what is around it.
            IEnumerable<XElement> around = link.Ancestors().TakeWhile(one => !s_blocks.Contains(one.Name.LocalName));
            foreach (XElement one in link.DescendantsAndSelf().Concat(around))
            {
                if ((string?)one.Attribute("id") is { } id)
                    _noteSources.Add($"{path}#{id}");
            }
        }
    }

    // The paragraph or the entry a note is, where the identifier is on a mark in it.
    private void FindNoteHolders(string path, XElement body)
    {
        if (_noteKeys.Count == 0)
            return;
        foreach (XElement element in body.Descendants())
        {
            if ((string?)element.Attribute("id") is not { } id || !_noteKeys.Contains($"{path}#{id}"))
                continue;
            XElement? holder = element;
            while (holder is not null && !s_blocks.Contains(holder.Name.LocalName))
                holder = holder.Parent;
            if (
                holder?.Name.LocalName is "p" or "li" or "div" or "aside" or "dd" or "section" or "blockquote"
                && !holder.Descendants().Any(one => one.Name.LocalName == "a" && HasKind(one, "noteref"))
            )
            {
                if (!_noteHolders.TryGetValue(holder, out List<string>? keys))
                    _noteHolders.Add(holder, keys = []);
                keys.Add($"{path}#{id}");
            }
        }
    }

    private static bool HasKind(XElement element, string kind)
    {
        string[] kinds = ((string?)element.Attribute(LooseXml.Ops + "type") ?? "").Split(' ');
        return kinds.Contains(kind) || (string?)element.Attribute("role") == $"doc-{kind}";
    }

    private static string? KeyOf(string path, string? link)
    {
        if (link is null)
            return null;
        BookUrl url = BookUrl.Resolve(path, link);
        return url.Kind != UrlKind.Local ? null
            : url.Fragment is { Length: > 0 } id ? $"{url.Path}#{id}"
            : url.Path;
    }

    private void AddDocument(BookSection section, XElement body, Dictionary<string, (int Level, string Title)> levels)
    {
        _path = FileNames.Normalize(section.Path);
        bool isListed = levels.TryGetValue(_path, out (int Level, string Title) place);
        bool isContinued =
            !isListed
            && _parts.Count > 0
            && !body.Descendants().Any(one => HeadingOf(one) > 0 || one.Name.LocalName == "section");
        List<Part> siblings = _parts;
        Part? part = null;
        if (isContinued)
        {
            for (part = _parts[^1]; part.Children.Count > 0; )
                part = part.Children[^1];
        }
        else
        {
            Part? parent = null;
            for (int level = 1; isListed && level < place.Level && siblings.Count > 0; level++)
                (parent, siblings) = (siblings[^1], siblings[^1].Children);
            siblings.Add(part = new Part(parent));
        }

        _targets[_path] = part;
        int notes = _notes.Count;
        var writer = new Writer(this, part, siblings);
        writer.AddAll(body);
        writer.End();
        foreach (string id in _waiting)
            _targets.TryAdd(id, part);
        _waiting.Clear();
        if (writer.Root != part || isContinued)
            return;
        if (notes < _notes.Count && !part.HasContent)
        {
            _notesTitle ??= part.Title.Count == 0 ? null : Collapse(string.Join(' ', part.Title.Select(line => line.Value)));
            part.Title.Clear();
        }
        else if (isListed && part.Title.Count == 0 && part.Blocks.Count > 0)
        {
            part.Title.Add(new XElement(Book + "p", LooseXml.Clean(place.Title)));
        }
    }

    private static int HeadingOf(XElement element) =>
        element.Name.LocalName is ['h', >= '1' and <= '6' and var digit] ? digit - '0' : 0;

    // A section that is only around others gives way to them.
    private XElement[] Write(Part part)
    {
        XElement[] children = [.. part.Children.SelectMany(Write)];
        if (part.Title.Count == 0 && part.Blocks.Count == 0)
        {
            part.Written = children.FirstOrDefault();
            return children;
        }

        var section = new XElement(Book + "section");
        part.Written = section;
        if (part.Title.Count > 0)
            section.Add(new XElement(Book + "title", part.Title));
        int start = 0;
        while (start < part.Blocks.Count && part.Blocks[start].Name.LocalName == "epigraph")
            section.Add(part.Blocks[start++]);
        List<XElement> blocks = part.Blocks[start..];
        foreach (XElement epigraph in blocks.Where(block => block.Name.LocalName == "epigraph"))
            ToCite(epigraph);
        // A picture may be the first, but not the only thing of a section.
        if (blocks is [{ Name.LocalName: "image" }, ..] && (blocks.Count == 1 || blocks[1].Name.LocalName == "image"))
        {
            XElement picture = blocks[0];
            // One in a line has no title and no identifier.
            picture.SetAttributeValue("title", null);
            blocks[0] = _moved[picture] = new XElement(Book + "p", picture);
        }

        if (children.Length == 0)
            section.Add(blocks.Count == 0 ? [new XElement(Book + "empty-line")] : blocks);
        else if (blocks.Count > 0)
            section.Add(new XElement(Book + "section", blocks));
        section.Add(children);
        return [section];
    }

    private static void ToCite(XElement epigraph)
    {
        epigraph.Name = Book + "cite";
        XElement[] blocks = [.. epigraph.Elements()];
        epigraph.RemoveNodes();
        foreach (XElement block in blocks)
        {
            if (block.Name.LocalName != "cite")
            {
                epigraph.Add(block);
                continue;
            }

            XElement[] inner = [.. block.Elements()];
            block.RemoveNodes();
            foreach (XElement one in inner)
            {
                if (one.Name.LocalName == "text-author")
                    one.Name = Book + "p";
                epigraph.Add(one);
            }
        }
    }

    private void ResolveLinks()
    {
        foreach ((XElement link, string key) in _links)
        {
            if (link.Parent is null)
                continue;
            object? target =
                _targets.GetValueOrDefault(key)
                ?? (
                    key.IndexOf('#', StringComparison.Ordinal) is > 0 and var hash
                        ? _targets.GetValueOrDefault(key[..hash])
                        : null
                );
            XElement? holder = target is Part part ? part.Written : target as XElement;
            if (holder is not null && _moved.TryGetValue(holder, out XElement? around))
                holder = around;
            if (holder?.Document is null && holder?.Parent is null && holder is not { Name.LocalName: "section" })
            {
                XNode[] nodes = [.. link.Nodes()];
                link.RemoveNodes();
                link.AddBeforeSelf(nodes);
                link.Remove();
                continue;
            }

            if (!_ids.TryGetValue(holder, out string? id))
            {
                string wish = key[(key.IndexOf('#', StringComparison.Ordinal) + 1)..];
                id = Identify(wish.Contains('/', StringComparison.Ordinal) ? null : wish, "id", _used);
                _ids.Add(holder, id);
                holder.SetAttributeValue("id", id);
            }

            link.SetAttributeValue(LooseXml.XLink + "href", $"#{id}");
            if (_noteSet.Contains(holder))
                link.SetAttributeValue("type", "note");
        }
    }

    private string? PictureOf(string path)
    {
        if (_pictures.TryGetValue(path, out string? known))
            return known;
        string? id = null;
        _files ??= book
            .Resources.DistinctBy(one => FileNames.Normalize(one.Path))
            .ToDictionary(one => FileNames.Normalize(one.Path));
        if (
            _files.TryGetValue(FileNames.Normalize(path), out BookResource? file)
            && MediaTypes.Clean(file.MediaType) is ['i', 'm', 'a', 'g', 'e', '/', ..] and var type
        )
        {
            try
            {
                byte[] bytes = book.ReadResource(file.Path);
                id = Identify(path[(path.LastIndexOf('/') + 1)..], "picture", _used);
                _binaries.Add(FictionBookFile.WritePicture(id, type, bytes));
            }
            catch (FileFormatException)
            {
                // The text of the picture stands for it.
            }
        }

        return _pictures[path] = id;
    }

    private static string Fold(string text) => WhiteSpacePattern().Replace(text, " ");

    [GeneratedRegex(@"[ \t\r\n]+")]
    private static partial Regex WhiteSpacePattern();

    /// <summary>A section that is being made.</summary>
    private sealed class Part(Part? parent = null)
    {
        private readonly int _level = parent is null ? 1 : parent._level + 1;

        internal List<XElement> Title { get; } = [];

        internal List<XElement> Blocks { get; } = [];

        internal List<Part> Children { get; } = [];

        internal XElement? Written { get; set; }

        internal bool HasContent => Blocks.Count > 0 || Children.Count > 0;

        /// <summary>Whether it holds what follows other sections, and has no title.</summary>
        internal bool IsRest { get; private init; }

        internal Part CreateSibling() => new(parent);

        /// <summary>Begins a section in this one, or beside it where it lies too deep.</summary>
        internal Part AddChild(bool isRest = false)
        {
            Part holder = _level < MaxLevel || parent is null ? this : parent;
            var child = new Part(holder) { IsRest = isRest };
            holder.Children.Add(child);
            return child;
        }
    }

    /// <summary>Puts what XHTML has into a section, or into a quotation or a note, which have no sections.</summary>
    private sealed class Writer(FictionBookBuilder owner, Part root, List<Part>? siblings = null, bool isFlat = false)
    {
        // The headings that are open, with the sections they began.
        private readonly Stack<(int Heading, Part Part)> _open = new();
        private int _rootHeading;

        // The line that is being written, and the marks that are open in it.
        private XElement? _line;
        private XElement? _inner;
        private bool _isInLink;

        // Whether the line has only the sign of an entry of a list.
        private bool _isBare;
        private bool _hasEmpty;

        /// <summary>The section that the headings of the whole document are in.</summary>
        internal Part Root { get; private set; } = root;

        internal void AddAll(XElement parent)
        {
            foreach (XNode node in parent.Nodes())
            {
                owner.Cancellation.ThrowIfCancellationRequested();
                Add(node);
            }
        }

        /// <summary>Ends the line that is being written.</summary>
        internal void End()
        {
            if (_line is not { } line)
                return;
            (_line, _inner, _isBare) = (null, null, false);
            if (_hasEmpty)
                Prune(line);
            _hasEmpty = false;
            Trim(line, isStart: true);
            Trim(line, isStart: false);
            if (!line.Nodes().Any())
                return;
            bool isPicture = line.Nodes().Count() == 1 && line.Elements().FirstOrDefault()?.Name.LocalName == "image";
            if (isPicture && !isFlat && line.Name.LocalName == "p")
            {
                XElement picture = line.Elements().Single();
                picture.Remove();
                AddBlock(picture);
            }
            else
            {
                AddBlock(line);
            }
        }

        private Part Current => _open.TryPeek(out (int, Part Part) top) ? top.Part : Root;

        private void Add(XNode node)
        {
            if (node is XText text)
            {
                string value = Fold(text.Value);
                if (value == " " && (_line is null || _isBare))
                    return;
                _isBare = false;
                (_inner ?? Start()).Add(new XText(value));
                return;
            }

            if (node is not XElement element || s_left.Contains(element.Name.LocalName))
                return;
            string name = element.Name.LocalName;
            if (AddNote(element))
                return;
            if ((string?)element.Attribute("id") is { } id)
            {
                string key = $"{owner._path}#{id}";
                if (_line is not null && !s_blocks.Contains(name))
                    owner._targets.TryAdd(key, _line);
                else
                    owner._waiting.Add(key);
            }

            if (s_blocks.Contains(name))
                AddBlockOf(element, name);
            else
                AddInline(element, name);
        }

        private static bool IsNote(XElement element) =>
            element.Name.LocalName is "aside" or "li" or "div" or "section"
            && (HasKind(element, "footnote") || HasKind(element, "endnote"));

        // Takes a note out of the text.
        private bool AddNote(XElement element)
        {
            if (isFlat || (!owner._noteHolders.TryGetValue(element, out List<string>? keys) && !IsNote(element)))
                return false;
            End();
            List<string> outer = owner._waiting;
            owner._waiting = [];
            if ((string?)element.Attribute("id") is { } id)
                owner._waiting.Add($"{owner._path}#{id}");
            owner._waiting.AddRange(keys ?? []);
            var note = new XElement(Book + "section");
            foreach (string key in owner._waiting)
                owner._targets.TryAdd(key, note);
            owner._waiting.Clear();
            List<XElement> blocks = ReadFlat(element);
            owner._waiting = outer;
            foreach (XElement block in blocks)
            {
                if (block.Name.LocalName == "epigraph")
                    ToCite(block);
                else if (block.Name.LocalName == "text-author")
                    block.Name = Book + "p";
            }

            if (blocks is [{ Name.LocalName: "subtitle" } first, ..] && IsTitle(element))
            {
                blocks.RemoveAt(0);
                first.Name = Book + "p";
                note.Add(new XElement(Book + "title", first));
            }

            note.Add(blocks.Count == 0 ? [new XElement(Book + "empty-line")] : blocks);
            owner._notes.Add(note);
            owner._noteSet.Add(note);
            return true;
        }

        private List<XElement> ReadFlat(XElement element)
        {
            var part = new Part();
            var writer = new Writer(owner, part, isFlat: true);
            writer.AddAll(element);
            writer.End();
            return part.Blocks;
        }

        // The lines of a block, whatever they are in.
        private static IEnumerable<XElement> Lines(XElement block) =>
            block.Name.LocalName switch
            {
                "p" or "subtitle" or "text-author" or "v" or "td" or "th" => [block],
                _ => block.Elements().ToArray().SelectMany(Lines),
            };

        private static void Move(XElement from, XElement to)
        {
            XNode[] nodes = [.. from.Nodes()];
            from.RemoveNodes();
            to.Add(nodes);
        }

        private static bool IsTitle(XElement note) =>
            note.Elements().FirstOrDefault() is { } first && (IsClass(first, "title") || HeadingOf(first) > 0);

        private static bool IsClass(XElement element, string name) =>
            ((string?)element.Attribute("class"))?.Split(' ').Contains(name) == true;

        private void AddBlockOf(XElement element, string name)
        {
            if (_isBare && name is "p" or "div")
            {
                AddAll(element);
                End();
                return;
            }

            End();
            switch (name)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    AddHeading(element, name[1] - '0');
                    return;
                case "hr":
                    AddBlock(new XElement(Book + "empty-line"));
                    return;
                case "nav" when HasKind(element, "toc") || HasKind(element, "landmarks") || HasKind(element, "page-list"):
                    // A reader makes them of the titles.
                    return;
                case "section" when !isFlat:
                    AddSection(element);
                    return;
                case "blockquote":
                    AddQuote(element, IsClass(element, "epigraph") ? "epigraph" : "cite");
                    return;
                case "div" when IsPoem(element):
                    AddBlock(ReadPoem(element));
                    return;
                case "table":
                    AddTable(element);
                    return;
                case "ul" or "ol" or "menu":
                    AddList(element, name == "ol");
                    return;
                case "pre":
                    AddExact(element);
                    return;
                case "p" when IsClass(element, "empty-line") || IsEmptyLine(element):
                    AddBlock(new XElement(Book + "empty-line"));
                    return;
                case "p" when IsClass(element, "subtitle") || IsClass(element, "title"):
                    AddLine(element, "subtitle");
                    return;
                case "p" when IsClass(element, "text-author"):
                    AddLine(element, isFlat ? "text-author" : "p");
                    return;
                case "dt":
                    AddMarked(element, "strong");
                    return;
                default:
                    AddAll(element);
                    End();
                    return;
            }
        }

        private static bool IsEmptyLine(XElement line) =>
            !line.Descendants().Any(one => one.Name.LocalName is not ("br" or "span"))
            && line.Value.Contains('\u00A0', StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(line.Value);

        private void AddSection(XElement element)
        {
            Part part = Current;
            // The section around a whole document is that of the document.
            bool isWhole =
                !part.HasContent
                && part.Title.Count == 0
                && element.Parent is { } around
                && around.Elements().Take(2).Count() == 1;
            var writer = new Writer(owner, isWhole ? part : part.AddChild());
            writer.AddAll(element);
            writer.End();
        }

        private void AddHeading(XElement element, int heading)
        {
            List<XElement> lines = ReadTitle(element);
            if (lines.Count == 0)
                return;
            if (isFlat)
            {
                foreach (XElement line in lines)
                {
                    line.Name = Book + "subtitle";
                    AddBlock(line);
                }

                return;
            }

            Part part;
            if (_open.Count == 0 && Root.Title.Count == 0 && !Root.HasContent)
            {
                (part, _rootHeading) = (Root, heading);
            }
            else if (siblings is not null && (heading <= _rootHeading || Root.Title.Count == 0))
            {
                _open.Clear();
                siblings.Add(part = Root.CreateSibling());
                (Root, _rootHeading) = (part, heading);
            }
            else
            {
                while (_open.TryPeek(out (int Heading, Part) top) && top.Heading >= heading)
                    _open.Pop();
                _open.Push((heading, part = Current.AddChild()));
            }

            part.Title.AddRange(lines);
            foreach (string key in owner._waiting)
                owner._targets.TryAdd(key, part);
            owner._waiting.Clear();
        }

        private List<XElement> ReadTitle(XElement element)
        {
            List<string> waiting = owner._waiting;
            owner._waiting = [];
            List<XElement> lines = [.. ReadFlat(element).SelectMany(Lines)];
            foreach (XElement line in lines)
                line.Name = Book + "p";
            // The section has the identifiers of its heading.
            waiting.AddRange(owner._waiting);
            owner._waiting = waiting;
            return lines;
        }

        private void AddQuote(XElement element, string kind)
        {
            List<XElement> blocks = ReadFlat(element);
            if (blocks.Count == 0)
                return;
            // Only an epigraph has quotations in it, and no picture is a line of its own.
            if (kind == "cite" || isFlat)
                blocks =
                [
                    .. blocks.SelectMany(block =>
                        block.Name.LocalName is "cite" or "epigraph" ? block.Elements().ToArray() : [block]
                    ),
                ];
            foreach (XElement block in blocks)
            {
                if (block.Name.LocalName == "epigraph")
                    ToCite(block);
                else if (kind == "epigraph" && block.Name.LocalName is "subtitle")
                    block.Name = Book + "p";
            }

            if (kind == "epigraph" && blocks.Exists(block => block.Name.LocalName is "table"))
                kind = "cite";
            // Those who said it stand at the end.
            int end = blocks.FindLastIndex(block => block.Name.LocalName != "text-author") + 1;
            foreach (XElement block in blocks[..end].Where(block => block.Name.LocalName == "text-author"))
                block.Name = Book + "p";
            var quote = new XElement(Book + kind);
            foreach (XElement block in blocks)
            {
                if (block.Parent is not null)
                    block.Remove();
                quote.Add(block);
            }

            AddBlock(quote);
        }

        private static char FirstLetter(XElement element) =>
            element
                .DescendantNodes()
                .OfType<XText>()
                .Select(text => text.Value.AsSpan().TrimStart() is [var first, ..] ? first : '\0')
                .FirstOrDefault(first => first != '\0');

        // It is asked before anything is converted, as poems may lie in each other.
        private static bool IsPoem(XElement element)
        {
            if (!IsClass(element, "poem"))
                return false;
            int place = 0;
            foreach (XElement child in element.Elements())
            {
                int next =
                    IsClass(child, "title") ? 0
                    : IsClass(child, "subtitle") ? 1
                    : IsClass(child, "stanza") && IsStanza(child) ? 2
                    : IsClass(child, "text-author") ? 3
                    : -1;
                if (
                    next < 0
                    || (next == 0 && child.ElementsBeforeSelf().Any())
                    || (next < 3 && place == 3)
                    || (next == 3 && place == 0)
                )
                    return false;
                place = next == 3 ? 3 : Math.Max(place, next == 2 ? 2 : place);
            }

            return place >= 2;
        }

        private static bool IsStanza(XElement stanza)
        {
            int place = 0;
            foreach (XElement line in stanza.Elements())
            {
                int next =
                    IsClass(line, "title") ? 1
                    : IsClass(line, "subtitle") ? 2
                    : IsClass(line, "v") ? 3
                    : 0;
                if (next < place || next == 0 || (next == place && next < 3))
                    return false;
                place = next;
            }

            return place == 3;
        }

        private XElement ReadPoem(XElement element)
        {
            var poem = new XElement(Book + "poem");
            foreach (XElement child in element.Elements())
            {
                if (IsClass(child, "stanza"))
                    poem.Add(new XElement(Book + "stanza", child.Elements().Select(Read)));
                else
                    poem.Add(Read(child));
            }

            return poem;

            XElement Read(XElement line) =>
                IsClass(line, "title") ? new XElement(Book + "title", ReadTitle(line))
                : IsClass(line, "subtitle") ? ReadLine(line, "subtitle")
                : ReadLine(line, IsClass(line, "text-author") ? "text-author" : "v");
        }

        private XElement ReadLine(XElement element, string kind)
        {
            var line = new XElement(Book + kind);
            foreach (XElement block in ReadFlat(element).SelectMany(Lines))
            {
                if (line.Nodes().Any())
                    line.Add(new XText(" "));
                Move(block, line);
                owner._moved[block] = line;
            }

            return line;
        }

        private void AddLine(XElement element, string kind)
        {
            Start(kind);
            AddAll(element);
            End();
        }

        private void AddMarked(XElement element, string mark)
        {
            var inner = new XElement(Book + mark);
            Start().Add(inner);
            _inner = inner;
            AddAll(element);
            End();
        }

        private void AddExact(XElement element)
        {
            foreach (string line in ReadLinesExactly(element))
            {
                if (string.IsNullOrWhiteSpace(line))
                    AddBlock(new XElement(Book + "empty-line"));
                else
                    AddBlock(
                        new XElement(
                            Book + "p",
                            new XElement(
                                Book + "code",
                                line.Replace(' ', '\u00A0').Replace("\t", "\u00A0\u00A0\u00A0\u00A0", StringComparison.Ordinal)
                            )
                        )
                    );
            }
        }

        private static string[] ReadLinesExactly(XElement element)
        {
            var text = new StringBuilder();
            foreach (XNode node in element.DescendantNodes())
            {
                if (node is XText one)
                    text.Append(one.Value);
                else if (node is XElement { Name.LocalName: "br" })
                    text.Append('\n');
            }

            return text.ToString().ReplaceLineEndings("\n").Trim('\n').Split('\n');
        }

        private void AddList(XElement list, bool isCounted)
        {
            int number = int.TryParse(
                (string?)list.Attribute("start"),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out int start
            )
                ? start
                : 1;
            foreach (XElement item in list.Elements())
            {
                if (item.Name.LocalName != "li")
                {
                    Add(item);
                    continue;
                }

                if (AddNote(item))
                    continue;
                if ((string?)item.Attribute("id") is { } id)
                    owner._waiting.Add($"{owner._path}#{id}");
                string sign = isCounted ? string.Create(CultureInfo.InvariantCulture, $"{number++}.\u00A0") : "•\u00A0";
                // Some lists have their signs in the text.
                if (isCounted || FirstLetter(item) is not ('•' or '◦' or '▪' or '·' or '–' or '—'))
                {
                    Start().Add(new XText(sign));
                    _isBare = true;
                }

                AddAll(item);
                if (_isBare)
                    (_line, _inner, _isBare) = (null, null, false);
                End();
            }
        }

        private void AddTable(XElement element)
        {
            var table = new XElement(Book + "table");
            foreach (XElement row in Rows(element))
            {
                var line = new XElement(Book + "tr");
                foreach (XElement cell in row.Elements().Where(one => one.Name.LocalName is "td" or "th"))
                {
                    XElement written = ReadLine(cell, cell.Name.LocalName);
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
                            written.SetAttributeValue(span, count.ToString(CultureInfo.InvariantCulture));
                    }

                    Match across = AlignmentPattern().Match((string?)cell.Attribute("style") ?? "");
                    if (across.Success)
                        written.SetAttributeValue("align", across.Groups[1].Value);
                    line.Add(written);
                }

                if (line.HasElements)
                    table.Add(line);
            }

            if (element.First("caption") is { } caption)
                AddLine(caption, "subtitle");
            if (table.HasElements)
                AddBlock(table);
        }

        private static IEnumerable<XElement> Rows(XElement table)
        {
            foreach (XElement child in table.Elements())
            {
                if (child.Name.LocalName == "tr")
                    yield return child;
                foreach (XElement row in child.Name.LocalName is "thead" or "tbody" or "tfoot" ? child.Named("tr") : [])
                    yield return row;
            }
        }

        private void AddInline(XElement element, string name)
        {
            switch (name)
            {
                case "br":
                    string kind = _line?.Name.LocalName ?? "p";
                    End();
                    if (kind != "p")
                        Start(kind);
                    return;
                case "img":
                    AddPicture(
                        (string?)element.Attribute("src"),
                        (string?)element.Attribute("alt"),
                        (string?)element.Attribute("title")
                    );
                    return;
                case "svg":
                    foreach (XElement picture in element.Descendants().Where(one => one.Name.LocalName == "image"))
                        AddPicture(picture.Link(), null, null);
                    return;
                case "a"
                    when HasKind(element, "backlink")
                        || (isFlat && KeyOf(owner._path, element.Link()) is { } back && owner._noteSources.Contains(back)):
                    return;
                case "a" when !_isInLink && element.Link() is { Length: > 0 } link:
                    AddLink(element, link);
                    return;
                case "math":
                    Add(new XText((string?)element.Attribute("alttext") ?? element.Value));
                    return;
                case "rt":
                    Add(new XText("("));
                    AddAll(element);
                    Add(new XText(")"));
                    return;
            }

            if (s_inline.TryGetValue(name, out string? mark))
                AddMark(element, new XElement(Book + mark));
            else
                AddAll(element);
        }

        // A block inside a mark ends the line, and the mark with it.
        private void AddMark(XElement element, XElement mark)
        {
            XElement parent = _inner ?? Start();
            XElement? line = _line;
            parent.Add(mark);
            _inner = mark;
            AddAll(element);
            if (_line == line)
                _inner = parent;
            // Taking one off at once would cost the length of the line each time.
            _hasEmpty |= !mark.Nodes().Any();
        }

        private void AddLink(XElement element, string link)
        {
            var written = new XElement(Book + "a");
            if (KeyOf(owner._path, link) is { } key)
            {
                written.SetAttributeValue(LooseXml.XLink + "href", "#");
                owner._links.Add((written, key));
            }
            else if (BookUrl.Resolve(owner._path, link) is { Kind: UrlKind.Remote or UrlKind.Other })
            {
                written.SetAttributeValue(LooseXml.XLink + "href", LooseXml.Clean(link));
            }
            else
            {
                AddAll(element);
                return;
            }

            _isInLink = true;
            AddMark(element, written);
            _isInLink = false;
        }

        private void AddPicture(string? link, string? alternative, string? title)
        {
            BookUrl? url = link is null ? null : BookUrl.Resolve(owner._path, link);
            if (url is { Kind: UrlKind.Local } && owner.PictureOf(url.Value.Path) is { } id)
            {
                XElement picture = FictionBookMetadata.Picture(id);
                if (alternative is { Length: > 0 })
                    picture.SetAttributeValue("alt", LooseXml.Clean(alternative));
                if (title is { Length: > 0 })
                    picture.SetAttributeValue("title", LooseXml.Clean(title));
                (_inner ?? Start()).Add(picture);
                _isBare = false;
            }
            else if (alternative is { Length: > 0 })
            {
                Add(new XText(alternative));
            }
        }

        private XElement Start(string kind = "p") => _inner = _line = new XElement(Book + kind);

        private void AddBlock(XElement block)
        {
            Part part = Current;
            if (part.Children.Count > 0)
                part = part.Children[^1] is { IsRest: true } rest ? rest : part.AddChild(isRest: true);

            string name = block.Name.LocalName;
            if (name != "image")
            {
                // The title of a picture has no place in a line.
                foreach (XElement picture in block.Descendants(Book + "image"))
                    picture.SetAttributeValue("title", null);
            }

            part.Blocks.Add(block);
            if (name is "empty-line")
                return;
            foreach (string key in owner._waiting)
                owner._targets.TryAdd(key, block);
            owner._waiting.Clear();
        }

        // Takes out the marks that have nothing in them.
        private static void Prune(XElement parent)
        {
            XNode[] nodes = [.. parent.Nodes()];
            foreach (XElement mark in nodes.OfType<XElement>())
                Prune(mark);
            Keep(parent, nodes, [.. nodes.Where(node => node is not XElement mark || IsPicture(mark) || mark.Nodes().Any())]);
        }

        // Takes the white space off an end of a line, and the marks that then have nothing in them.
        private static bool Trim(XElement parent, bool isStart)
        {
            XNode[] nodes = [.. parent.Nodes()];
            int left = 0;
            for (; left < nodes.Length; left++)
            {
                XNode node = nodes[isStart ? left : nodes.Length - 1 - left];
                if (node is XText text)
                {
                    string value = isStart ? text.Value.TrimStart(' ') : text.Value.TrimEnd(' ');
                    if (value.Length > 0)
                    {
                        text.Value = value;
                        break;
                    }
                }
                else if (node is XElement mark && (IsPicture(mark) || Trim(mark, isStart)))
                {
                    break;
                }
            }

            Keep(parent, nodes, isStart ? nodes[left..] : nodes[..^left]);
            return left < nodes.Length;
        }

        private static bool IsPicture(XElement element) => element.Name.LocalName == "image";

        private static void Keep(XElement parent, XNode[] before, XNode[] nodes)
        {
            if (nodes.Length == before.Length)
                return;
            parent.RemoveNodes();
            parent.Add(nodes);
        }
    }

    [GeneratedRegex(@"text-align\s*:\s*(left|right|center)")]
    private static partial Regex AlignmentPattern();
}
