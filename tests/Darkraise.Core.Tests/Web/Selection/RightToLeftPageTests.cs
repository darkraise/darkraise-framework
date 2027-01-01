using Darkraise.Documents.Conversion;
using Darkraise.Documents.Rendering;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Pdf;
using Darkraise.Tests.Documents.Rendering;
using Darkraise.Tests.Layout;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Web.Selection;

/// <summary>Whole pages from right to left: what is painted, what a point finds and what a copied text says agree.</summary>
[Trait("Category", "Webview")]
public sealed class RightToLeftPageTests
{
    private const string Style =
        "<style>body { margin: 0 } p { margin: 0; padding: 10px 0; font: 16px/20px WebBox; width: 200px }</style>";

    [Theory]
    [InlineData("<p id=p dir=rtl>\u05D0\u05D1\u05D2 abc \u05D3\u05D4\u05D5 (12) \u05D6\u05D7 def \u05D8\u05D9</p>")]
    [InlineData("<p id=p>abc \u05D0\u05D1\u05D2 (\u05D3\u05D4) 12 def \u05D5\u05D6 ghi</p>")]
    [InlineData("<p id=p dir=rtl>\u05D0\u05D1 <b style='padding: 0 5px'>ab \u05D2\u05D3 cd</b> \u05D4\u05D5</p>")]
    [InlineData(
        "<p id=p dir=rtl style='text-align: justify'>\u05D0\u05D1 \u05D2 ab \u05D3\u05D4 \u05D5 \u05D6 \u05D7\u05D8 cd \u05D9</p>"
    )]
    [InlineData("<p id=p dir=rtl style='letter-spacing: 3px'>\u05D0\u05D1 ab \u05D2\u05D3</p>")]
    public void Every_painted_letter_is_found_where_it_is(string html)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(Style + html);
        HtmlElement p = document.GetElementById("p")!;
        int letters = 0;
        foreach (TextRunItem run in layout.Paint().Items.OfType<TextRunItem>())
        {
            var places = RunPlaces.Of(run);
            for (int i = 0; i < run.Text.Length; i++)
            {
                if (run.Text[i] == ' ' || run.Node is not { } node)
                    continue;
                letters++;
                int offset = run.Offsets![i];
                float from = places.StartOf(run.Advances, 0, i);
                float to = places.StartOf(run.Advances, 0, i + 1);
                LayoutRect box = Assert.Single(TextBoxes.Of(layout, new() { [node] = (offset, offset + 1) }));
                Assert.Equal(Math.Min(from, to), box.X, 0.01f);
                Assert.Equal(Math.Abs(to - from), box.Width, 0.01f);
                Assert.Equal(offset, At(from + (to - from) * 0.2f));
                Assert.Equal(offset + 1, At(from + (to - from) * 0.8f));

                int At(float x) => TextPlaces.At(layout, p, x, run.Baseline - 4)!.Value.At.Offset;
            }
        }
        Assert.InRange(letters, 6, 40);
    }

    [Fact]
    public void A_page_from_right_to_left_reads_back_from_its_file()
    {
        const string Font = "tests/assets/verification/conformance/shaping/cases/text-rendering-tests/FDArrayTest257.otf";
        string[] lines =
        [
            "\u05D0\u05D1\u05D2 (\u05D3\u05D4) \u05D5",
            "\u05D0\u05D1 123 \u05D2\u05D3",
            "\u0627\u0628\u062A (\u062B) \u062C",
            "\u05D0\u05D1 ab \u05D2\u05D3",
            "an English line",
        ];
        using var book = new MemoryBook(
            ("a.xhtml", MemoryBook.Page($"<div dir=\"rtl\">{string.Concat(lines.Select(line => $"<p>{line}</p>"))}</div>"))
        );
        FontCollection fonts = new FontCollectionBuilder().AddFile(RepositoryFiles.Path(Font)).Build();
        BookPageOptions options = MemoryBook.SmallPages with { FontFamily = fonts.Fonts[0].Family, Fonts = fonts, Width = 400 };
        var file = new MemoryStream();
        BookPdf.Write(book, file, options);
        using PdfDocument pdf = PdfDocument.Open(file.ToArray());

        Assert.Equal(
            lines,
            pdf.Pages[0].GetText().Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
        );
    }
}
