using Darkraise.Documents;
using Darkraise.Documents.Conversion;
using Darkraise.Documents.Rendering;
using Darkraise.Imaging;
using Darkraise.Pdf;

namespace Darkraise.Tests.Documents.Rendering;

public sealed class BookPdfTests
{
    private static PdfDocument Convert(IBook book, out BookPdfResult result, BookPageOptions? options = null)
    {
        var file = new MemoryStream();
        result = BookPdf.Write(book, file, options ?? MemoryBook.SmallPages);
        return PdfDocument.Open(file.ToArray());
    }

    [Fact]
    public void A_book_becomes_a_file_with_its_text_links_and_contents()
    {
        using var book = new MemoryBook(
            (
                "a.xhtml",
                MemoryBook.Page(
                    "<h1>One</h1><p>First words. <a href=\"b.xhtml#x\">on</a> <a href=\"https://example.org/\">out</a></p>"
                )
            ),
            ("b.xhtml", MemoryBook.Page("<p>Second</p><p style=\"break-before: page\" id=\"x\">Third office</p>"))
        )
        {
            Navigation =
            [
                new BookNavigationItem("Start", "a.xhtml", null, []),
                new BookNavigationItem("Part", null, null, [new BookNavigationItem("There", "b.xhtml", "x", [])]),
            ],
        };

        using PdfDocument pdf = Convert(book, out BookPdfResult result);

        Assert.Empty(result.IncompleteSections);
        Assert.Equal(result.PageCount, pdf.Pages.Count);
        Assert.Contains("First words. on", pdf.Pages[0].GetText().Text);
        Assert.Contains("Third office", pdf.Pages[^1].GetText().Text);
        Assert.Equal((150, 105), (pdf.Pages[0].Width, pdf.Pages[0].Height));
        Assert.Equal(["Start", "Part"], pdf.GetOutline().Select(item => item.Title));
        Assert.Equal(pdf.Pages.Count - 1, pdf.GetOutline()[1].Items[0].Destination?.PageIndex);
        Assert.Equal(pdf.Pages.Count - 1, pdf.GetOutline()[1].Destination?.PageIndex);
    }

    [Fact]
    public void Soft_hyphens_are_not_in_the_text()
    {
        using var book = new MemoryBook(("a.xhtml", MemoryBook.Page("<p>co\u00ADop\u00ADerate</p>")));
        using PdfDocument pdf = Convert(book, out _);

        Assert.Equal("cooperate", pdf.Pages[0].GetText().Text.Trim());
    }

    [Fact]
    public void Text_that_is_not_seen_is_found()
    {
        using var book = new MemoryBook(("a.xhtml", MemoryBook.Page("<p style=\"color: transparent\">Scanned</p>")));
        using PdfDocument pdf = Convert(book, out _);

        Assert.Equal("Scanned", pdf.Pages[0].GetText().Text.Trim());
    }

    [Fact]
    public void A_book_without_sections_is_refused()
    {
        using var book = new MemoryBook();
        Assert.Throws<MalformedFileException>(() => BookPdf.Write(book, new MemoryStream()));
    }
}
