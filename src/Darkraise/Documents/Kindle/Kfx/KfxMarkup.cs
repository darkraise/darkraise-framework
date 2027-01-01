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

    // Each element costs a walk through those around it.
    private const int MaxLineDepth = 256;

    // The letters of a drop cap are higher than its lines, which have room above them.
    private const double DropCapScale = 1.1;

    private readonly HashSet<(int Kind, int Name)> _shown = [];

    // Of elements with the same number, links lead to the first.
    private readonly HashSet<long> _named = [];
    private readonly HashSet<long> _lined = [];

    // What began as a line and has a block in it.
    private readonly HashSet<XElement> _divided = [];
    private long _left = maxLength;

    internal XElement Write(IonValue page)
    {
        var body = new XElement(Html + "body");
        if (page[PageLayout].Symbol == ScaleToFit)
            body.Add(new XAttribute("class", "whole"));
        var target = new KfxSpot(body, book.Language);
        if (book.StyleOf(page[Style].Symbol) is not null)
            target = Dress(AddTo(target, "div"), page);
        Fill(target, page, 0);
        return body;
    }

    private void Add(KfxSpot parent, IonValue element, int depth)
    {
        KfxTree.CheckDepth(depth);
        int? type = element[ElementType].Symbol;
        if (parent.IsInLine && type is Rule or KfxSymbols.List or Table)
        {
            Divide(parent.Element);
            parent = parent with { IsInLine = false };
        }

        switch (type)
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

    // A list or a table cannot stand in a line of HTML, so the elements of the line around it become blocks.
    private void Divide(XElement line)
    {
        for (XElement? one = line; one is not null && _divided.Add(one); one = one.Parent)
        {
            switch (one.Name.LocalName)
            {
                case "a":
                    break;
                case "span" or "ruby" or "b" or "i" or "sub" or "sup":
                    one.Name = Html + "div";
                    break;
                default:
                    return;
            }
        }
    }

    private void AddBlock(KfxSpot parent, IonValue element, int depth)
    {
        KfxSpot block = Dress(AddTo(parent, parent.IsInLine ? "span" : "div"), element);
        int kind = element[Classification].Symbol ?? element[ElementType].Symbol ?? 0;
        bool isNote = kind is Footnote or ChapterNote or EndNote or SideNote;
        if (isNote)
            block.Element.Add(
                new XAttribute(XNamespace.Xmlns + "epub", LooseXml.Ops),
                new XAttribute(LooseXml.Ops + "type", "footnote")
            );
        bool isText = Fill(block, element, depth);
        if (parent.IsInLine)
            return;
        if (isNote || kind == Sidebar && !isText)
            block.Element.Name = Html + "aside";
        else if (isText && !_divided.Contains(block.Element))
            block.Element.Name = Html + (element[HeadingLevel].Integer is >= 1 and <= 6 and var level ? $"h{level}" : "p");
        else if (kind == Figure)
            block.Element.Name = Html + "figure";
    }

    // Whether it is a line of text, and not a number of blocks.
    private bool Fill(KfxSpot target, IonValue element, int depth)
    {
        if (book.LinkOf(element[LinkTo].Symbol) is { } link && !target.IsInLink)
            target = AddLink(target, link);
        IonValue[] children = [.. book.Tree.ChildrenOf(element, section, _shown)];
        IonValue text = book.Tree.TextOf(element);
        if (children.Length == 0 && text.Kind == IonKind.None)
            return element[ElementType].Symbol == KfxSymbols.Text;
        if (KfxTree.IsLine(text, children))
        {
            WriteLine(target, element, text.Kind == IonKind.Text ? [text, .. children] : children, depth);
            return true;
        }

        for (int i = 0; i < children.Length; i++)
        {
            if (i > 0 && target.IsInLine)
                AddTo(target, "br");
            Add(target, children[i], depth + 1);
        }

        return false;
    }

    private void WriteLine(KfxSpot target, IonValue element, IonValue[] pieces, int depth)
    {
        var line = new StringBuilder();
        // For each mark in the text the element that stands there; none for a mark that is a letter of the text.
        var elements = new Queue<IonValue>();
        foreach (IonValue piece in pieces)
        {
            if (piece.Text is { } part)
            {
                line.Append(part);
                for (int i = part.Count(letter => letter == KfxText.Element); i > 0; i--)
                    elements.Enqueue(default);
                continue;
            }

            line.Append(KfxText.Element);
            elements.Enqueue(piece);
        }

        string text = line.ToString();
        KfxStyle? style = book.StyleOf(element[Style].Symbol);
        (int Offset, string Name)[] names =
            KfxTree.IdOf(element) is { } id && book.TargetsIn(id, section) is { } places && _lined.Add(id)
                ? [.. places.Where(offset => offset > 0).Select(offset => (offset, KfxPages.FragmentOf(id, offset)))]
                : [];
        // The format shows its texts as they are.
        if (
            text.Contains("  ", StringComparison.Ordinal)
            || text.Contains('\t')
            || text.Contains("\n ", StringComparison.Ordinal)
        )
            AddStyle(target.Element, style?.IsUnbroken == true ? "white-space: pre;" : "white-space: pre-wrap;");
        IEnumerable<(long, long, IonValue)> events = element[StyleEvents]
            .Items.Select(one => (one[Offset].Integer ?? -1, one[Length].Integer ?? 0, one));
        if (style is { DropLines: > 0, DropLetters: > 0 })
            events = events.Append((0, style.DropLetters, default));
        KfxText.Write(target with { IsInLine = true }, text, events, names, Open, WriteText);

        void WriteText(KfxSpot parent, string part)
        {
            Spend(part.Length);
            for (int from = 0; from < part.Length; )
            {
                int length = part.AsSpan(from).IndexOfAny('\n', KfxText.Element);
                if (length != 0)
                {
                    // Texts that are added as such are joined to the one before them each time.
                    Spend(ElementCost);
                    parent.Element.Add(new XText(LooseXml.Clean(length < 0 ? part[from..] : part.Substring(from, length))));
                }

                if (length < 0)
                    return;
                from += length + 1;
                if (part[from - 1] == '\n')
                    AddTo(parent, "br");
                else if (elements.TryDequeue(out IonValue child) && child.Kind != IonKind.None)
                    AddInline(parent, child, depth + 1);
            }
        }

        KfxLook Open(KfxSpot parent, IonValue told)
        {
            if (told.Kind != IonKind.None)
                return OpenPart(parent, told);
            var letters = new XElement(Html + "span");
            AddStyle(letters, DropCap(style!.DropLines));
            return new KfxLook(letters, parent with { Element = letters, Depth = parent.Depth + 1 });
        }
    }

    // The elements for a part of a text: those that HTML has for its look, for readers that know no styles, and one for the rest.
    private KfxLook OpenPart(KfxSpot parent, IonValue told)
    {
        KfxStyle? style = book.StyleOf(told[Style].Symbol);
        string? link = book.LinkOf(told[LinkTo].Symbol),
            reading = told[RubyContent].Text;
        if (parent.Depth > MaxLineDepth)
            return default;
        if (reading is not null && parent.IsInRuby)
            return new KfxLook(null, IsLater: true);
        var chain = new List<XElement>();
        if (link is not null && !parent.IsInLink)
            chain.Add(NewLink(link));
        XElement? ruby = reading is null ? null : new XElement(Html + "ruby");
        if (ruby is not null)
            chain.Add(ruby);
        int looks = chain.Count;
        if (style?.Shift is { } shift)
            chain.Add(new XElement(Html + shift));
        if (style?.IsBold == true)
            chain.Add(new XElement(Html + "b"));
        if (style?.IsItalic == true)
            chain.Add(new XElement(Html + "i"));
        bool isRightToLeft = style?.IsRightToLeft ?? parent.IsRightToLeft,
            isTurned = isRightToLeft != parent.IsRightToLeft;
        if (chain.Count == 0 && (isTurned || style is { Css.Length: > 0 } or { Language: not null }))
            chain.Add(new XElement(Html + "span"));
        if (chain.Count == 0)
            return new KfxLook(null, IsLater: link is not null);
        Spend(ElementCost * chain.Count + (reading?.Length ?? 0));
        XElement styled = chain[Math.Min(looks, chain.Count - 1)];
        SetLook(styled, style, parent.Language);
        if (isTurned)
            SetDirection(styled, isRightToLeft);
        if (style?.DropLines > 0)
            AddStyle(styled, "float: left;");
        for (int i = 1; i < chain.Count; i++)
            chain[i - 1].Add(chain[i]);
        return new KfxLook(
            chain[0],
            parent with
            {
                Element = chain[^1],
                Language = style?.Language ?? parent.Language,
                IsRightToLeft = isRightToLeft,
                Depth = parent.Depth + chain.Count,
                IsInLink = parent.IsInLink || link is not null,
                IsInRuby = parent.IsInRuby || ruby is not null,
            },
            ruby
        );
    }

    private void AddInline(KfxSpot parent, IonValue element, int depth)
    {
        KfxTree.CheckDepth(depth);
        switch (element[ElementType].Symbol)
        {
            case Image:
                AddPicture(parent, element, isInline: true);
                break;
            case Rule or KfxSymbols.List or Table:
                Add(parent, element, depth);
                break;
            default:
                Fill(Dress(AddTo(parent, "span"), element), element, depth);
                break;
        }
    }

    private void AddPicture(KfxSpot parent, IonValue element, bool isInline)
    {
        string text = LooseXml.Clean(element[AltText].Text ?? "");
        Spend(text.Length);
        if (book.LinkOf(element[LinkTo].Symbol) is { } link && !parent.IsInLink)
            parent = AddLink(parent, link);
        if (book.PictureOf(element[ResourceName].Symbol) is not { } picture)
        {
            // Some books have their pictures in other files.
            Dress(AddTo(parent, parent.IsInLine ? "span" : "p"), element).Element.Add(text);
            return;
        }

        KfxSpot image = AddTo(parent, "img");
        image.Element.Add(new XAttribute("src", picture), new XAttribute("alt", text));
        Dress(image, element, isInline ? null : "picture");
        if (!isInline && book.StyleOf(element[Style].Symbol)?.IsCentered == true)
            AddStyle(image.Element, "margin-left: auto; margin-right: auto;");
    }

    private void AddList(KfxSpot parent, IonValue element, int depth)
    {
        int? kind = element[ListStyle].Symbol;
        // Discs, squares, circles and nothing.
        bool isOrdered = kind is not (null or 340 or 341 or 342 or 349);
        KfxSpot list = Dress(AddTo(parent, isOrdered ? "ol" : "ul"), element);
        if (isOrdered && element[ListStart].Integer is > 1 and < int.MaxValue and var start)
            list.Element.Add(new XAttribute("start", start));
        foreach (IonValue child in PartsOf(element))
        {
            KfxSpot item = AddTo(list, "li");
            if (child.Kind == IonKind.Text)
                WriteLine(item, default, [child], depth + 1);
            else if (child[ElementType].Symbol == ListItem)
                Fill(Dress(item, child), child, depth + 1);
            else
                Add(item, child, depth + 1);
        }
    }

    private void AddTable(KfxSpot parent, IonValue element, int depth)
    {
        KfxSpot table = Dress(AddTo(parent, "table"), element);
        // HTML wants the caption and the head first and the foot last, and one of each.
        IonValue[] parts = PartsOf(element),
            single =
            [.. new[] { Caption, TableHeader, TableFooter }.Select(name => parts.FirstOrDefault(part => TypeOf(part) == name))];
        (IonValue caption, IonValue head, IonValue foot) = (single[0], single[1], single[2]);
        if (caption.Kind != IonKind.None)
            Fill(Dress(AddTo(table, "caption"), caption), caption, depth + 1);
        AddColumns(table, element);
        if (head.Kind != IonKind.None)
            AddRows("thead", head);
        bool hasHead = false,
            hasFoot = false,
            hasCaption = false;
        KfxSpot? loose = null;
        foreach (IonValue part in parts)
        {
            int? type = TypeOf(part);
            if (
                type == TableHeader && !hasHead && (hasHead = true)
                || type == TableFooter && !hasFoot && (hasFoot = true)
                || type == Caption && !hasCaption && (hasCaption = true)
            )
                continue;
            if (type is TableHeader or TableBody or TableFooter)
            {
                AddRows("tbody", part);
                loose = null;
                continue;
            }

            loose ??= AddTo(table, "tbody");
            AddRow(loose.Value, part, isHeader: false, depth + 1);
        }

        if (foot.Kind != IonKind.None)
            AddRows("tfoot", foot);

        void AddRows(string name, IonValue part)
        {
            KfxSpot rows = Dress(AddTo(table, name), part);
            foreach (IonValue row in PartsOf(part))
                AddRow(rows, row, name == "thead", depth + 2);
        }

        static int? TypeOf(IonValue part) => part[Classification].Symbol == Caption ? Caption : part[ElementType].Symbol;
    }

    private void AddColumns(KfxSpot table, IonValue element)
    {
        string?[] widths = [.. element[ColumnFormat].Items.Select(column => KfxStyle.ReadLength(column[Width]))];
        if (widths.Length > MaxSpan || widths.All(width => width is null))
            return;
        KfxSpot columns = AddTo(table, "colgroup");
        foreach (string? width in widths)
        {
            KfxSpot column = AddTo(columns, "col");
            if (width is not null)
                AddStyle(column.Element, $"width: {width};");
        }
    }

    private void AddRow(KfxSpot parent, IonValue element, bool isHeader, int depth)
    {
        KfxSpot row = AddTo(parent, "tr");
        if (element[ElementType].Symbol != TableRow)
        {
            AddCell(row, "td", element, depth + 1);
            return;
        }

        row = Dress(row, element);
        foreach (IonValue child in PartsOf(element))
            AddCell(row, isHeader ? "th" : "td", child, depth + 1);
    }

    private void AddCell(KfxSpot row, string name, IonValue element, int depth)
    {
        KfxSpot cell = AddTo(row, name);
        if (element.Kind == IonKind.Text)
        {
            WriteLine(cell, default, [element], depth);
            return;
        }

        foreach ((string span, int field) in new[] { ("colspan", ColumnSpan), ("rowspan", RowSpan) })
        {
            if (element[field].Integer is > 1 and <= MaxSpan and var count)
                cell.Element.Add(new XAttribute(span, count));
        }

        if (element[ElementType].Symbol is KfxSymbols.List or Table or Image or Rule)
            Add(cell, element, depth);
        else
            Fill(Dress(cell, element), element, depth);
    }

    private IonValue[] PartsOf(IonValue element)
    {
        IonValue text = book.Tree.TextOf(element);
        IEnumerable<IonValue> children = book.Tree.ChildrenOf(element, section, _shown);
        return text.Kind == IonKind.Text ? [text, .. children] : [.. children];
    }

    // The name of an element where links lead to it, its look and its language.
    private KfxSpot Dress(KfxSpot target, IonValue element, string? className = null)
    {
        if (KfxTree.IdOf(element) is { } id && book.TargetsIn(id, section)?.Contains(0) == true && _named.Add(id))
            target.Element.Add(new XAttribute("id", KfxPages.FragmentOf(id, 0)));
        KfxStyle? style = book.StyleOf(element[Style].Symbol);
        SetLook(target.Element, style, target.Language, className);
        KfxStyle own = KfxStyle.Read("", element);
        if (own.Css.Length > 0)
            AddStyle(target.Element, own.Css);
        bool isRightToLeft = own.IsRightToLeft ?? style?.IsRightToLeft ?? target.IsRightToLeft;
        if (isRightToLeft != target.IsRightToLeft)
            SetDirection(target.Element, isRightToLeft);
        return target with { Language = style?.Language ?? target.Language, IsRightToLeft = isRightToLeft };
    }

    private static void SetDirection(XElement target, bool isRightToLeft) =>
        target.SetAttributeValue("dir", isRightToLeft ? "rtl" : "ltr");

    private void SetLook(XElement target, KfxStyle? style, string? around, string? className = null)
    {
        string names = string.Join(
            ' ',
            new[] { className, style is { Css.Length: > 0 } ? style.ClassName : null }.OfType<string>()
        );
        Spend(names.Length);
        if (names.Length > 0)
            target.Add(new XAttribute("class", names));
        if (style?.Language is { } language && language != around)
        {
            Spend(2 * language.Length);
            target.Add(new XAttribute("lang", language), new XAttribute(XNamespace.Xml + "lang", language));
        }
    }

    private void AddStyle(XElement target, string css)
    {
        Spend(css.Length);
        string? before = (string?)target.Attribute("style");
        target.SetAttributeValue("style", before is null ? css : $"{before} {css}");
    }

    private static string DropCap(int lines) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"float: left; font-size: {lines * DropCapScale:0.##}em; line-height: 1; margin-right: 0.05em;"
        );

    private KfxSpot AddLink(KfxSpot parent, string address)
    {
        XElement link = NewLink(address);
        parent.Element.Add(link);
        return parent with { Element = link, Depth = parent.Depth + 1, IsInLink = true };
    }

    private XElement NewLink(string address)
    {
        Spend(ElementCost + address.Length);
        return new XElement(Html + "a", new XAttribute("href", address));
    }

    private KfxSpot AddTo(KfxSpot parent, string name)
    {
        Spend(ElementCost);
        var element = new XElement(Html + name);
        parent.Element.Add(element);
        return parent with { Element = element, Depth = parent.Depth + 1 };
    }

    private void Spend(int length)
    {
        _left -= length;
        if (_left < 0)
            throw new ImageLimitExceededException("A document of the book is longer than the limit.");
    }
}
