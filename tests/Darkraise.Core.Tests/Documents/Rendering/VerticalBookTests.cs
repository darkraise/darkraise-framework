using Darkraise.Documents.Conversion;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf;
using Darkraise.Pdf.Annotations;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Books with vertical lines: each page is 160 by 100 pixels inside its margins and holds eight lines of 20.</summary>
public sealed class VerticalBookTests
{
    private const string Rl = "vertical-rl";
    private const string Lr = "vertical-lr";

    private static string Lines(int from, int count) =>
        string.Concat(Enumerable.Range(from, count).Select(i => $"<p id=\"l{i}\"><a href=\"#l0\">{i}</a></p>"));

    private static MemoryBook Book(string mode, string body, string css = "", string path = "a.xhtml") =>
        new((path, MemoryBook.Page(body, $"<style>html {{ writing-mode: {mode} }} a {{ display: block }} {css}</style>")));

    private static BookPages Open(string mode, string body, string css = "", BookPageOptions? options = null) =>
        new BookRenderer(Book(mode, body, css), options ?? MemoryBook.SmallPages).Open(0);

    private static string PagesOf(BookPages pages, int count) =>
        string.Join(' ', Enumerable.Range(0, count).Select(i => pages.FindPage($"l{i}")));

    private static string AreasOf(BookPages pages, int page) =>
        string.Join("; ", pages.GetLinks(page).Select(link => TextOf(link.Area)));

    private static string TextOf(RectD area) =>
        string.Join(' ', new[] { area.X, area.Y, area.Width, area.Height }.Select(side => Math.Round(side, 2)));

    private static (byte R, byte G, byte B) At(PixelBuffer picture, int x, int y)
    {
        ReadOnlySpan<byte> pixel = picture.GetRow(0, y).Slice(4 * x, 4);
        return (pixel[2], pixel[1], pixel[0]);
    }

    [Theory]
    [InlineData(Rl, 1, 1)]
    [InlineData(Rl, 8, 1)]
    [InlineData(Rl, 9, 2)]
    [InlineData(Rl, 40, 5)]
    [InlineData(Lr, 8, 1)]
    [InlineData(Lr, 9, 2)]
    [InlineData(Lr, 40, 5)]
    public void Lines_fill_the_width_of_pages(string mode, int lines, int pages)
    {
        using BookPages book = Open(mode, Lines(0, lines));

        Assert.Equal(pages, book.Count);
        Assert.True(book.IsComplete);
        Assert.Equal((lines - 1) / 8, book.FindPage($"l{lines - 1}"));
    }

    [Theory]
    [InlineData("#l2 { break-before: page }", "0 0 1 1 1 1 1 1 1 1", null)]
    [InlineData("#l2 { page-break-after: always }", "0 0 0 1 1 1 1 1 1 1", null)]
    [InlineData("#l2 { break-before: right }", "0 0 2 2 2 2 2 2 2 2", null)]
    [InlineData("#l2 { break-before: left }", "0 0 1 1 1 1 1 1 1 1", null)]
    [InlineData("#l7 { break-after: avoid }", "0 0 0 0 0 0 0 1 1 1", null)]
    [InlineData("#l8 { break-before: avoid-page }", "0 0 0 0 0 0 0 1 1 1", null)]
    [InlineData("#l1 { width: 30px }", "0 0 0 0 0 0 0 1 1 1", null)]
    [InlineData("#l7 { margin-left: 30px } #l8 { margin-right: 10px }", "0 0 0 0 0 0 0 0 1 1", Rl)]
    public void Breaks_are_where_the_style_sheet_asks_for_them(string css, string expected, string? only)
    {
        foreach (string mode in only is null ? [Rl, Lr] : new[] { only })
        {
            using BookPages book = Open(mode, Lines(0, 10), css);

            Assert.Equal(expected, PagesOf(book, 10));
        }
    }

