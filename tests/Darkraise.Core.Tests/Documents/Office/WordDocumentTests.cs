using System.Diagnostics;
using Darkraise.Documents.Office;
using Darkraise.Documents.Office.Word;
using static Darkraise.Tests.Documents.Office.OfficeArchive;

namespace Darkraise.Tests.Documents.Office;

public sealed class WordDocumentTests
{
    private static WordDocument Open(string body, params (string, string)[] others) =>
        WordDocument.Open(Source(MakeWord(body, others)));

    private static string P(string runs, string settings = "") => $"<w:p><w:pPr>{settings}</w:pPr>{runs}</w:p>";

    private static string R(string text, string look = "") =>
        $"<w:r><w:rPr>{look}</w:rPr><w:t xml:space=\"preserve\">{text}</w:t></w:r>";

    [Fact]
    public void A_document_comes_back_as_it_was_saved()
    {
        using var document = new WordDocument { Properties = new OfficeProperties { Title = "Made" } };
        document.Page = document.Page with { Width = 300, Height = 400 };
        document.Blocks.Add(new WordParagraph("Heading") { HeadingLevel = 1, Bookmarks = { "top" } });
        var note = new WordNote(WordNoteKind.Footnote, "Below");
        document.Blocks.Add(
            new WordParagraph
            {
                Alignment = WordAlignment.Center,
                Inlines =
                {
                    new WordText("bold")
                    {
                        IsBold = true,
                        Size = 13.5,
                        Color = "FF0000",
                        Font = "Arial",
                    },
                    new WordBreak(),
                    new WordText(" link") { Link = "https://example.com/", IsItalic = true },
                    new WordNoteMark(note),
                    new WordPicture(OfficeArchive.Png, 30, 40) { Description = "dot" },
                },
            }
        );
        document.Blocks.Add(new WordParagraph("first") { ListItem = new WordListItem(1, 0, true) });
        document.Blocks.Add(new WordParagraph("inner") { ListItem = new WordListItem(1, 1, false) });
        document.Blocks.Add(new WordParagraph("second") { ListItem = new WordListItem(1, 0, true) });
        var table = new WordTable();
        table.Rows.Add(new WordRow("a", "b") { IsHeader = true });
        table.Rows.Add(
            new WordRow
            {
                Cells =
                {
                    new WordCell("c") { RowSpan = 2 },
                    new WordCell("d"),
                },
            }
        );
        table.Rows.Add(new WordRow("e"));
        document.Blocks.Add(table);
        document.Headers.Add(new WordPageText { Blocks = { new WordParagraph("Above") } });

        byte[] file = OfficeArchive.Save(document.Save);
        Assert.Equal(file, OfficeArchive.Save(document.Save));
        using WordDocument read = WordDocument.Open(Source(file));

        Assert.Equal(("Made", 300.0, 400.0), (read.Properties.Title, read.Page.Width, read.Page.Height));
        Assert.Equal("Above", ((WordParagraph)Assert.Single(read.Headers).Blocks[0]).Text);
        var heading = (WordParagraph)read.Blocks[0];
        Assert.Equal((1, "Heading", "top"), (heading.HeadingLevel, heading.Text, Assert.Single(heading.Bookmarks)));
        var paragraph = (WordParagraph)read.Blocks[1];
        Assert.Equal(WordAlignment.Center, paragraph.Alignment);
        var bold = (WordText)paragraph.Inlines[0];
        Assert.Equal((true, 13.5, "FF0000", "Arial"), (bold.IsBold, bold.Size, bold.Color, bold.Font));
        Assert.IsType<WordBreak>(paragraph.Inlines[1]);
        Assert.Equal("https://example.com/", paragraph.Inlines[2].Link);
        Assert.Equal("Below", ((WordParagraph)((WordNoteMark)paragraph.Inlines[3]).Note.Blocks[0]).Text);
        var picture = (WordPicture)paragraph.Inlines[4];
        Assert.Equal(("image/png", "dot", 30.0, 40.0), (picture.MediaType, picture.Description, picture.Width, picture.Height));
        Assert.Equal(OfficeArchive.Png, picture.ReadBytes());
        WordListItem[] items = [.. read.Blocks.Skip(2).Take(3).Select(block => ((WordParagraph)block).ListItem!)];
        Assert.Equal(
            [(0, 1, true), (1, 1, false), (0, 2, true)],
            items.Select(item => (item.Level, item.Number, item.IsOrdered))
        );
        WordRow[] rows = [.. ((WordTable)read.Blocks[5]).Rows];
        Assert.True(rows[0].IsHeader);
        Assert.Equal([2, 2, 1], rows.Select(row => row.Cells.Count));
        Assert.Equal(2, rows[1].Cells[0].RowSpan);
        // Programs want a paragraph after a table that ends the document.
        Assert.IsType<WordParagraph>(read.Blocks[^1]);
    }

