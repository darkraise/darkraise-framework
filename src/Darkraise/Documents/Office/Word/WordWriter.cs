using System.Globalization;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>Writes a new Word file.</summary>
internal sealed class WordWriter
{
    private const string Main = "word/document.xml";
    private const string MediaType = "application/vnd.openxmlformats-officedocument.wordprocessingml.";

    private readonly PackageWriter _package;
    private readonly WordStylesWriter _styles = new();
    private readonly WordNumberingWriter _numbering = new();
    private readonly List<WordNote>[] _notes =
    [
        [],
        [],
        [],
    ];
    private readonly HashSet<string> _bookmarks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<WordNote, int> _noteNumbers = [];
    private int _drawings;

    private WordWriter(PackageWriter package) => _package = package;

    internal static void Write(WordDocument document, Stream stream, CancellationToken cancellationToken)
    {
        using var package = new PackageWriter(stream, cancellationToken);
        new WordWriter(package).Write(document);
        package.Finish(document.Properties);
    }

    private void Write(WordDocument document)
    {
        _package.Relate("", "officeDocument", Main);
        List<(string Tag, WordPageText Text, string Path)> pageTexts =
        [
            .. Last(document.Headers).Select((text, i) => ("header", text, $"word/header{i + 1}.xml")),
            .. Last(document.Footers).Select((text, i) => ("footer", text, $"word/footer{i + 1}.xml")),
        ];
        foreach ((string tag, _, string path) in pageTexts)
            _package.Relate(Main, tag, path);
        using (PartWriter xml = Open(Main, "document", "document.main"))
        {
            xml.Start("body");
            new Part(this, xml, Main, true).WriteCell(document.Blocks);
            WriteSection(xml, document.Page, pageTexts);
            xml.End();
        }

        foreach ((string tag, WordPageText text, string path) in pageTexts)
        {
            using PartWriter xml = Open(path, tag == "header" ? "hdr" : "ftr", tag);
            new Part(this, xml, path, false).WriteCell(text.Blocks);
        }

        WriteNotes(WordNoteKind.Footnote, "footnote");
        WriteNotes(WordNoteKind.Endnote, "endnote");
        WriteNotes(WordNoteKind.Comment, "comment");
        _package.Relate(Main, "styles", "word/styles.xml");
        using (PartWriter xml = Open("word/styles.xml", "styles", "styles"))
            _styles.Write(xml);
        if (!_numbering.IsEmpty)
        {
            _package.Relate(Main, "numbering", "word/numbering.xml");
            using PartWriter xml = Open("word/numbering.xml", "numbering", "numbering");
            _numbering.Write(xml);
        }

        _package.Relate(Main, "settings", "word/settings.xml");
        using PartWriter settings = Open("word/settings.xml", "settings", "settings");
        if (pageTexts.Exists(one => one.Text.Pages is WordPages.Even))
            settings.Value("evenAndOddHeaders");
        settings.Start("compat");
        settings
            .Start("compatSetting")
            .Set("w:name", "compatibilityMode")
            .Set("w:uri", "http://schemas.microsoft.com/office/word")
            .Set("w:val", "15")
            .End();
        settings.End();
    }

    // The one section of the new document takes one text for each kind of pages.
    private static IEnumerable<WordPageText> Last(IEnumerable<WordPageText> texts) =>
        texts.Reverse().DistinctBy(text => text.Pages);

    private PartWriter Open(string path, string root, string type) =>
        _package.OpenXml(
            path,
            $"{MediaType}{type}+xml",
            $"w:{root}",
            OfficeNamespaces.Word,
            ("r", OfficeNamespaces.Relations),
            ("wp", OfficeNamespaces.WordDrawing),
            ("a", OfficeNamespaces.Drawing),
            ("pic", OfficeNamespaces.Picture)
        );

    private void WriteSection(PartWriter xml, WordPage page, List<(string Tag, WordPageText Text, string Path)> pageTexts)
    {
        xml.Start("sectPr");
        foreach ((string tag, WordPageText text, string path) in pageTexts)
            xml.Start($"{tag}Reference")
                .Set(
                    "w:type",
                    text.Pages switch
                    {
                        WordPages.First => "first",
                        WordPages.Even => "even",
                        _ => "default",
                    }
                )
                .Set("r:id", _package.Relate(Main, tag, path))
                .End();
        xml.Start("pgSz").Set("w:w", Twips(page.Width)).Set("w:h", Twips(page.Height));
        if (page.Width > page.Height)
            xml.Set("w:orient", "landscape");
        xml.End();
        xml.Start("pgMar")
            .Set("w:top", Twips(page.Top))
            .Set("w:right", Twips(page.Right))
            .Set("w:bottom", Twips(page.Bottom))
            .Set("w:left", Twips(page.Left))
            .Set("w:header", Twips(page.Top / 2))
            .Set("w:footer", Twips(page.Bottom / 2))
            .Set("w:gutter", 0)
            .End();
        if (pageTexts.Exists(one => one.Text.Pages is WordPages.First))
            xml.Value("titlePg");
        xml.End();
    }