    [Theory]
    [InlineData(Rl, "", "20 20 20 100; 160 20 20 100")]
    [InlineData(Lr, "", "160 20 20 100; 20 20 20 100")]
    // Nine lines: one alone on the second page would be one too few.
    [InlineData(Rl, "p { widows: 2 }", "160 20 20 100; 140 20 20 100")]
    public void The_last_lines_of_a_paragraph_stay_together(string mode, string css, string expected)
    {
        string text = string.Concat(Enumerable.Range(0, 9).Select(i => $"<a id=\"l{i}\" href=\"#\">x</a>"));
        using BookPages book = Open(
            mode,
            $"<p>{text}</p>",
            $"a {{ display: inline-block; height: 100px }} p {{ widows: 1 }} {css}"
        );

        string[] first = AreasOf(book, 0).Split("; "),
            second = AreasOf(book, 1).Split("; ");
        Assert.Equal(expected, css.Length > 0 ? string.Join("; ", second) : $"{first[^1]}; {second[0]}");
    }

    [Theory]
    [InlineData(Rl, "160 20 20 100; 140 20 20 100", "160 20 20 100")]
    [InlineData(Lr, "20 20 20 100; 40 20 20 100", "20 20 20 100")]
    public void Links_are_where_their_lines_are_on_the_page(string mode, string first, string second)
    {
        using BookPages book = Open(mode, Lines(0, 9));

        Assert.StartsWith(first, AreasOf(book, 0));
        Assert.Equal(second, AreasOf(book, 1));
    }

    [Theory]
    [InlineData(Rl, "20 20 130 100", "150 20 30 100")]
    [InlineData(Lr, "50 20 130 100", "20 20 30 100")]
    public void A_link_that_goes_on_over_pages_is_on_each(string mode, string first, string last)
    {
        using BookPages book = Open(mode, "<div style=\"width: 30px\"></div><a href=\"#x\" style=\"width: 320px\"></a><p>x</p>");

        Assert.Equal([first, "20 20 160 100", last], Enumerable.Range(0, 3).Select(page => AreasOf(book, page)));
    }

    // Left pages have a strip of 100 pixels and lines of up to 60; the lines of all are as long as those of the lowest page.
    [Fact]
    public void Pages_of_other_sizes_hold_as_many_lines_as_they_have_room_for()
    {
        using BookPages book = Open(
            Rl,
            Lines(0, 15),
            "@page { margin: 20px } @page :left { margin: 40px 70px 40px 30px }",
            MemoryBook.SmallPages with
            {
                UsesPageRules = true,
            }
        );

        Assert.Equal("0 0 0 0 0 0 0 0 1 1 1 1 1 2 2", PagesOf(book, 15));
        Assert.StartsWith("160 20 20 60", AreasOf(book, 0));
        Assert.StartsWith("110 40 20 60", AreasOf(book, 1));
        Assert.EndsWith("30 40 20 60", AreasOf(book, 1));
    }

    // Widths that are no multiple of a layout unit: what stands before a line goes with it to the next page.
    [Theory]
    [InlineData(200.37)]
    [InlineData(333.3331)]
    public void What_has_no_place_of_its_own_stays_where_it_stands(double width)
    {
        string body = string.Concat(
            Enumerable
                .Range(0, 60)
                .Select(i =>
                    $"<i id=\"m{i}\" style=\"position: absolute; width: 7px\">{i}</i><p id=\"l{i}\"><a href=\"#\">{i}</a></p>"
                )
        );
        using BookPages book = Open(Rl, body, options: MemoryBook.SmallPages with { Width = width });

        Assert.Equal(PagesOf(book, 60), string.Join(' ', Enumerable.Range(0, 60).Select(i => book.FindPage($"m{i}"))));
        Assert.Equal(60, Enumerable.Range(0, book.Count).Sum(page => book.GetLinks(page).Count));
    }

    [Theory]
    [InlineData(Rl, "left: -9999px", 2)]
    [InlineData(Lr, "left: -9999px", 2)]
    [InlineData(Rl, "right: -9999px", 2)]
    [InlineData(Rl, "top: -9999px", 2)]
    [InlineData(Rl, "left: 9999px", 2)]
    [InlineData(Lr, "left: 9999px", 2)]
    public void What_a_style_sheet_hides_beside_the_page_makes_no_pages(string mode, string place, int expected)
    {
        string hidden = $"<div style=\"position: absolute; {place}; width: 900px; height: 50px\"><a href=\"#\">x</a></div>";
        using BookPages book = Open(mode, hidden + Lines(0, 9));

        Assert.Equal(expected, book.Count);
        Assert.True(book.IsComplete);
    }