    [Fact]
    public void Looks_come_from_styles_and_lists_are_counted()
    {
        using WordDocument document = Open(
            P(R("a"), "<w:pStyle w:val=\"H\"/>")
                + P(
                    R("one", "<w:rStyle w:val=\"S\"/>") + R("two", "<w:rStyle w:val=\"S\"/><w:b w:val=\"0\"/>"),
                    "<w:pStyle w:val=\"S\"/>"
                )
                + P(R("i"), "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"5\"/></w:numPr>")
                + P(R("ii"), "<w:numPr><w:ilvl w:val=\"1\"/><w:numId w:val=\"5\"/></w:numPr>")
                + P(R("iii"), "<w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"5\"/></w:numPr>"),
            Relate("word/document.xml", ("styles", "styles.xml"), ("numbering", "numbering.xml")),
            (
                "word/styles.xml",
                $"<w:styles {Word}><w:style w:type=\"paragraph\" w:styleId=\"B\"><w:name w:val=\"Base\"/><w:rPr><w:b/></w:rPr></w:style>"
                    + "<w:style w:type=\"paragraph\" w:styleId=\"S\"><w:name w:val=\"Strong\"/><w:basedOn w:val=\"B\"/></w:style>"
                    + "<w:style w:type=\"paragraph\" w:styleId=\"H\"><w:name w:val=\"heading 2\"/><w:pPr><w:outlineLvl w:val=\"1\"/>"
                    + "</w:pPr></w:style></w:styles>"
            ),
            (
                "word/numbering.xml",
                $"<w:numbering {Word}><w:abstractNum w:abstractNumId=\"1\">"
                    + "<w:lvl w:ilvl=\"0\"><w:start w:val=\"3\"/><w:numFmt w:val=\"upperRoman\"/><w:lvlText w:val=\"%1)\"/></w:lvl>"
                    + "<w:lvl w:ilvl=\"1\"><w:start w:val=\"1\"/><w:numFmt w:val=\"lowerLetter\"/><w:lvlText w:val=\"%1.%2\"/></w:lvl>"
                    + "</w:abstractNum><w:num w:numId=\"5\"><w:abstractNumId w:val=\"1\"/></w:num></w:numbering>"
            )
        );

        WordParagraph[] paragraphs = [.. document.Blocks.Cast<WordParagraph>()];
        Assert.Equal(2, paragraphs[0].HeadingLevel);
        Assert.Equal([true, false], paragraphs[1].Inlines.Cast<WordText>().Select(text => text.IsBold));
        Assert.Equal("Strong", paragraphs[1].Style);
        Assert.Equal(["III)", "III.a", "IV)"], paragraphs.Skip(2).Select(paragraph => paragraph.ListItem!.Label));
    }

    [Fact]
    public void Deleted_text_is_left_out_and_a_field_shows_its_result()
    {
        using WordDocument document = Open(
            P(
                R("a")
                    + "<w:del><w:r><w:delText>gone</w:delText></w:r></w:del><w:ins>"
                    + R("b")
                    + "</w:ins><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> HYPERLINK \"https://example.com/\" </w:instrText></w:r>"
                    + "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>"
                    + R("c")
                    + "<w:r><w:fldChar w:fldCharType=\"end\"/></w:r>"
                    + "<w:sdt><w:sdtContent>"
                    + R("d")
                    + "</w:sdtContent></w:sdt>"
            )
        );

        var paragraph = (WordParagraph)Assert.Single(document.Blocks);
        Assert.Equal("abcd", paragraph.Text);
        Assert.Equal("https://example.com/", paragraph.Inlines.Cast<WordText>().Single(text => text.Text == "c").Link);
    }

