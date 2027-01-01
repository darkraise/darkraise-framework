using System.Globalization;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>Each page holds five lines of 20 pixels, and each paragraph here is a line.</summary>
public sealed class BookPagesTests
{
    private static string Lines(int from, int count) =>
        string.Concat(Enumerable.Range(from, count).Select(i => $"<p id=\"l{i}\">{i}</p>"));

    private static BookPages Open(string body, string head = "", BookPageOptions? options = null) =>
        new BookRenderer(new MemoryBook(("a.xhtml", MemoryBook.Page(body, head))), options ?? MemoryBook.SmallPages).Open(0);

    // The page each line is on, as "0 0 0 0 0 1".
    private static string PagesOf(BookPages pages, int count) =>
        string.Join(' ', Enumerable.Range(0, count).Select(i => pages.FindPage($"l{i}")));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 1)]
    [InlineData(6, 2)]
    [InlineData(23, 5)]
    public void Lines_fill_pages(int lines, int pages)
    {
        using BookPages book = Open(Lines(0, lines));

        Assert.Equal(pages, book.Count);
        Assert.True(book.IsComplete);
        Assert.Equal((lines - 1) / 5, book.FindPage($"l{lines - 1}"));
        Assert.Null(book.FindPage("nothing"));
    }

    [Theory]
    [InlineData("#l2 { break-before: page }", "0 0 1 1 1 1 1")]
    [InlineData("#l2 { page-break-after: always }", "0 0 0 1 1 1 1")]
    [InlineData("#l2 { break-before: right }", "0 0 2 2 2 2 2")]
    [InlineData("#l2 { break-before: left }", "0 0 1 1 1 1 1")]
    [InlineData("#l0 { break-before: page }", "0 0 0 0 0 1 1")]
    [InlineData("#l4 { break-after: avoid }", "0 0 0 0 1 1 1")]
    [InlineData("#l5 { break-before: avoid-page }", "0 0 0 0 1 1 1")]
    [InlineData("p { break-after: avoid }", "0 0 0 0 0 1 1")]
    [InlineData("#l1 { height: 30px }", "0 0 0 0 1 1 1")]
    [InlineData("@media print { #l2 { break-before: page } } @media screen { #l3 { break-before: page } }", "0 0 1 1 1 1 1")]
    public void Breaks_are_where_the_style_sheet_asks_for_them(string css, string expected)
    {
        using BookPages book = Open(Lines(0, 7), $"<style>{css}</style>");

        Assert.Equal(expected, PagesOf(book, 7));
    }

    [Fact]
    public void What_must_not_be_parted_moves_to_the_next_page_whole()
    {
        using BookPages book = Open(Lines(0, 3) + $"<div style=\"break-inside: avoid\">{Lines(3, 4)}</div>{Lines(7, 2)}");

        Assert.Equal("0 0 0 1 1 1 1 1 2", PagesOf(book, 9));
    }

    // Three lines fit after two others; one line alone may not start the next page.
    [Fact]
    public void The_last_lines_of_a_paragraph_stay_together()
    {
        string text = string.Join("<br/>", Enumerable.Range(2, 4).Select(i => $"<b id=\"l{i}\">{i}</b>"));
        using BookPages book = Open(Lines(0, 2) + $"<p>{text}</p>" + Lines(6, 1));

        Assert.Equal("0 0 0 0 1 1 1", PagesOf(book, 7));
    }

    [Fact]
    public void Rows_of_a_table_are_not_cut()
    {
        string rows = string.Concat(Enumerable.Range(0, 5).Select(i => $"<tr><td id=\"l{i}\">{i}<br/>.</td><td>.</td></tr>"));
        using BookPages book = Open(
            $"<table>{rows}</table>",
            "<style>table { border-collapse: collapse } td { padding: 0; border: 0 }</style>"
        );

        Assert.Equal("0 0 1 1 2", PagesOf(book, 5));
    }

    [Fact]
    public void Columns_beside_each_other_go_on_over_pages()
    {
        using BookPages book = Open(
            $"<div style=\"display: flex\"><div>{Lines(0, 12)}</div><div id=\"b\">x</div></div><p id=\"end\">end</p>"
        );

        Assert.Equal("0 0 0 0 0 1 1 1 1 1 2 2", PagesOf(book, 12));
        Assert.Equal(0, book.FindPage("b"));
        Assert.Equal(2, book.FindPage("end"));
    }

    [Fact]
    public void Page_rules_change_the_paper_when_they_are_asked_for()
    {
        const string css =
            "<style>@page { size: 300px 100px; margin: 10px } @page :first { margin-top: 50px } @page x { margin: 0 }</style>";
        using BookPages plain = Open(Lines(0, 7), css);
        using BookPages ruled = Open(Lines(0, 7), css, MemoryBook.SmallPages with { UsesPageRules = true });

        Assert.Equal((200, 140), plain.GetSize(0));
        Assert.Equal((300, 100), ruled.GetSize(0));
        // 40 pixels of text on the first page, 80 on the others.
        Assert.Equal("0 0 1 1 1 1 2", PagesOf(ruled, 7));
    }

    [Fact]
    public void Links_have_a_part_for_each_line_and_lead_into_the_book_or_out_of_it()
    {
        using BookPages book = Open(
            "<p><a href=\"b%20c.xhtml#x\">a<br/>b</a> <a href=\"https://example.org/\">c</a> <a href=\"#l1\">d</a>"
                + "<a href=\"../../outside\">e</a><a href=\"javascript:x()\">f</a></p>"
        );

        IReadOnlyList<BookLink> links = book.GetLinks(0);

        Assert.Equal(
            ["b c.xhtml#x ", "b c.xhtml#x ", "# https://example.org/", "a.xhtml#l1 "],
            links.Select(link => $"{link.Path}#{link.Fragment} {link.Address}")
        );
        Assert.Equal(20, links[0].Area.X);
        // The boxes of links are taller than their lines, and the first one starts at the top of the page.
        Assert.InRange(links[1].Area.Y - links[0].Area.Y, 18, 20.1);
    }

    [Fact]
    public void A_page_is_drawn_with_its_boxes_and_pictures_in_the_margins()
    {
        const string svg =
            "<svg xmlns='http://www.w3.org/2000/svg' width='20' height='20'><rect width='20' height='20' fill='#00f'/></svg>";
        BookRenderer renderer = new(
            new MemoryBook(
                (
                    "text/a.xhtml",
                    MemoryBook.Page(
                        "<div style=\"height: 100px; background: red\"></div><img src=\"../art/p.svg\" alt=\"\"/>",
                        "<style>img { display: block }</style>"
                    )
                ),
                ("art/p.svg", svg)
            ),
            MemoryBook.SmallPages
        );
        using BookPages book = renderer.Open(0);
        using PixelBuffer first = book.Render(0);
        using PixelBuffer second = book.Render(1, 2);

        Assert.Equal((2, 200, 140, 400, 280), (book.Count, first.Width, first.Height, second.Width, second.Height));
        Assert.Equal("FFFFFF", ColorAt(first, 10, 10));
        Assert.Equal("FF0000", ColorAt(first, 21, 21));
        Assert.Equal("FF0000", ColorAt(first, 178, 118));
        Assert.Equal("FFFFFF", ColorAt(first, 100, 121));
        Assert.Equal("0000FF", ColorAt(second, 50, 50));
        Assert.Equal("FFFFFF", ColorAt(second, 90, 50));
    }

    // Four by four pixels.
    private const string RedPicture =
        "iVBORw0KGgoAAAANSUhEUgAAAAQAAAAECAIAAAAmkwkpAAAAEElEQVR42mP4z8AARwzEcQCukw/xOF6MEQAAAABJRU5ErkJggg==";

    // Most covers are a drawing that holds the picture.
    [Theory]
    [InlineData("<image width=\"4\" height=\"4\" xlink:href=\"red.png\"/>")]
    [InlineData("<rect width=\"4\" height=\"4\" fill=\"blue\"/><image width=\"4\" height=\"4\" xlink:href=\"red.png\"/>")]
    public void Drawings_show_the_pictures_of_the_book(string content)
    {
        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" ";
        BookRenderer renderer = new(
            new MemoryBook(
                ("a.xhtml", MemoryBook.Page($"{svg} width=\"100%\" height=\"100%\" viewBox=\"0 0 4 4\">{content}</svg>"))
            ).With("red.png", Convert.FromBase64String(RedPicture)),
            MemoryBook.SmallPages
        );
        using BookPages book = renderer.Open(0);
        using PixelBuffer page = book.Render(0);

        Assert.Equal(1, book.Count);
        Assert.Equal("FF0000", ColorAt(page, 100, 70));
    }

    [Fact]
    public void A_fixed_page_is_as_large_as_the_paper_allows()
    {
        BookRenderer renderer = new(
            new MemoryBook(
                (
                    "fixed.xhtml",
                    MemoryBook.Page(
                        "<div style=\"position: absolute; left: 0; top: 0; width: 1000px; height: 500px; background: #0f0\"></div>",
                        "<meta name=\"viewport\" content=\"width=1000, height=500\"/>"
                    )
                )
            ),
            MemoryBook.SmallPages
        );
        using BookPages book = renderer.Open(0);
        using PixelBuffer page = book.Render(0);

        Assert.Equal(1, book.Count);
        Assert.Equal(["FFFFFF", "00FF00", "00FF00", "FFFFFF"], new[] { 18, 21, 118, 121 }.Select(y => ColorAt(page, 100, y)));
        Assert.Equal("00FF00", ColorAt(page, 1, 70));
    }

    [Fact]
    public void Words_are_parted_where_the_style_sheet_allows_it()
    {
        const string text = "<p id=\"p\">aaaaaaa hyphenation</p><p id=\"end\">.</p>";
        using BookPages plain = Open(text);
        using BookPages parted = Open(text, "<style>p { hyphens: auto; width: 110px }</style>");
        using BookPages other = Open(text, "<style>p { hyphens: auto; width: 110px }</style>".Replace("p {", "p:lang(xx) {"));

        Assert.Contains("\u2010", TextOf(parted));
        Assert.DoesNotContain("\u2010", TextOf(plain));
        Assert.DoesNotContain("\u2010", TextOf(other));
    }

    [Theory]
    [InlineData(" <div style=\"float: left; width: 100%\">{0}</div> ")]
    [InlineData("<div style=\"position: absolute; top: 0\">{0}</div>")]
    [InlineData("<div style=\"overflow: hidden\">{0}</div>")]
    public void Text_beside_the_flow_goes_on_over_pages(string around)
    {
        using BookPages book = Open(string.Format(CultureInfo.InvariantCulture, around, Lines(0, 12)));

        Assert.Equal(3, book.Count);
        Assert.True(book.IsComplete);
        Assert.Equal("0 0 0 0 0 1 1 1 1 1 2 2", PagesOf(book, 12));
    }

    [Fact]
    public void The_picture_of_a_background_is_on_every_page()
    {
        using MemoryBook book = new MemoryBook(
            ("a.xhtml", MemoryBook.Page(Lines(0, 7), "<style>body { background: url(dot.png) }</style>"))
        ).With("dot.png", Convert.FromBase64String(RedPicture));
        using BookPages pages = new BookRenderer(book, MemoryBook.SmallPages).Open(0);

        for (int page = 0; page < 2; page++)
        {
            using PixelBuffer picture = pages.Render(page);
            Assert.Equal("FF0000", ColorAt(picture, 170, 25));
        }
    }

    [Fact]
    public void Links_that_are_moved_or_scaled_are_where_they_are_seen()
    {
        using BookPages book = Open(
            "<div style=\"transform: scale(0.5); transform-origin: 0 0; width: 100px; height: 40px\">"
                + "<a href=\"#x\" style=\"display: block; height: 40px\">There</a></div>"
        );

        BookLink link = Assert.Single(book.GetLinks(0));
        Assert.Equal((20, 20, 50, 20), (link.Area.X, link.Area.Y, link.Area.Width, link.Area.Height));
    }

    [Fact]
    public void Style_sheets_are_not_parted_as_words_are()
    {
        using BookPages book = Open(
            Lines(0, 7),
            "<style>html { hyphens: auto } p { background-color: transparent; break-before: page }</style>"
        );

        Assert.Equal(7, book.Count);
    }

    [Fact]
    public void Text_is_as_wide_as_the_narrowest_kind_of_page()
    {
        const string Css = "<style>@page { margin: 20px 60px } @page :first { margin: 20px 0 }</style>";
        using BookPages book = Open(
            "<p>" + string.Join(' ', Enumerable.Repeat("word", 40)) + "</p>",
            Css,
            MemoryBook.SmallPages with
            {
                UsesPageRules = true,
            }
        );

        using PixelBuffer second = book.Render(1);
        for (int y = 0; y < second.Height; y++)
            Assert.False(second.GetRow(0, y)[(4 * 145)..].ContainsAnyExcept((byte)255));
    }

    [Theory]
    [InlineData("transform: scale(1e39)")]
    [InlineData("transform: translate(1e38px, 0) scale(1e30)")]
    public void What_is_moved_out_of_sight_is_left_out(string css)
    {
        using BookPages book = Open($"<div style=\"{css}\">Far</div><p>Near</p>");

        using PixelBuffer picture = book.Render(0);
        Assert.True(picture.Height == 140);
    }

    [Fact]
    public void A_book_over_its_limits_says_so()
    {
        using var book = new MemoryBook(("a.xhtml", MemoryBook.Page("<img src=\"b.png\"/>"))) { Refused = "b.png" };
        using BookPages pages = new BookRenderer(book, MemoryBook.SmallPages).Open(0);
        Assert.False(pages.IsComplete);

        using var closed = new MemoryBook(("a.xhtml", "")) { Refused = "a.xhtml" };
        Assert.Throws<ImageLimitExceededException>(() => new BookRenderer(closed, MemoryBook.SmallPages).Open(0));
    }

    [Fact]
    public void A_drawing_that_is_a_section_shows_its_picture()
    {
        const string Drawing =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><image width=\"10\" height=\"10\" href=\"dot.png\"/>{0}</svg>";
        foreach (string more in new[] { "", "<path d=\"M0 0h1v1z\"/>" })
        {
            using MemoryBook book = new MemoryBook(("a.svg", Drawing.Replace("{0}", more))).With(
                "dot.png",
                Convert.FromBase64String(RedPicture)
            );
            using BookPages pages = new BookRenderer(book, MemoryBook.SmallPages).Open(0);
            using PixelBuffer picture = pages.Render(0);
            Assert.Equal("FF0000", ColorAt(picture, 100, 70));
        }
    }

    [Fact]
    public void Many_tiles_of_a_gradient_cover_their_box()
    {
        using BookPages book = Open("<div style=\"height: 80px; background: linear-gradient(red, red) 0 0 / 4px 4px\"></div>");

        using PixelBuffer picture = book.Render(0);
        Assert.Equal("FF0000", ColorAt(picture, 100, 60));
        Assert.Equal("FFFFFF", ColorAt(picture, 100, 110));
    }

    [Fact]
    public void A_layer_is_opened_only_where_it_has_something()
    {
        using BookPages book = Open(
            "<div style=\"opacity: 0.5\">" + Lines(0, 4) + "<p style=\"background: red\">4</p></div>" + Lines(5, 5)
        );

        using PixelBuffer first = book.Render(0);
        Assert.StartsWith("FF", ColorAt(first, 150, 110));
        Assert.NotEqual("FF0000", ColorAt(first, 150, 110));
        using PixelBuffer second = book.Render(1);
        Assert.Equal("FFFFFF", ColorAt(second, 150, 30));
    }

    [Fact]
    public void A_clip_path_cuts_what_a_page_shows()
    {
        using BookPages book = Open(
            "<style>div { width: 50px; height: 50px; float: left }</style>"
                + "<div style=\"background: red; clip-path: polygon(0 0, 100% 0, 0 100%)\"></div>"
                + "<div style=\"background: blue; clip-path: path(evenodd, 'M0 0h50v50h-50zM10 10h30v30h-30z')\"></div>"
        );

        using PixelBuffer page = book.Render(0);
        Assert.Equal("FF0000", ColorAt(page, 25, 25));
        Assert.Equal("FFFFFF", ColorAt(page, 65, 65));
        Assert.Equal("0000FF", ColorAt(page, 75, 45));
        Assert.Equal("FFFFFF", ColorAt(page, 95, 45));
        Assert.Equal("0000FF", ColorAt(page, 115, 45));
    }

    private static string TextOf(BookPages pages) => string.Join('|', pages.TextRuns);

    internal static string ColorAt(PixelBuffer picture, int x, int y)
    {
        ReadOnlySpan<byte> pixel = picture.GetRow(0, y).Slice(4 * x, 4);
        return $"{pixel[2]:X2}{pixel[1]:X2}{pixel[0]:X2}";
    }
}