    // The sheet is as long as that by then, so the hidden box would be seen among the lines there.
    [Theory]
    [InlineData(Rl)]
    [InlineData(Lr)]
    public void What_is_hidden_does_not_come_up_far_on_in_a_long_text(string mode)
    {
        const string Hidden =
            "<div style=\"position: absolute; left: -2000px; width: 100px; height: 100px; background: red\"></div>";
        string body = Lines(0, 200) + Hidden + Lines(200, 200);
        using BookPages book = Open(mode, body);

        for (int page = 5; page < 45; page++)
        {
            using PixelBuffer picture = book.Render(page);
            for (int x = 0; x < picture.Width; x += 10)
                Assert.NotEqual(((byte)255, (byte)0, (byte)0), At(picture, x, 110));
        }
    }

    // A red box of 100 pixels, a blue one of 120 over the end of the page, a green one.
    [Fact]
    public void Boxes_that_go_on_are_drawn_in_slices()
    {
        const string Body =
            "<div style=\"width: 100px; background: #f00\"></div><div style=\"width: 120px; background: #00f\"></div>"
            + "<div style=\"width: 20px; border-right: 10px solid #0f0; background: #0f0\"></div>";
        using BookPages rightwards = Open(Lr, Body);
        using BookPages leftwards = Open(Rl, Body);

        Assert.Equal("w20 r100 b60 w20|w20 b60 g30 w90", ColorsOf(rightwards));
        Assert.Equal("w20 b60 r100 w20|w90 g30 b60 w20", ColorsOf(leftwards));
    }

    private static string ColorsOf(BookPages book)
    {
        var pages = new List<string>();
        for (int page = 0; page < book.Count; page++)
        {
            using PixelBuffer picture = book.Render(page);
            var runs = new List<(char Color, int Length)>();
            for (int x = 0; x < picture.Width; x++)
            {
                char color = At(picture, x, 70) switch
                {
                    (255, 0, 0) => 'r',
                    (0, 0, 255) => 'b',
                    (0, 255, 0) => 'g',
                    (255, 255, 255) => 'w',
                    _ => '?',
                };
                if (runs.Count > 0 && runs[^1].Color == color)
                    runs[^1] = (color, runs[^1].Length + 1);
                else
                    runs.Add((color, 1));
            }

            pages.Add(string.Join(' ', runs.Select(run => $"{run.Color}{run.Length}")));
        }

        return string.Join('|', pages);
    }

    [Theory]
    [InlineData(Rl)]
    [InlineData(Lr)]
    public void The_ground_of_the_body_is_on_every_page(string mode)
    {
        using BookPages book = Open(mode, Lines(0, 20), "body { background: #0f0 } a { visibility: hidden }");

        Assert.Equal(3, book.Count);
        Assert.Equal("w20 g160 w20|w20 g160 w20|w20 g160 w20", ColorsOf(book));
    }

    // No break goes through what has its lines across those of the page.
    [Theory]
    [InlineData(Rl, "<table><tr><td>a</td></tr><tr><td>b</td></tr></table>", "table { width: 100px; border-spacing: 0 }")]
    [InlineData(Rl, "<div>a<br/>b</div>", "div { writing-mode: horizontal-tb; width: 100px }")]
    [InlineData("horizontal-tb", "<div>a</div>", "div { writing-mode: vertical-rl; height: 60px }")]
    public void What_has_lines_the_other_way_moves_whole(string mode, string content, string css)
    {
        using BookPages book = Open(
            mode,
            Lines(0, mode == Rl ? 4 : 3) + content.Insert(content.IndexOf('>'), " id=\"x\"") + Lines(9, 1),
            css
        );

        Assert.Equal(1, book.FindPage("x"));
        Assert.Equal(1, book.FindPage("l9"));
    }

