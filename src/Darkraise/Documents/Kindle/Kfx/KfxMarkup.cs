using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Kindle.Ion;
using Darkraise.Imaging;
using static Darkraise.Documents.FictionBook.FictionBookNames;
using static Darkraise.Documents.Kindle.Kfx.KfxSymbols;

namespace Darkraise.Documents.Kindle.Kfx;

/// <summary>Writes a section as the body of a document of XHTML.</summary>
internal sealed class KfxMarkup(KfxPages book, int section, long maxLength)
{
    private const int ElementCost = 32;
    private const int MaxSpan = 1000;

    // The letters of a drop cap are higher than its lines, which have room above them.
    private const double DropCapScale = 1.1;

    private readonly HashSet<(int Kind, int Name)> _shown = [];
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private long _left = maxLength;

    internal XElement Write(IonValue page)
    {
        var body = new XElement(Html + "body");
        if (page[PageLayout].Symbol == ScaleToFit)
            body.Add(new XAttribute("class", "whole"));
        XElement target = body;
        if (book.StyleOf(page[Style].Symbol) is not null)
        {
            target = AddTo(body, "div");
            Dress(target, page);
        }

        Fill(target, page, 0);
        return body;
    }

    private void Add(XElement parent, IonValue element, int depth)
    {
        if (depth > KfxTree.MaxDepth)
            throw KfxTree.TooDeep();
        switch (element[ElementType].Symbol)
        {
            case Image:
                AddPicture(parent, element, isInline: false);
                break;
            case Rule:
                Dress(AddTo(parent, "hr"), element);
                break;
            case KfxSymbols.List:
                AddList(parent, element, depth);
                break;
            case Table:
                AddTable(parent, element, depth);
                break;
            default:
                AddBlock(parent, element, depth);
                break;
        }
    }

    private void AddBlock(XElement parent, IonValue element, int depth)
    {
        XElement block = AddTo(parent, "div");
        bool isText = Fill(block, element, depth);
        int kind = element[Classification].Symbol ?? element[ElementType].Symbol ?? 0;
        bool isNote = kind is Footnote or ChapterNote or EndNote or SideNote;
        if (isText && !isNote)
            block.Name = Html + (element[HeadingLevel].Integer is >= 1 and <= 6 and var level ? $"h{level}" : "p");
        else if (isNote || kind == Sidebar)
            block.Name = Html + "aside";
        else if (kind == Figure)
            block.Name = Html + "figure";
        if (isNote)
            block.Add(new XAttribute(XNamespace.Xmlns + "epub", LooseXml.Ops), new XAttribute(LooseXml.Ops + "type", "footnote"));
        Dress(block, element);
    }

    // Whether it is a line of text, and not a number of blocks.
    private bool Fill(XElement target, IonValue element, int depth)
    {
        XElement inner = target;
        if (book.LinkOf(element[LinkTo].Symbol) is { } link && !IsInLink(target))
        {
            inner = AddTo(target, "a");
            inner.Add(new XAttribute("href", link));
        }

        IonValue[] children = [.. book.Tree.ChildrenOf(element, section, _shown)];
        string? text = book.Tree.TextOf(element);
        if (text is null && children.Length > 0 && !children.Any(IsInline))
        {
            foreach (IonValue child in children)
                Add(inner, child, depth + 1);
            return false;
        }

        if (text is null && children.Length == 0)
            return element[ElementType].Symbol == KfxSymbols.Text;
        var line = new StringBuilder(text);
        var elements = new Queue<IonValue>();
        foreach (IonValue child in children)
        {
            if (child.Text is { } part)
            {
                line.Append(part);
                continue;
            }

            line.Append(KfxText.Element);
            elements.Enqueue(child);
        }

        WriteLine(inner, element, line.ToString(), text?.Count(letter => letter == KfxText.Element) ?? 0, elements, depth);
        return true;
    }

    private static bool IsInline(IonValue child) => child.Kind == IonKind.Text || child[Render].Symbol == InlineRender;