    [Fact]
    public void Html_has_nothing_that_runs()
    {
        using WordDocument document = Open(
            P(R("&lt;script&gt;alert(1)&lt;/script&gt;"))
                + P(
                    "<w:hyperlink r:id=\"r1\">"
                        + R("run")
                        + "</w:hyperlink><w:hyperlink r:id=\"r2\">"
                        + R("go")
                        + "</w:hyperlink>"
                ),
            Relate(
                "word/document.xml",
                ("hyperlink", "javascript:alert(1)"),
                ("hyperlink", "https://example.com/?a=1&amp;b=&quot;")
            )
        );

        Assert.Equal(
            "<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>\n<p>run<a href=\"https://example.com/?a=1&amp;b=&quot;\">go</a></p>\n",
            document.ToHtml()
        );
    }

    [Fact]
    public void Bookmarks_of_the_document_cannot_be_taken_for_names_of_the_page()
    {
        using WordDocument document = Open(
            P("<w:bookmarkStart w:id=\"1\" w:name=\"note-1\"/>" + R("a"))
                + P("<w:hyperlink w:anchor=\"note-1\">" + R("b") + "</w:hyperlink>")
        );

        Assert.Equal("#note-1", ((WordParagraph)document.Blocks[1]).Inlines[0].Link);
        Assert.Equal("<p><a id=\"bookmark-note-1\"></a>a</p>\n<p><a href=\"#bookmark-note-1\">b</a></p>\n", document.ToHtml());
    }

