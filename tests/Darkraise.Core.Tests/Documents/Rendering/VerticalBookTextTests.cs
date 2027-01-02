using Darkraise.Documents.Conversion;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging.Pixels;
using Darkraise.Pdf;
using Darkraise.Pdf.Text;
using Darkraise.Text.FontCollections;

namespace Darkraise.Tests.Documents.Rendering;

/// <summary>The text of books with vertical lines: each page holds eight lines of 20 pixels beside each other.</summary>
public sealed class VerticalBookTextTests
{
    private const string Fonts = "tests/assets/verification/conformance/fonts/cases/";

    // Letters of the font: kana, ideographs, and a long vowel that stands upright only in its vertical form.
    private const string Letters = "\u3042\u3044\u3046";

    private static readonly FontCollection Japanese = new FontCollectionBuilder()
        .AddFile(RepositoryFiles.Path(Fonts + "cff/darkraise-test-jp-regular.otf"))
        .AddFile(RepositoryFiles.Path(Fonts + "truetype/noto-sans-regular.ttf"))
        .Build();

    private static readonly BookPageOptions Options = MemoryBook.SmallPages with
    {
        Fonts = Japanese,
        FontFamily = Japanese.Fonts[0].Family,
        FontSize = 10,
    };

    private static MemoryBook Book(string mode, int lines) =>
        new(
            (
                "a.xhtml",
                MemoryBook.Page(
                    string.Concat(Enumerable.Range(0, lines).Select(i => $"<p id=\"l{i}\">{Letters}x{i}x</p>")),
                    $"<style>html {{ writing-mode: {mode} }}</style>"
                )
            )
        )
        {
            IsRightToLeft = mode == "vertical-rl",
        };

    // The text of a line is on the page its box is on, all of it, and nowhere else.
    [Theory]
    [InlineData("vertical-rl", 15)]
    [InlineData("vertical-lr", 15)]
    public void The_text_of_each_line_is_found_on_its_page(string mode, double unit)
    {
        using MemoryBook book = Book(mode, 20);
        var file = new MemoryStream();

        BookPdfResult result = BookPdf.Write(book, file, Options);

        Assert.Equal(3, result.PageCount);
        Assert.Empty(result.IncompleteSections);
        using BookPages pages = new BookRenderer(book, Options).Open(0);
        using PdfDocument pdf = PdfDocument.Open(file.ToArray());
        for (int i = 0; i < 20; i++)
        {
            int page = pages.FindPage($"l{i}")!.Value;
            Assert.Equal(i / 8, page);
            string name = $"x{i}x";
            Assert.Equal([page], Enumerable.Range(0, 3).Where(at => Bare(pdf.Pages[at].GetText().Text).Contains(name)));
            // The letters stand in the strip of their line, in points: margins of 15, lines of 15 beside each other.
            double from = mode == "vertical-rl" ? 150 - 15 - unit * (i % 8 + 1) : 15 + unit * (i % 8);
            PdfPageText text = pdf.Pages[page].GetText();
            int start = text.Text.IndexOf(name, StringComparison.Ordinal);
            Assert.InRange(text.Characters.First(letter => letter.TextIndex == start).X, from, from + unit);
        }

        static string Bare(string text) => string.Concat(text.Where(letter => !char.IsWhiteSpace(letter)));
    }

    // All ink is inside of the margins but for a hair.
    [Theory]
    [InlineData("vertical-rl")]
    [InlineData("vertical-lr")]
    public void The_letters_of_a_page_are_drawn_between_its_margins(string mode)
    {
        using MemoryBook book = Book(mode, 20);
        using BookPages pages = new BookRenderer(book, Options).Open(0);

        for (int page = 0; page < 3; page++)
        {
            using PixelBuffer picture = pages.Render(page);
            int lines = page < 2 ? 8 : 4;
            for (int line = 0; line < 8; line++)
            {
                int left = mode == "vertical-rl" ? 180 - 20 * (line + 1) : 20 + 20 * line;
                Assert.Equal(line < lines, HasInk(picture, left, 20, 20, 100));
            }

            Assert.False(HasInk(picture, 0, 0, 18, 140));
            Assert.False(HasInk(picture, 182, 0, 18, 140));
            Assert.False(HasInk(picture, 0, 0, 200, 18));
        }

        static bool HasInk(PixelBuffer picture, int x, int y, int width, int height)
        {
            for (int row = y; row < y + height; row++)
                if (picture.GetRow(0, row).Slice(4 * x, 4 * width).ContainsAnyExcept((byte)255))
                    return true;
            return false;
        }
    }

    [Theory]
    [InlineData("vertical-rl", "\u3042\u3044\u3046\u3001\u3048\u304A", "\u304B\u304D ab \u304F\u3051\u3002")]
    [InlineData("vertical-rl", "\u3042\u3044\u3046\u3001\u3048\u304A", "abc def")]
    public void A_vertical_page_reads_back_from_its_file(string mode, string first, string second)
    {
        using var book = new MemoryBook(
            ("a.xhtml", MemoryBook.Page($"<div style=\"writing-mode: {mode}\"><p>{first}</p><p>{second}</p></div>"))
        );
        BookPageOptions options = MemoryBook.SmallPages with
        {
            FontFamily = Japanese.Fonts[0].Family,
            Fonts = Japanese,
            Width = 300,
            Height = 300,
        };
        var file = new MemoryStream();
        BookPdf.Write(book, file, options);
        using PdfDocument pdf = PdfDocument.Open(file.ToArray());

        Assert.Equal(
            [first, second],
            pdf.Pages[0].GetText().Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        );
    }
}