    private void WriteLine(XElement target, IonValue element, string text, int plainMarks, Queue<IonValue> elements, int depth)
    {
        long? id = KfxTree.IdOf(element);
        KfxStyle? style = book.StyleOf(element[Style].Symbol);
        (int Offset, string Name)[] names =
        [
            .. book.TargetsIn(id)
                .Where(offset => offset > 0)
                .Select(offset => (offset, KfxPages.FragmentOf(id!.Value, offset)))
                .Where(one => _names.Add(one.Item2)),
        ];
        // The format shows its texts as they are.
        if (
            text.Contains("  ", StringComparison.Ordinal)
            || text.Contains('\t')
            || text.Contains("\n ", StringComparison.Ordinal)
        )
            AddStyle(target, "white-space: pre-wrap;");
        IEnumerable<(long, long, IonValue)> events = element[StyleEvents]
            .Items.Select(one => (one[Offset].Integer ?? -1, one[Length].Integer ?? 0, one));
        if (style is { DropLines: > 0, DropLetters: > 0 })
            events = events.Append((0, style.DropLetters, default));
        KfxText.Write(target, text, events, names, Open, WriteText);

        void WriteText(XElement parent, string part)
        {
            Spend(part.Length);
            for (int from = 0; from < part.Length; )
            {
                int length = part.AsSpan(from).IndexOfAny('\n', KfxText.Element);
                if (length != 0)
                    parent.Add(LooseXml.Clean(length < 0 ? part[from..] : part.Substring(from, length)));
                if (length < 0)
                    return;
                from += length + 1;
                if (part[from - 1] == '\n')
                    AddTo(parent, "br");
                else if (plainMarks > 0)
                    plainMarks--;
                else if (elements.TryDequeue(out IonValue child))
                    AddInline(parent, child, depth + 1);
            }
        }

        (XElement, XElement)? Open(XElement parent, IonValue told)
        {
            if (told.Kind == IonKind.None)
            {
                var letters = new XElement(Html + "span");
                AddStyle(letters, DropCap(style!.DropLines));
                return (letters, letters);
            }

            return OpenPart(parent, told);
        }
    }

    // The elements for a part of a text: those that HTML has for its look, for readers that know no styles, and one for the rest.
    private (XElement Outer, XElement Inner)? OpenPart(XElement parent, IonValue told)
    {
        KfxStyle? style = book.StyleOf(told[Style].Symbol);
        var chain = new List<XElement>();
        if (book.LinkOf(told[LinkTo].Symbol) is { } link && !IsInLink(parent))
            chain.Add(new XElement(Html + "a", new XAttribute("href", link)));
        if (told[RubyContent].Kind == IonKind.Text)
            chain.Add(new XElement(Html + "ruby"));
        int looks = chain.Count;
        if (style?.Shift is { } shift)
            chain.Add(new XElement(Html + shift));
        if (style?.IsBold == true)
            chain.Add(new XElement(Html + "b"));
        if (style?.IsItalic == true)
            chain.Add(new XElement(Html + "i"));
        if (chain.Count == 0 && style is { Css.Length: > 0 } or { Language: not null })
            chain.Add(new XElement(Html + "span"));
        if (chain.Count == 0)
            return null;
        XElement styled = chain[Math.Min(looks, chain.Count - 1)];
        SetLook(styled, style, LanguageAt(parent));
        if (style?.DropLines > 0)
            AddStyle(styled, "float: left;");
        for (int i = 1; i < chain.Count; i++)
            chain[i - 1].Add(chain[i]);
        Spend(ElementCost * chain.Count);
        return (chain[0], chain[^1]);
    }

    private void AddInline(XElement parent, IonValue element, int depth)
    {
        if (depth > KfxTree.MaxDepth)
            throw KfxTree.TooDeep();
        if (element[ElementType].Symbol == Image)
        {
            AddPicture(parent, element, isInline: true);
            return;
        }

        // Only lines stand in a line.
        XElement span = AddTo(parent, "span");
        Dress(span, element);
        Fill(span, element, depth);
        foreach (XElement block in span.Descendants().Where(one => one.Name.LocalName is "p" or "div"))
            block.Name = Html + "span";
    }

    private void AddPicture(XElement parent, IonValue element, bool isInline)
    {
        string text = LooseXml.Clean(element[AltText].Text ?? "");
        Spend(text.Length);
        XElement target = parent;
        if (book.LinkOf(element[LinkTo].Symbol) is { } link && !IsInLink(parent))
        {
            target = AddTo(parent, "a");
            target.Add(new XAttribute("href", link));
        }

        if (book.PictureOf(element[ResourceName].Symbol) is not { } picture)
        {
            // Some books have their pictures in other files.
            XElement instead = AddTo(target, isInline ? "span" : "p");
            Dress(instead, element);
            instead.Add(text);
            return;
        }

        XElement image = AddTo(target, "img");
        image.Add(new XAttribute("src", picture), new XAttribute("alt", text));
        Dress(image, element, isInline ? null : "picture");
        if (!isInline && book.StyleOf(element[Style].Symbol)?.IsCentered == true)
            AddStyle(image, "margin-left: auto; margin-right: auto;");
    }