    [Theory]
    [InlineData("<div>{0}</div>", "div { writing-mode: vertical-rl }", true)]
    [InlineData("<div>{0}</div>", "div { writing-mode: vertical-lr }", true)]
    [InlineData("<div><section>{0}</section></div>", "section { writing-mode: vertical-rl }", true)]
    [InlineData("{0}", "p { writing-mode: vertical-rl }", true)]
    [InlineData("<style>b { color: red }</style>{0}", "p { writing-mode: vertical-rl }", true)]
    [InlineData("<div>{0}</div>", "", false)]
    [InlineData("<h1>x</h1><div>{0}</div>", "div { writing-mode: vertical-rl }", false)]
    [InlineData("x<div>{0}</div>", "div { writing-mode: vertical-rl }", false)]
    public void Pages_have_the_writing_mode_of_all_that_is_on_them(string body, string css, bool isVertical)
    {
        using BookPages book = Open("horizontal-tb", body.Replace("{0}", Lines(0, 9)), css);

        Assert.Equal(isVertical, book.Find("l0")!.Value.Top is null);
        if (!isVertical)
            return;
        Assert.Equal(2, book.Count);
        Assert.Equal("0 1", $"{book.FindPage("l7")} {book.FindPage("l8")}");
        Assert.True(book.IsComplete);
    }

    [Fact]
    public void A_picture_is_no_wider_than_a_page()
    {
        const string Picture =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"800\" height=\"400\" viewBox=\"0 0 800 400\">"
            + "<rect width=\"800\" height=\"400\" fill=\"#00f\"/></svg>";
        using BookPages book = Open(Rl, Picture, "svg { height: auto }");

        Assert.Equal("w20 b160 w20", ColorsOf(book));
    }

    [Theory]
    [InlineData(Rl, "160 0 40 100")]
    [InlineData(Lr, "0 0 40 100")]
    public void A_fixed_page_begins_at_the_side_its_lines_do(string mode, string expected)
    {
        string html = MemoryBook.Page(
            "<a href=\"#x\" style=\"display: block; width: 80px\"></a>",
            $"<style>html {{ writing-mode: {mode} }}</style><meta name=\"viewport\" content=\"width=400, height=200\"/>"
        );
        using BookPages book = new BookRenderer(
            new MemoryBook(("fixed.xhtml", html)),
            MemoryBook.SmallPages with
            {
                Height = 100,
            }
        ).Open(0);

        Assert.Equal(1, book.Count);
        Assert.Equal(expected, AreasOf(book, 0));
    }

    [Fact]
    public void Marks_and_links_of_a_file_lead_to_the_top_of_their_pages()
    {
        using var book = new MemoryBook(
            (
                "a.xhtml",
                MemoryBook.Page(
                    Lines(0, 20) + "<p><a href=\"#l19\">x</a></p>",
                    "<style>html { writing-mode: vertical-rl } a { display: block }</style>"
                )
            )
        )
        {
            IsRightToLeft = true,
            Navigation = [new("One", "a.xhtml", "l0", []), new("Two", "a.xhtml", "l17", [])],
        };
        var file = new MemoryStream();

        BookPdfResult result = BookPdf.Write(book, file, MemoryBook.SmallPages);

        Assert.Equal(3, result.PageCount);
        Assert.Empty(result.IncompleteSections);
        using PdfDocument pdf = PdfDocument.Open(file.ToArray());
        Assert.Equal([0, 2], pdf.GetOutline().Select(mark => mark.Destination?.PageIndex));
        // A page is 105 points high.
        Assert.All(pdf.GetOutline(), mark => Assert.Equal(105, mark.Destination?.Top));
        IReadOnlyList<PdfAnnotation> links = pdf.Pages[2].GetAnnotations();
        Assert.Equal(5, links.Count);
        Assert.Equal(2, links[^1].Destination?.PageIndex);
        // The fifth line of a page that is 150 points wide, with margins of 15.
        Assert.Equal(60, links[^1].Area.Left, 1);
    }

    [Theory]
    [InlineData("p { break-before: page; width: 0 }", 300, 300)]
    [InlineData("#l1 { width: 1e30px }", 3, 20_000)]
    [InlineData("#l1 { margin-left: 1e30px }", 3, 20_000)]
    [InlineData("#l1 { position: relative; left: -1e30px }", 3, 20_000)]
    [InlineData("#l1 { position: absolute; left: -1e30px }", 3, 1)]
    public void Sizes_without_measure_end(string css, int lines, int most)
    {
        foreach (string mode in new[] { Rl, Lr })
        {
            using BookPages book = Open(mode, Lines(0, lines), css);

            Assert.InRange(book.Count, 1, most);
            _ = book.GetLinks(0);
            using PixelBuffer picture = book.Render(book.Count - 1);
        }
    }
}
