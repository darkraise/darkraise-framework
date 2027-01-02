using System.Text;
using Darkraise.Documents.Conversion;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Annotations;
using Darkraise.Pdf.Objects;
using Darkraise.Pdf.Writing;
using Darkraise.Text.FontCollections;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Books whose pages follow each other from right to left. Each page holds five lines of 20 pixels.</summary>
public sealed class RightToLeftBookTests
{
    private const string Font = "tests/assets/verification/conformance/shaping/cases/text-rendering-tests/FDArrayTest257.otf";
    private const string Hebrew = "\u05D0\u05D1\u05D2 \u05D3\u05D4";

    private static readonly BookPageOptions Ruled = MemoryBook.SmallPages with { UsesPageRules = true };

    private static readonly FontCollection Fonts = new FontCollectionBuilder().AddFile(RepositoryFiles.Path(Font)).Build();

    private static string Lines(int count) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"<p id=\"l{i}\"><a href=\"#l0\">{i}</a></p>"));

    private static BookPages Open(string css, bool isRightToLeft, int lines = 7, string root = "", bool startsVerso = false)
    {
        string html = MemoryBook.Page(Lines(lines), $"<style>{css}</style>").Replace("<html", $"<html {root}");
        var book = new MemoryBook(("a.xhtml", html)) { IsRightToLeft = isRightToLeft };
        return new BookRenderer(book, Ruled).Open(0, startsVerso, CancellationToken.None);
    }

    // The first page of a book is the front of a leaf, which lies at the left where the pages run from there to the left.
    [Theory]
    [InlineData("recto", false, false, 2)]
    [InlineData("recto", true, false, 2)]
    [InlineData("recto", true, true, 1)]
    [InlineData("verso", false, false, 1)]
    [InlineData("verso", true, false, 1)]
    [InlineData("verso", false, true, 2)]
    [InlineData("left", false, false, 1)]
    [InlineData("left", true, false, 2)]
    [InlineData("left", true, true, 1)]
    [InlineData("right", false, false, 2)]
    [InlineData("right", true, false, 1)]
    public void A_break_leads_to_the_page_of_its_side(string side, bool isRightToLeft, bool startsVerso, int expected)
    {
        using BookPages pages = Open($"#l2 {{ break-before: {side} }}", isRightToLeft, startsVerso: startsVerso);

        Assert.Equal(expected, pages.FindPage("l2"));
    }

    // The names of left and right pages, by how far the first line of each is from the top.
    [Theory]
    [InlineData(false, false, "40 20 40")]
    [InlineData(true, false, "20 40 20")]
    [InlineData(false, true, "20 40 20")]
    [InlineData(true, true, "40 20 40")]
    public void Left_and_right_pages_have_their_margins(bool isRightToLeft, bool startsVerso, string expected)
    {
        using BookPages pages = Open(
            "@page { size: 200px 100px; margin: 20px } @page :right { margin-top: 40px } p { break-after: page }",
            isRightToLeft,
            3,
            startsVerso: startsVerso
        );

        Assert.Equal(expected, string.Join(' ', Enumerable.Range(0, 3).Select(page => Math.Round(LineOn(pages, page).Y))));
    }

    // Chrome 150 gives a page box the direction of the root and not that of the body, and the later margin wins.
    [Theory]
    [InlineData("margin-inline-start: 50px", "", "50 130")]
    [InlineData("margin-inline-start: 50px", "dir=\"rtl\"", "20 130")]
    [InlineData("margin-inline-start: 50px", "style=\"direction: rtl\"", "20 130")]
    [InlineData("margin-inline: 50px 30px", "dir=\"rtl\"", "30 120")]
    [InlineData("margin-inline-end: 50px; margin-left: 40px", "dir=\"rtl\"", "40 140")]
    [InlineData("margin-left: 40px; margin-inline-end: 50px", "dir=\"rtl\"", "50 130")]
    [InlineData("margin-left: 40px; margin-inline-end: 50px", "", "40 110")]
    [InlineData("margin-left: 40px !important; margin-inline-end: 50px", "dir=\"rtl\"", "40 140")]
    [InlineData("margin-block-start: 50px", "dir=\"rtl\"", "20 160")]
    public void Logical_margins_of_a_page_go_by_the_direction_of_the_root(string margin, string root, string expected)
    {
        using BookPages pages = Open($"@page {{ margin: 20px; {margin} }} a {{ display: block }}", true, 1, root);

        RectD line = LineOn(pages, 0);
        Assert.Equal(expected, $"{Math.Round(line.X)} {Math.Round(line.Width)}");
    }

    [Theory]
    [InlineData("dir=\"rtl\"", "right: -9999px", 1)]
    [InlineData("dir=\"rtl\"", "left: -9999px", 1)]
    [InlineData("dir=\"rtl\"", "right: -300px", 10)]
    [InlineData("", "left: -9999px", 1)]
    public void What_a_style_sheet_hides_beside_the_page_makes_no_pages(string root, string place, int expected)
    {
        string tall =
            $"<div style=\"position: absolute; {place}; width: 100px\">{string.Concat(Enumerable.Repeat("<p>x</p>", 50))}</div>";
        string html = MemoryBook.Page(tall + Lines(3)).Replace("<html", $"<html {root}");
        using BookPages pages = new BookRenderer(new MemoryBook(("a.xhtml", html)), Ruled).Open(0);

        Assert.Equal(expected, pages.Count);
        Assert.True(pages.IsComplete);
    }

    // The second section begins on the back of the leaf that the first one ends on.
    [Fact]
    public void Links_and_marks_lead_over_the_pages_of_a_book()
    {
        string first = $"<p>{Hebrew}</p><p><a href=\"b.xhtml#x\">{Hebrew}</a></p>";
        using var book = new MemoryBook(
            ("a.xhtml", Section(first)),
            ("b.xhtml", Section($"<p>{Hebrew}</p><p id=\"x\" style=\"break-before: recto\">{Hebrew}</p>"))
        )
        {
            IsRightToLeft = true,
            Navigation = [new("One", "a.xhtml", null, []), new("Two", "b.xhtml", "x", [])],
        };

        using PdfDocument pdf = Convert(book, out BookPdfResult result);

        Assert.Equal(3, result.PageCount);
        Assert.Empty(result.IncompleteSections);
        PdfAnnotation link = Assert.Single(pdf.Pages[0].GetAnnotations());
        Assert.Equal(2, link.Destination?.PageIndex);
        // The line begins at the right, 15 points from the edge of a page of 300.
        Assert.Equal(285, link.Area.Right, 1);
        Assert.Equal([0, 2], pdf.GetOutline().Select(mark => mark.Destination?.PageIndex));
        // The margin for left pages is on the first and the last one.
        Assert.Equal(TopOf(pdf.Pages[1]) + 30, TopOf(pdf.Pages[0]), 1);
        Assert.Equal(TopOf(pdf.Pages[0]), TopOf(pdf.Pages[2]), 1);
    }

    // A reader of a file with the key turns every line round, so a book of other letters is without it.
    [Theory]
    [InlineData(true, Hebrew, true)]
    [InlineData(true, "", true)]
    [InlineData(true, "12", true)]
    [InlineData(true, "A line, as it is.", false)]
    [InlineData(true, "\u5409\u8F29\u306F\u732B\u3067\u3042\u308B\u3002", false)]
    [InlineData(true, Hebrew + " ab", true)]
    [InlineData(false, Hebrew, false)]
    public void The_file_says_the_order_of_the_pages_where_no_text_suffers(bool isRightToLeft, string text, bool isSaid)
    {
        using var book = new MemoryBook(("a.xhtml", MemoryBook.Page($"<p dir=\"auto\">{text}</p>")))
        {
            IsRightToLeft = isRightToLeft,
        };
        var file = new MemoryStream();

        BookPdf.Write(book, file, Ruled with { FontFamily = Fonts.Fonts[0].Family, Fonts = Fonts, Width = 400 });

        using PdfDocument pdf = PdfDocument.Open(file.ToArray());
        Assert.Equal(isSaid ? "R2L" : null, pdf.File.Root.GetDictionary("ViewerPreferences")?.GetName("Direction"));
        Assert.Equal(text, pdf.Pages[0].GetText().Text.Trim());
    }

    [Theory]
    [InlineData("rtl", "\u05D0\u05D1 (\u05D2\u05D3) 12", true)]
    [InlineData("rtl", "ab cd", true)]
    [InlineData("ltr", "ab \u05D0\u05D1", false)]
    [InlineData("ltr", "ab (cd)", false)]
    public void The_text_of_a_missing_picture_begins_where_lines_do(string direction, string text, bool isAtRight)
    {
        string picture = $"<div dir=\"{direction}\"><img src=\"no.png\" alt=\"{text}\" width=\"300\" height=\"30\"></div>";
        using var book = new MemoryBook(("a.xhtml", MemoryBook.Page(picture))) { IsRightToLeft = isAtRight };

        using PdfDocument pdf = Convert(book, out _);

        var read = pdf.Pages[0].GetText();
        Assert.Equal(text, read.Text.Trim());
        // The picture is 225 points wide, from 15 to 240 or from 60 to 285.
        double left = read.Characters.Min(character => character.X);
        Assert.InRange(left, isAtRight ? 150 : 14, isAtRight ? 240 : 16);
    }

    [Theory]
    [InlineData(true, "R2L")]
    [InlineData(false, "L2R")]
    public void A_file_that_is_gone_on_with_keeps_what_else_it_asks_of_programs(bool isRightToLeft, string expected)
    {
        const string File = """
            %PDF-1.4
            1 0 obj
            <</Type/Catalog/Pages 2 0 R/ViewerPreferences<</HideMenubar true/Direction/L2R>>>>
            endobj
            2 0 obj
            <</Type/Pages/Kids[3 0 R]/Count 1>>
            endobj
            3 0 obj
            <</Type/Page/Parent 2 0 R/MediaBox[0 0 9 9]>>
            endobj
            trailer
            <</Root 1 0 R/Size 4>>
            %%EOF
            """;
        using PdfDocument before = PdfDocument.Open(Encoding.ASCII.GetBytes(File));
        var file = new MemoryStream();
        using (PdfWriter writer = PdfWriter.Append(before, file))
        {
            writer.IsRightToLeft = isRightToLeft;
            writer.Finish();
        }

        using PdfDocument after = PdfDocument.Open(file.ToArray());

        PdfDictionary preferences = after.File.Root.GetDictionary("ViewerPreferences")!;
        Assert.Equal(expected, preferences.GetName("Direction"));
        Assert.True(preferences.GetBoolean("HideMenubar", false));
    }

    private static string Section(string body) =>
        MemoryBook
            .Page(body, "<style>@page { margin: 20px } @page :left { margin-top: 60px } a { display: block }</style>")
            .Replace("<html", "<html dir=\"rtl\"");

    private static PdfDocument Convert(MemoryBook book, out BookPdfResult result)
    {
        var file = new MemoryStream();
        result = BookPdf.Write(book, file, Ruled with { FontFamily = Fonts.Fonts[0].Family, Fonts = Fonts, Width = 400 });
        return PdfDocument.Open(file.ToArray());
    }

    private static RectD LineOn(BookPages pages, int page) => pages.GetLinks(page)[0].Area;

    private static double TopOf(PdfPage page) => page.Height - page.GetText().Characters[0].Y;
}