    private void AddList(XElement parent, IonValue element, int depth)
    {
        int? kind = element[ListStyle].Symbol;
        // Discs, squares, circles and nothing.
        XElement list = AddTo(parent, kind is null or 340 or 341 or 342 or 349 ? "ul" : "ol");
        Dress(list, element);
        if (list.Name == Html + "ol" && element[ListStart].Integer is > 1 and < int.MaxValue and var start)
            list.Add(new XAttribute("start", start));
        foreach (IonValue child in book.Tree.ChildrenOf(element, section, _shown))
        {
            XElement item = AddTo(list, "li");
            if (child[ElementType].Symbol == ListItem)
            {
                Dress(item, child);
                Fill(item, child, depth + 1);
            }
            else if (child.Kind == IonKind.Struct)
            {
                Add(item, child, depth + 1);
            }
        }
    }

    private void AddTable(XElement parent, IonValue element, int depth)
    {
        XElement table = AddTo(parent, "table");
        Dress(table, element);
        string?[] widths = [.. element[ColumnFormat].Items.Select(column => KfxStyle.ReadLength(column[Width]))];
        if (widths.Length <= MaxSpan && widths.Any(width => width is not null))
        {
            XElement columns = AddTo(table, "colgroup");
            foreach (string? width in widths)
            {
                XElement column = AddTo(columns, "col");
                if (width is not null)
                    AddStyle(column, $"width: {width};");
            }
        }

        foreach (IonValue part in book.Tree.ChildrenOf(element, section, _shown))
        {
            string? name = part[ElementType].Symbol switch
            {
                TableHeader => "thead",
                TableBody => "tbody",
                TableFooter => "tfoot",
                _ => null,
            };
            if (name is null)
            {
                AddRow(table, part, isHeader: false, depth + 1);
                continue;
            }

            XElement rows = AddTo(table, name);
            Dress(rows, part);
            foreach (IonValue row in book.Tree.ChildrenOf(part, section, _shown))
                AddRow(rows, row, name == "thead", depth + 2);
        }
    }

    private void AddRow(XElement parent, IonValue element, bool isHeader, int depth)
    {
        if (element.Kind != IonKind.Struct)
            return;
        XElement row = AddTo(parent, "tr");
        if (element[ElementType].Symbol != TableRow)
        {
            Add(AddTo(row, "td"), element, depth + 1);
            return;
        }

        Dress(row, element);
        foreach (IonValue child in book.Tree.ChildrenOf(element, section, _shown))
        {
            XElement cell = AddTo(row, isHeader ? "th" : "td");
            foreach ((string name, int field) in new[] { ("colspan", ColumnSpan), ("rowspan", RowSpan) })
            {
                if (child[field].Integer is > 1 and <= MaxSpan and var span)
                    cell.Add(new XAttribute(name, span));
            }

            if (child[ElementType].Symbol is KfxSymbols.List or Table or Image or Rule)
            {
                Add(cell, child, depth + 1);
            }
            else
            {
                Dress(cell, child);
                Fill(cell, child, depth + 1);
            }
        }
    }

    // The name of an element where links lead to it, its look and its language.
    private void Dress(XElement target, IonValue element, string? className = null)
    {
        if (
            KfxTree.IdOf(element) is { } id
            && book.TargetsIn(id).Contains(0)
            && KfxPages.FragmentOf(id, 0) is var name
            && _names.Add(name)
        )
            target.Add(new XAttribute("id", name));
        SetLook(target, book.StyleOf(element[Style].Symbol), LanguageAt(target), className);
        if (KfxStyle.Read("", element) is { Css: { Length: > 0 } css })
            AddStyle(target, css);
    }

    private static void SetLook(XElement target, KfxStyle? style, string? around, string? className = null)
    {
        string names = string.Join(
            ' ',
            new[] { className, style is { Css.Length: > 0 } ? style.ClassName : null }.OfType<string>()
        );
        if (names.Length > 0)
            target.Add(new XAttribute("class", names));
        if (style?.Language is { } language && language != around)
            target.Add(new XAttribute("lang", language), new XAttribute(XNamespace.Xml + "lang", language));
    }

    private string? LanguageAt(XElement element) =>
        (string?)element.AncestorsAndSelf().Attributes("lang").FirstOrDefault() ?? book.Language;

    private static void AddStyle(XElement target, string css)
    {
        string? before = (string?)target.Attribute("style");
        target.SetAttributeValue("style", before is null ? css : $"{before} {css}");
    }

    private static string DropCap(int lines) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"float: left; font-size: {lines * DropCapScale:0.##}em; line-height: 1; margin-right: 0.05em;"
        );

    private static bool IsInLink(XElement element) => element.AncestorsAndSelf(Html + "a").Any();

    private XElement AddTo(XElement parent, string name)
    {
        Spend(ElementCost);
        var element = new XElement(Html + name);
        parent.Add(element);
        return element;
    }

    private void Spend(int length)
    {
        _left -= length;
        if (_left < 0)
            throw new ImageLimitExceededException("A document of the book is longer than the limit.");
    }
}