    private static long Twips(double points) => (long)Math.Round(Math.Clamp(points, 0, 1584) * 20);

    private void WriteNotes(WordNoteKind kind, string tag)
    {
        List<WordNote> notes = _notes[(int)kind];
        if (notes.Count == 0)
            return;
        string path = $"word/{tag}s.xml";
        _package.Relate(Main, $"{tag}s", path);
        using PartWriter xml = Open(path, $"{tag}s", $"{tag}s");
        if (kind is not WordNoteKind.Comment)
        {
            // The lines above the notes, which the program asks for.
            WriteLine(-1, "separator");
            WriteLine(0, "continuationSeparator");
        }

        for (int i = 0; i < notes.Count; i++)
        {
            WordNote note = notes[i];
            xml.Start(tag).Set("w:id", i + 1);
            if (kind is WordNoteKind.Comment)
                xml.Set("w:author", note.Author ?? "")
                    .Set("w:date", note.Date?.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            new Part(this, xml, path, kind is not WordNoteKind.Comment).WriteCell(
                note.Blocks,
                kind is WordNoteKind.Comment ? null : $"{tag}Ref"
            );
            xml.End();
        }

        void WriteLine(int id, string line) =>
            xml.Start(tag).Set("w:type", line).Set("w:id", id).Start("p").Start("r").Value(line).End().End().End();
    }

    private int NumberOf(WordNote note)
    {
        List<WordNote> notes = _notes[(int)note.Kind];
        if (!_noteNumbers.TryGetValue(note, out int number))
        {
            notes.Add(note);
            _noteNumbers[note] = number = notes.Count;
        }

        return number;
    }

    /// <summary>Writes the blocks of one part.</summary>
    private sealed class Part(WordWriter writer, PartWriter xml, string path, bool takesComments)
    {
        internal void WriteBlocks(IList<WordBlock> blocks)
        {
            foreach (WordBlock block in blocks)
            {
                if (block is WordTable table)
                    WriteTable(table);
                else
                    WriteParagraph((WordParagraph)block, null);
            }
        }

        /// <summary>Writes the content of the body, a cell, a header or a note, which must end with a paragraph.</summary>
        // The mark is the element that shows the number of a note at its start.
        internal void WriteCell(IList<WordBlock> blocks, string? mark = null)
        {
            if (mark is not null)
            {
                WriteParagraph(blocks.Count > 0 ? blocks[0] as WordParagraph ?? new WordParagraph() : new WordParagraph(), mark);
                blocks = [.. blocks.Skip(blocks.Count > 0 && blocks[0] is WordParagraph ? 1 : 0)];
                if (blocks.Count == 0)
                    return;
            }

            WriteBlocks(blocks);
            if (blocks.Count == 0 || blocks[^1] is WordTable)
                xml.Value("p");
        }

        private void WriteParagraph(WordParagraph paragraph, string? mark)
        {
            xml.Start("p").Start("pPr");
            string? style =
                paragraph.Style ?? (paragraph.HeadingLevel is > 0 and <= 9 ? $"heading {paragraph.HeadingLevel}" : null);
            if (style is not null)
                xml.Value("pStyle", writer._styles.IdOf(style, WordStylesWriter.Paragraph));
            if (paragraph.StartsPage)
                xml.Value("pageBreakBefore");
            if (paragraph.ListItem is { } item)
                xml.Start("numPr")
                    .Value("ilvl", Math.Clamp(item.Level, 0, 8))
                    .Value("numId", writer._numbering.NumberOf(item))
                    .End();
            if (paragraph.IsRightToLeft)
                xml.Value("bidi");
            if (paragraph.Alignment is not WordAlignment.Start)
                xml.Value(
                    "jc",
                    paragraph.Alignment switch
                    {
                        WordAlignment.Center => "center",
                        WordAlignment.End => "right",
                        _ => "both",
                    }
                );
            if (paragraph.HeadingLevel is > 0 and <= 9 && WordStyles.LevelOfName(style) != paragraph.HeadingLevel)
                xml.Value("outlineLvl", paragraph.HeadingLevel - 1);
            xml.End();

            foreach (string name in paragraph.Bookmarks)
            {
                // A name may be there once.
                if (!writer._bookmarks.Add(name))
                    continue;
                xml.Start("bookmarkStart").Set("w:id", writer._bookmarks.Count).Set("w:name", name).End();
                xml.Start("bookmarkEnd").Set("w:id", writer._bookmarks.Count).End();
            }

            if (mark is not null)
                xml.Start("r").Start("rPr").Value("vertAlign", "superscript").End().Value(mark).End();
            WriteInlines(paragraph.Inlines);
            xml.End();
        }

        private void WriteInlines(IList<WordInline> inlines)
        {
            string? link = null;
            bool isLinked = false;
            foreach (WordInline inline in inlines)
            {
                if (inline.Link != link)
                {
                    if (isLinked)
                        xml.End();
                    link = inline.Link;
                    isLinked = BeginLink(link);
                }

                WriteInline(inline);
            }

            if (isLinked)
                xml.End();
        }

        private bool BeginLink(string? link)
        {
            if (link is not { Length: > 0 })
                return false;
            if (link[0] == '#')
            {
                xml.Start("hyperlink").Set("w:anchor", link[1..]);
                return true;
            }

            if (OfficeAddress.Clean(link) is not { } address)
                return false;
            xml.Start("hyperlink").Set("r:id", writer._package.Relate(path, "hyperlink", address, isExternal: true));
            return true;
        }

        private void WriteInline(WordInline inline)
        {
            switch (inline)
            {
                case WordText { Text.Length: > 0 } text:
                    xml.Start("r");
                    WriteLook(text);
                    WriteText(text.Text);
                    xml.End();
                    break;
                case WordBreak end:
                    xml.Start("r").Start("br");
                    if (end.Kind is not WordBreakKind.Line)
                        xml.Set("w:type", end.Kind is WordBreakKind.Page ? "page" : "column");
                    xml.End().End();
                    break;
                case WordPicture picture:
                    WritePicture(picture);
                    break;
                // Notes cannot have notes, but they can have comments.
                case WordNoteMark { Note: var note } when note.Kind is WordNoteKind.Comment ? takesComments : path == Main:
                    string tag = note.Kind switch
                    {
                        WordNoteKind.Footnote => "footnoteReference",
                        WordNoteKind.Endnote => "endnoteReference",
                        _ => "commentReference",
                    };
                    xml.Start("r");
                    if (note.Kind is not WordNoteKind.Comment)
                        xml.Start("rPr").Value("vertAlign", "superscript").End();
                    xml.Start(tag).Set("w:id", writer.NumberOf(note)).End().End();
                    break;
            }
        }

        private void WriteText(string text)
        {
            text = text.ReplaceLineEndings("\n");
            for (int at = 0; at < text.Length; )
            {
                int end = text.AsSpan(at).IndexOfAny('\t', '\n');
                end = end < 0 ? text.Length : at + end;
                if (end > at)
                    xml.Start("t").Set("xml:space", "preserve").Text(text[at..end]).End();
                if (end < text.Length)
                    xml.Value(text[end] == '\t' ? "tab" : "br");
                at = end + 1;
            }
        }

        private void WriteLook(WordText text)
        {
            xml.Start("rPr");
            if (text.Style is not null)
                xml.Value("rStyle", writer._styles.IdOf(text.Style, WordStylesWriter.Text));
            if (text.Font is not null)
                xml.Start("rFonts")
                    .Set("w:ascii", text.Font)
                    .Set("w:hAnsi", text.Font)
                    .Set("w:eastAsia", text.Font)
                    .Set("w:cs", text.Font)
                    .End();
            Switch("b", text.IsBold);
            Switch("bCs", text.IsBold);
            Switch("i", text.IsItalic);
            Switch("iCs", text.IsItalic);
            Switch("caps", text.IsCapitals);
            Switch("smallCaps", text.IsSmallCapitals && !text.IsCapitals);
            Switch("strike", text.IsStruck);
            Switch("vanish", text.IsHidden);
            if (Color(text.Color) is { } color)
                xml.Value("color", color);
            if (text.Size is { } size)
                xml.Value("sz", (long)Math.Round(size * 2)).Value("szCs", (long)Math.Round(size * 2));
            if (text.IsUnderlined)
                xml.Value("u", "single");
            if (Color(text.Highlight) is { } highlight)
                xml.Start("shd").Set("w:val", "clear").Set("w:color", "auto").Set("w:fill", highlight).End();
            if (text.Position is not WordPosition.Normal)
                xml.Value("vertAlign", text.Position is WordPosition.Superscript ? "superscript" : "subscript");
            xml.End();

            void Switch(string name, bool isSet)
            {
                if (isSet)
                    xml.Value(name);
            }
        }

        private static string? Color(string? color) =>
            color is { Length: 6 } && color.All(char.IsAsciiHexDigit) ? color.ToUpperInvariant() : null;

        private void WritePicture(WordPicture picture)
        {
            string id = writer._package.AddImage("word/media", path, picture.Image);
            (long width, long height) = (Units(picture.Width), Units(picture.Height));
            int number = ++writer._drawings;
            xml.Start("r").Start("drawing").Start("wp:inline");
            xml.Start("wp:extent").Set("cx", width).Set("cy", height).End();
            xml.Start("wp:docPr").Set("id", number).Set("name", $"Picture {number}").Set("descr", picture.Description).End();
            xml.Start("a:graphic").Start("a:graphicData").Set("uri", OfficeNamespaces.Picture).Start("pic:pic");
            xml.Start("pic:nvPicPr");
            xml.Start("pic:cNvPr").Set("id", number).Set("name", $"Picture {number}").End().Start("pic:cNvPicPr").End().End();
            xml.Start("pic:blipFill").Start("a:blip").Set(picture.Address is null ? "r:embed" : "r:link", id).End();
            xml.Start("a:stretch").Start("a:fillRect").End().End().End();
            xml.Start("pic:spPr").Start("a:xfrm").Start("a:off").Set("x", 0).Set("y", 0).End();
            xml.Start("a:ext").Set("cx", width).Set("cy", height).End().End();
            xml.Start("a:prstGeom").Set("prst", "rect").Start("a:avLst").End().End().End();
            xml.End().End().End().End().End().End();
        }

        // Of a picture without a size an inch is shown.
        private static long Units(double points) => (long)(points > 0 ? Math.Min(points, 1e6) * 12700 : 914400);

        private void WriteTable(WordTable table)
        {
            OfficeGrid<WordCell> grid = OfficeGrid<WordCell>.Of(
                table.Rows.Select(row => (row.Cells, row.SkippedColumns)),
                cell => (cell.ColumnSpan, cell.RowSpan)
            );
            xml.Start("tbl").Start("tblPr");
            xml.Value("tblStyle", writer._styles.IdOf(table.Style ?? "Table Grid", WordStylesWriter.Table));
            if (table.IsRightToLeft)
                xml.Value("bidiVisual");
            xml.Start("tblW").Set("w:w", 0).Set("w:type", "auto").End().End();
            xml.Start("tblGrid");
            for (int i = 0; i < grid.Columns; i++)
                xml.Start("gridCol").Set("w:w", 9000 / Math.Max(grid.Columns, 1)).End();
            xml.End();
            for (int i = 0; i < grid.Rows.Count; i++)
                WriteRow(table.Rows[i], grid.Rows[i], grid.Columns);
            xml.End();
        }

        private void WriteRow(WordRow row, List<OfficeGrid<WordCell>.Place> places, int columns)
        {
            xml.Start("tr").Start("trPr");
            int first = places.Count > 0 ? places[0].Column : 0,
                end = places.Count > 0 ? places[^1].End : 0;
            if (first > 0)
                xml.Value("gridBefore", first);
            if (end < columns && places.Count > 0)
                xml.Value("gridAfter", columns - end);
            if (row.IsHeader)
                xml.Value("tblHeader");
            xml.End();
            int column = first;
            foreach (OfficeGrid<WordCell>.Place place in places)
            {
                // A cell stands behind the one before it, so a gap needs a cell of its own.
                if (place.Column > column)
                {
                    StartCell(place.Column - column);
                    xml.End().Value("p").End();
                }

                column = place.End;
                StartCell(place.Width);
                if (place.Cell.RowSpan > 1)
                    xml.Value("vMerge", place.IsContinued ? "continue" : "restart");
                xml.End();
                WriteCell(place.IsContinued ? [] : place.Cell.Blocks);
                xml.End();
            }

            // A row must have a cell.
            if (places.Count == 0)
                xml.Start("tc").Value("p").End();
            xml.End();
        }

        private void StartCell(int width)
        {
            xml.Start("tc").Start("tcPr").Start("tcW").Set("w:w", 0).Set("w:type", "auto").End();
            if (width > 1)
                xml.Value("gridSpan", width);
        }
    }
}