    [Fact]
    public void Paragraphs_whose_marks_are_deleted_are_one()
    {
        const int Paragraphs = 100_000;
        const string Joined = "<w:rPr><w:del w:id=\"1\"/></w:rPr>";
        var watch = Stopwatch.StartNew();
        using WordDocument document = Open(
            string.Concat(Enumerable.Repeat(P(R("a") + "<w:r><w:br/></w:r>", Joined), Paragraphs)) + P(R("end"))
        );

        Assert.Equal(2 * Paragraphs + 1, ((WordParagraph)Assert.Single(document.Blocks)).Inlines.Count);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 20);
    }

    [Fact]
    public void A_long_place_is_not_repeated_in_every_link()
    {
        string place = new('a', 100_000);
        using WordDocument document = Open(
            P($"<w:hyperlink r:id=\"r1\" w:anchor=\"{place}\">{R("b")}</w:hyperlink>"),
            Relate("word/document.xml", ("hyperlink", "https://example.com/"))
        );

        Assert.Equal("https://example.com/", ((WordParagraph)document.Blocks[0]).Inlines[0].Link);
    }

    private static (string, string) Styles(string content) => ("word/styles.xml", $"<w:styles {Word}>{content}</w:styles>");

    [Fact]
    public void A_list_that_begins_again_is_another_list()
    {
        static string Item(int list, int level, string text) =>
            P($"<w:r><w:t>{text}</w:t></w:r>", $"<w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"{list}\"/></w:numPr>");
        const string Again = "<w:lvlOverride w:ilvl=\"0\"><w:startOverride w:val=\"1\"/></w:lvlOverride>";
        using WordDocument document = Open(
            Item(1, 0, "a") + Item(1, 1, "b") + Item(1, 0, "c") + Item(1, 1, "d") + Item(2, 0, "e") + Item(2, 0, "f"),
            Relate("word/document.xml", ("numbering", "numbering.xml")),
            (
                "word/numbering.xml",
                $"<w:numbering {Word}><w:abstractNum w:abstractNumId=\"0\"/>"
                    + "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num>"
                    + $"<w:num w:numId=\"2\"><w:abstractNumId w:val=\"0\"/>{Again}</w:num></w:numbering>"
            )
        );
        using WordDocument again = WordDocument.Open(Source(Save(document.Save)));
        foreach (WordDocument one in new[] { document, again })
        {
            WordListItem[] items = [.. one.Blocks.Cast<WordParagraph>().Select(paragraph => paragraph.ListItem!)];
            Assert.Equal([1, 1, 2, 1, 1, 2], items.Select(item => item.Number));
            Assert.Equal(items[0].ListId, items[3].ListId);
            Assert.NotEqual(items[0].ListId, items[4].ListId);
            Assert.Equal(items[4].ListId, items[5].ListId);
        }

        Assert.EndsWith("<ol>\n<li>e</li>\n<li>f</li>\n</ol>\n", document.ToHtml());
    }

    // In HTML a block takes the direction of what it stands in, and in the document only its own.
    [Fact]
    public void Lists_and_tables_from_right_to_left_say_so()
    {
        const string Right = "<w:bidi/>";
        static string Item(int level, string text, string look = "") =>
            P($"<w:r><w:t>{text}</w:t></w:r>", $"<w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"1\"/></w:numPr>{look}");
        static string Table(string settings, string cells) => $"<w:tbl><w:tblPr>{settings}</w:tblPr><w:tr>{cells}</w:tr></w:tbl>";
        static string Cell(string content) => $"<w:tc>{content}</w:tc>";
        using WordDocument document = Open(
            Item(0, "a", Right)
                + Item(0, "b")
                + Item(1, "c")
                + Item(1, "d", Right)
                + Table("<w:bidiVisual/>", Cell(P(R("e"), Right)) + Cell(P(R("f")) + Table("", Cell(P(R("g"), Right)))))
                + Table("<w:bidiVisual w:val=\"0\"/>", Cell(P(R("h")))),
            Relate("word/document.xml", ("numbering", "numbering.xml")),
            (
                "word/numbering.xml",
                $"<w:numbering {Word}><w:abstractNum w:abstractNumId=\"0\"/>"
                    + "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>"
            )
        );

        string html = document.ToHtml().Replace("\n", "");

        Assert.Equal(
            "<ol dir=\"rtl\"><li>a</li><li dir=\"ltr\">b<ol><li>c</li><li dir=\"rtl\">d</li></ol></li></ol>"
                + "<table dir=\"rtl\"><tr><td><p>e</p></td><td><p dir=\"ltr\">f</p><table dir=\"ltr\"><tr><td>"
                + "<p dir=\"rtl\">g</p></td></tr></table></td></tr></table><table><tr><td><p>h</p></td></tr></table>",
            html
        );
        using WordDocument again = WordDocument.Open(Source(Save(document.Save)));
        Assert.Equal(html, again.ToHtml().Replace("\n", ""));
    }

    [Fact]
    public void Notes_from_right_to_left_have_their_numbers_at_the_right()
    {
        using var document = new WordDocument();
        foreach (bool isRightToLeft in new[] { true, false })
        {
            var note = new WordNote(WordNoteKind.Footnote);
            note.Blocks.Add(new WordParagraph("n") { IsRightToLeft = isRightToLeft });
            var paragraph = new WordParagraph("a");
            paragraph.Inlines.Add(new WordNoteMark(note));
            document.Blocks.Add(paragraph);
        }

        string html = document.ToHtml().Replace("\n", "");

        Assert.Contains("<ol dir=\"rtl\"><li id=\"note-1\"><p>n</p>", html);
        Assert.Contains("<li id=\"note-2\" dir=\"ltr\"><p>n</p>", html);
    }

    [Fact]
    public void A_paragraph_without_a_style_has_the_usual_one()
    {
        using WordDocument document = Open(
            P("<w:r><w:t>a</w:t></w:r>") + P("<w:r><w:t>b</w:t></w:r>", "<w:pStyle w:val=\"Left\"/>"),
            Relate("word/document.xml", ("styles", "styles.xml")),
            Styles(
                "<w:docDefaults><w:pPrDefault><w:pPr><w:bidi/></w:pPr></w:pPrDefault></w:docDefaults>"
                    + "<w:style w:type=\"character\" w:default=\"1\" w:styleId=\"C\"/>"
                    + "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"N\"><w:name w:val=\"Normal\"/><w:pPr><w:jc w:val=\"both\"/></w:pPr></w:style>"
                    + "<w:style w:type=\"paragraph\" w:styleId=\"Left\"><w:pPr><w:bidi w:val=\"0\"/></w:pPr></w:style>"
            )
        );
        WordParagraph[] paragraphs = [.. document.Blocks.Cast<WordParagraph>()];
        Assert.Equal((WordAlignment.Justify, true), (paragraphs[0].Alignment, paragraphs[0].IsRightToLeft));
        Assert.Equal((WordAlignment.Start, false), (paragraphs[1].Alignment, paragraphs[1].IsRightToLeft));
    }

    [Theory]
    [InlineData("", "", "all")]
    [InlineData("<w:titlePg/>", "", "all first")]
    [InlineData("<w:titlePg w:val=\"0\"/>", "<w:evenAndOddHeaders/>", "all even")]
    public void Headers_that_are_switched_off_are_not_there(string first, string even, string expected)
    {
        static string Header(string text) => $"<w:hdr {Word}>{P($"<w:r><w:t>{text}</w:t></w:r>")}</w:hdr>";
        const string References =
            "<w:headerReference w:type=\"default\" r:id=\"r1\"/><w:headerReference w:type=\"first\" r:id=\"r2\"/><w:headerReference w:type=\"even\" r:id=\"r3\"/>";
        using WordDocument document = Open(
            P("", $"<w:sectPr><w:headerReference w:type=\"default\" r:id=\"r4\"/></w:sectPr>")
                + $"<w:sectPr>{References}<w:pgSz w:w=\"11in\" w:h=\"612pt\"/><w:pgMar w:left=\"2.54cm\" w:top=\"25.4mm\" w:right=\"6pc\" w:bottom=\"720\"/>{first}</w:sectPr>",
            Relate(
                "word/document.xml",
                ("header", "a.xml"),
                ("header", "b.xml"),
                ("header", "c.xml"),
                ("header", "d.xml"),
                ("settings", "e.xml")
            ),
            ("word/a.xml", Header("all")),
            ("word/b.xml", Header("first")),
            ("word/c.xml", Header("even")),
            ("word/d.xml", Header("early")),
            ("word/e.xml", $"<w:settings {Word}>{even}</w:settings>")
        );
        Assert.Equal((792, 612, 72, 72, 72, 36), Rounded(document.Page));
        Assert.Equal($"early {expected}", Texts(document));
        using WordDocument again = WordDocument.Open(Source(Save(document.Save)));
        Assert.Equal(expected.Split(' ').Order(), Texts(again).Split(' ').Order());

        static string Texts(WordDocument document) =>
            string.Join(' ', document.Headers.Select(header => ((WordParagraph)header.Blocks[0]).Text));
        static (int, int, int, int, int, int) Rounded(WordPage page) =>
            ((int)page.Width, (int)page.Height, (int)page.Left, (int)page.Top, (int)page.Right, (int)page.Bottom);
    }

    [Fact]
    public void Parts_are_found_by_names_that_are_escaped()
    {
        using WordDocument document = Open(
            "<w:p><w:r><w:drawing><a:blip r:embed=\"r1\"/></w:drawing></w:r></w:p>",
            Relate("word/document.xml", ("image", "media/my%20image.png")),
            ("word/media/my%20image.png", "x")
        );
        Assert.Contains("<img", document.ToHtml());
    }

    [Fact]
    public void Characters_that_XML_does_not_have_are_left_out()
    {
        using WordDocument document = Open(
            "<w:p><w:bookmarkStart w:id=\"1\" w:name=\"he&#x1;re\"/><w:r><w:t>a&#2;b&#xFFFE;</w:t><w:t> 😀</w:t></w:r></w:p>"
                + "<w:p><w:r><w:t>&#3;</w:t></w:r></w:p>"
        );
        Assert.Equal("ab 😀", document.GetText().TrimEnd('\n'));
        Assert.Contains("\"bookmark-here\"", document.ToHtml());

        using WordDocument again = WordDocument.Open(Source(Save(document.Save)));
        Assert.Equal(document.GetText(), again.GetText());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_cell_of_several_rows_keeps_them_when_a_row_is_short(int width)
    {
        using var document = new WordDocument();
        var table = new WordTable();
        table.Rows.Add(
            new WordRow
            {
                Cells =
                {
                    new WordCell("A"),
                    new WordCell("B") { ColumnSpan = width },
                    new WordCell("C") { RowSpan = 2 },
                },
            }
        );
        table.Rows.Add(new WordRow("x"));
        document.Blocks.Add(table);

        using WordDocument read = WordDocument.Open(Source(OfficeArchive.Save(document.Save)));

        IList<WordRow> rows = ((WordTable)read.Blocks[0]).Rows;
        Assert.Equal([1, 1, 2], rows[0].Cells.Select(cell => cell.RowSpan));
        Assert.Equal([1, width], rows[1].Cells.Select(cell => cell.ColumnSpan));
        Assert.StartsWith("A\tB\tC\nx\t\n", read.GetText());
    }
}
