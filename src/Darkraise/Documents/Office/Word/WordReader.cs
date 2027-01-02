using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>Reads the blocks of a part of a document: its body, a header, or the notes.</summary>
/// <remarks>
/// Changes that were tracked are taken as accepted. The result of a field stands for the field. Text boxes follow the paragraph
/// they are anchored in.
/// </remarks>
internal sealed class WordReader
{
    // As many as HTML allows, and more than Word has columns.
    private const int MaxSpan = 1000;
    private const double TwipsPerPoint = 20;

    private readonly OfficePackage _package;
    private readonly WordContext _context;
    private readonly Dictionary<string, Relationship> _relationships;
    private readonly List<string> _bookmarks = [];
    private readonly List<WordField> _fields = [];
    private List<WordBlock> _boxes = [];

    internal WordReader(OfficePackage package, WordContext context, string path)
    {
        _package = package;
        _context = context;
        _relationships = package.RelationshipsById(path);
    }

    internal void ReadBlocks(PartReader xml, IList<WordBlock> blocks)
    {
        WordParagraph? joined = null;
        ReadBlocks(xml, blocks, ref joined);
        if (joined is { Inlines.Count: > 0 })
            blocks.Add(joined);
    }

    private void ReadBlocks(PartReader xml, IList<WordBlock> blocks, ref WordParagraph? joined)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
            ReadBlock(xml, blocks, ref joined);
    }

    private void ReadBlock(PartReader xml, IList<WordBlock> blocks, ref WordParagraph? joined)
    {
        switch (xml.Name)
        {
            case "p":
                ReadParagraph(xml, blocks, ref joined);
                break;
            case "tbl":
                blocks.Add(ReadTable(xml));
                break;
            case "sectPr":
                ReadSection(xml);
                break;
            case "bookmarkStart":
                ReadBookmark(xml);
                break;
            case "sdt" or "sdtContent" or "customXml" or "ins" or "moveTo":
            case "AlternateContent" when xml.MoveToAlternative():
                ReadBlocks(xml, blocks, ref joined);
                break;
        }
    }

    private void ReadParagraph(PartReader xml, IList<WordBlock> blocks, ref WordParagraph? joined)
    {
        _package.Count();
        List<WordBlock> outer = _boxes;
        _boxes = [];
        WordParagraph paragraph = joined ?? new WordParagraph();
        var inlines = new WordInlineWriter(paragraph.Inlines, _package);

        ParagraphLook look = new();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "pPr")
                look = ParagraphLook.Read(xml, ReadSection);
            else
                ReadInline(xml, inlines, null);
        }

        inlines.End();
        foreach (string name in _bookmarks)
            paragraph.Bookmarks.Add(name);
        _bookmarks.Clear();
        if (look.IsJoined)
            joined = paragraph;
        else
        {
            joined = null;
            Finish(paragraph, look);
            blocks.Add(paragraph);
        }

        foreach (WordBlock box in _boxes)
            blocks.Add(box);
        _boxes = outer;
    }

    private void Finish(WordParagraph paragraph, ParagraphLook look)
    {
        WordStyles styles = _context.Styles;
        paragraph.Style = styles.NameOf(look.Style);
        paragraph.HeadingLevel = look.OutlineLevel is { } outline
            ? outline is >= 0 and < 9
                ? outline + 1
                : 0
            : styles.HeadingLevel(look.Style);
        paragraph.Alignment =
            look.Alignment ?? styles.Find(look.Style, style => style.Paragraph.Alignment) ?? WordAlignment.Start;
        paragraph.IsRightToLeft = look.IsRightToLeft ?? styles.Find(look.Style, style => style.Paragraph.IsRightToLeft) ?? false;
        paragraph.StartsPage = look.StartsPage ?? styles.Find(look.Style, style => style.Paragraph.StartsPage) ?? false;
        int list = look.List ?? styles.Find(look.Style, style => style.Paragraph.List) ?? 0;
        if (list == 0)
            return;
        paragraph.ListItem = _context.Numbering.Next(
            list,
            look.Level ?? styles.Find(look.Style, style => style.Paragraph.Level),
            look.Style,
            styles
        );
        _package.CountText(paragraph.ListItem?.Label.Length ?? 0);
    }

    private void ReadBookmark(PartReader xml)
    {
        // Those with a line before them are made by the program, but tables of contents use them.
        if (xml.Get("name") is { Length: > 0 } name && name != "_GoBack")
        {
            _package.Count();
            _bookmarks.Add(name);
        }
    }

    private void ReadInlines(PartReader xml, WordInlineWriter inlines, string? link)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
            ReadInline(xml, inlines, link);
    }

    private void ReadInline(PartReader xml, WordInlineWriter inlines, string? link)
    {
        switch (xml.Name)
        {
            case "r" when xml.Space is OfficeNamespace.Word:
                ReadRun(xml, inlines, link);
                break;
            case "hyperlink":
                ReadInlines(xml, inlines, AddressOf(xml) ?? link);
                break;
            case "fldSimple":
                ReadInlines(xml, inlines, WordField.LinkOf(xml.Get("instr") ?? "") ?? link);
                break;
            case "bookmarkStart":
                ReadBookmark(xml);
                break;
            case "oMath" or "oMathPara":
                ReadFormula(xml, inlines, link);
                break;
            case "ins" or "moveTo" or "smartTag" or "sdt" or "sdtContent" or "customXml" or "dir" or "bdo":
            case "AlternateContent" when xml.MoveToAlternative():
                ReadInlines(xml, inlines, link);
                break;
        }
    }

    private string? AddressOf(PartReader xml)
    {
        string? target =
            xml.GetRelation("id") is { } id && _relationships.TryGetValue(id, out Relationship? relationship)
                ? relationship.Target
                : null;
        return _package.AddressAt(target, xml.Get("anchor"));
    }

    // The letters of a formula in their order.
    private static void ReadFormula(PartReader xml, WordInlineWriter inlines, string? link)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name == "t")
                inlines.Add(new WordText(xml.ReadText()) { Link = link });
            else
                ReadFormula(xml, inlines, link);
        }
    }

    private void ReadRun(PartReader xml, WordInlineWriter inlines, string? link)
    {
        var look = new WordText("");
        ReadRun(xml, inlines, link, ref look);
    }

    private void ReadRun(PartReader xml, WordInlineWriter inlines, string? link, ref WordText look)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "rPr":
                    TextLook read = TextLook.Read(xml);
                    look = read.Over(_context.Styles.LookOf(read.Style)).Apply("", _context.Styles.NameOf(read.Style));
                    break;
                case "fldChar":
                    ReadFieldMark(xml.Get("fldCharType"));
                    break;
                case "instrText":
                    if (_fields.Count > 0)
                        _fields[^1].Code.Append(xml.ReadText());
                    break;
                default:
                    if (_fields.TrueForAll(field => field.IsInResult))
                        ReadContent(xml, inlines, _fields.FindLast(field => field.Link is not null)?.Link ?? link, ref look);
                    break;
            }
        }
    }

    private void ReadFieldMark(string? type)
    {
        if (type == "begin" && _fields.Count < WordField.MaxNested)
            _fields.Add(new WordField());
        else if (type == "separate" && _fields.Count > 0)
            _fields[^1].BeginResult();
        else if (type == "end" && _fields.Count > 0)
            _fields.RemoveAt(_fields.Count - 1);
    }

    private void ReadContent(PartReader xml, WordInlineWriter inlines, string? link, ref WordText look)
    {
        switch (xml.Name)
        {
            case "t":
                AddText(xml.ReadText().Replace('\n', ' '), look);
                break;
            case "tab" or "ptab":
                AddText("\t", look);
                break;
            case "noBreakHyphen":
                AddText("\u2011", look);
                break;
            case "softHyphen":
                AddText("\u00AD", look);
                break;
            case "sym":
                ReadSymbol(xml.Get("char"), xml.Get("font"), look);
                break;
            case "cr":
                Add(new WordBreak());
                break;
            case "br":
                Add(
                    new WordBreak(
                        xml.Get("type") switch
                        {
                            "page" => WordBreakKind.Page,
                            "column" => WordBreakKind.Column,
                            _ => WordBreakKind.Line,
                        }
                    )
                );
                break;
            case "footnoteReference":
                AddNote(WordNoteKind.Footnote);
                break;
            case "endnoteReference":
                AddNote(WordNoteKind.Endnote);
                break;
            case "commentReference":
                AddNote(WordNoteKind.Comment);
                break;
            case "drawing" or "pict" or "object":
                ReadDrawing(xml, inlines, link);
                break;
            case "ruby":
                int depth = xml.Depth;
                while (xml.NextChild(depth))
                {
                    if (xml.Name == "rubyBase")
                        ReadInlines(xml, inlines, link);
                }

                break;
            case "AlternateContent" when xml.MoveToAlternative():
                ReadRun(xml, inlines, link, ref look);
                break;
        }

        void AddText(string text, WordText like)
        {
            WordText added = like.With(text);
            added.Link = link;
            inlines.Add(added);
        }

        void Add(WordInline inline)
        {
            inline.Link = link;
            inlines.Add(inline);
        }

        void AddNote(WordNoteKind kind)
        {
            if (xml.Get("id") is { } id)
                Add(new WordNoteMark(_context.Mark(kind, id)));
        }

        void ReadSymbol(string? code, string? font, WordText like)
        {
            if (
                !ushort.TryParse(code, System.Globalization.NumberStyles.HexNumber, null, out ushort letter)
                || char.IsSurrogate((char)letter)
            )
                return;
            WordText symbol = like.With(((char)letter).ToString());
            symbol.Font = font ?? like.Font;
            Add(symbol);
        }
    }

    private void ReadDrawing(PartReader xml, WordInlineWriter inlines, string? link)
    {
        var drawing = new WordDrawing();
        ReadShapes(xml, drawing);
        foreach (WordPicture picture in drawing.Finish())
        {
            picture.Link = drawing.Link ?? link;
            inlines.Add(picture);
        }
    }

    private void ReadShapes(PartReader xml, WordDrawing drawing)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "txbxContent":
                    ReadBox(xml);
                    break;
                case "blip":
                    drawing.Add(Find("embed") ?? Find("link"));
                    break;
                case "imagedata":
                    drawing.Add(Find("id") ?? Find("pict"));
                    break;
                case "hlinkClick":
                    drawing.Link ??= AddressOf(xml);
                    break;
                case "AlternateContent" when !xml.MoveToAlternative():
                    break;
                default:
                    drawing.Describe(xml);
                    ReadShapes(xml, drawing);
                    break;
            }
        }

        OfficeImage? Find(string name) =>
            xml.GetRelation(name) is { } id ? OfficeImage.From(_package, _relationships.GetValueOrDefault(id)) : null;
    }

    private void ReadBox(PartReader xml)
    {
        // A box has fields and boxes of its own.
        List<WordBlock> outer = _boxes;
        WordField[] fields = [.. _fields];
        _fields.Clear();
        _boxes = [];
        ReadBlocks(xml, outer);
        outer.AddRange(_boxes);
        _boxes = outer;
        _fields.Clear();
        _fields.AddRange(fields);
    }

    private WordTable ReadTable(PartReader xml)
    {
        _package.Count();
        var table = new WordTable();
        ReadRows(xml, table, []);
        return table;
    }

    // The open cells may go on in the next row; they are found by the columns they begin in.
    private Dictionary<int, WordCell> ReadRows(PartReader xml, WordTable table, Dictionary<int, WordCell> open)
    {
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "tblPr":
                    int inner = xml.Depth;
                    while (xml.NextChild(inner))
                    {
                        if (xml.Name == "tblStyle")
                            table.Style = _context.Styles.NameOf(xml.Get("val"));
                        else if (xml.Name == "bidiVisual")
                            table.IsRightToLeft = xml.GetSwitch("val", true);
                    }

                    break;
                case "tr":
                    open = ReadRow(xml, table, open);
                    break;
                case "bookmarkStart":
                    ReadBookmark(xml);
                    break;
                case "sdt" or "sdtContent" or "customXml" or "ins" or "moveTo":
                case "AlternateContent" when xml.MoveToAlternative():
                    open = ReadRows(xml, table, open);
                    break;
            }
        }

        return open;
    }

    private Dictionary<int, WordCell> ReadRow(PartReader xml, WordTable table, Dictionary<int, WordCell> open)
    {
        _package.Count();
        var row = new WordRow();
        var next = new Dictionary<int, WordCell>();
        int column = 0;
        bool isDeleted = false;
        ReadCells();
        if (isDeleted)
            return open;
        table.Rows.Add(row);
        return next;

        void ReadCells()
        {
            int depth = xml.Depth;
            while (xml.NextChild(depth))
            {
                switch (xml.Name)
                {
                    case "trPr":
                        ReadProperties();
                        break;
                    case "tc":
                        ReadCell(xml, row, ref column, open, next);
                        break;
                    case "bookmarkStart":
                        ReadBookmark(xml);
                        break;
                    case "sdt" or "sdtContent" or "customXml":
                    case "AlternateContent" when xml.MoveToAlternative():
                        ReadCells();
                        break;
                }
            }
        }

        void ReadProperties()
        {
            int depth = xml.Depth;
            while (xml.NextChild(depth))
            {
                if (xml.Name == "gridBefore")
                    row.SkippedColumns = column = Math.Clamp(xml.GetNumber("val") ?? 0, 0, MaxSpan);
                else if (xml.Name == "tblHeader")
                    row.IsHeader = xml.GetSwitch("val", true);
                else
                    isDeleted |= xml.Name == "del";
            }
        }
    }

    private void ReadCell(
        PartReader xml,
        WordRow row,
        ref int column,
        Dictionary<int, WordCell> open,
        Dictionary<int, WordCell> next
    )
    {
        _package.Count();
        var cell = new WordCell();
        string? merge = null;
        bool isContinued = false;
        WordParagraph? joined = null;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "tcPr")
            {
                ReadBlock(xml, cell.Blocks, ref joined);
                continue;
            }

            int inner = xml.Depth;
            while (xml.NextChild(inner))
            {
                if (xml.Name == "gridSpan")
                    cell.ColumnSpan = Math.Clamp(xml.GetNumber("val") ?? 1, 1, MaxSpan);
                else if (xml.Name == "vMerge")
                    merge = xml.Get("val") ?? "continue";
                else if (xml.Name == "hMerge")
                    isContinued = (xml.Get("val") ?? "continue") == "continue";
            }
        }

        if (joined is { Inlines.Count: > 0 })
            cell.Blocks.Add(joined);
        int at = column;
        column = Math.Min(column + cell.ColumnSpan, 1 << 20);
        if (isContinued && row.Cells.Count > 0)
            row.Cells[^1].ColumnSpan = Math.Min(row.Cells[^1].ColumnSpan + cell.ColumnSpan, MaxSpan);
        else if (merge == "continue" && open.TryGetValue(at, out WordCell? above))
        {
            above.RowSpan++;
            next[at] = above;
        }
        else
        {
            row.Cells.Add(cell);
            if (merge is not null)
                next[at] = cell;
        }
    }

    private void ReadSection(PartReader xml)
    {
        WordPage page = _context.Page;
        var texts = new List<(bool IsHeader, string Path, string? Pages)>();
        bool hasFirst = false;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "headerReference" or "footerReference":
                    if (
                        xml.GetRelation("id") is { } id
                        && _relationships.TryGetValue(id, out Relationship? relationship)
                        && !relationship.IsExternal
                    )
                        texts.Add((xml.Name == "headerReference", relationship.Target, xml.Get("type")));
                    break;
                case "titlePg":
                    hasFirst = xml.GetSwitch("val", true);
                    break;
                case "pgSz":
                    page = page with { Width = Points("w", page.Width), Height = Points("h", page.Height) };
                    break;
                case "pgMar":
                    page = page with
                    {
                        Left = Points("left", page.Left),
                        Top = Points("top", page.Top),
                        Right = Points("right", page.Right),
                        Bottom = Points("bottom", page.Bottom),
                    };
                    break;
            }
        }

        _context.Page = page;
        foreach ((bool isHeader, string path, string? pages) in texts)
        {
            // The program keeps those that are switched off.
            if (pages != "first" || hasFirst)
                _context.AddPageText(isHeader, path, pages);
        }

        double Points(string name, double missing) => xml.GetPoints(name, TwipsPerPoint) ?? missing;
    }
}
