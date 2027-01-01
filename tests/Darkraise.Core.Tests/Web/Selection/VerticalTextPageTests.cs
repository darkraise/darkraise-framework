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

/// <summary>Whole vertical pages: what is painted, what a point finds and what a file of the page says agree.</summary>
[Trait("Category", "Webview")]
public sealed class VerticalTextPageTests
{
    private const string Font = "tests/assets/verification/conformance/fonts/cases/cff/darkraise-test-jp-regular.otf";

    private const string Style =
        "<style>body { margin: 0 } #x { font: 10px/20px WebBox; width: 200px; height: 100px } p { margin: 0 }</style>";

    private static (HtmlDocument Document, DocumentLayout Layout, HtmlElement Box) Load(string style, string content)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load($"{Style}<div id=x style='{style}'>{content}</div>");
        return (document, layout, document.GetElementById("x")!);
    }

    private static TextRunItem[] Runs(DocumentLayout layout) => [.. layout.Paint().Items.OfType<TextRunItem>()];

    [Theory]
    [InlineData("writing-mode: vertical-rl", "\u3042\u3044 abc \u3046", "\u3042\u3044:up  abc : \u3046:up")]
    [InlineData("writing-mode: vertical-rl; text-orientation: upright", "ab", "ab:up")]
    [InlineData("writing-mode: vertical-rl; text-orientation: sideways", "\u3042b", "\u3042b:")]
    public void Upright_letters_are_runs_of_their_own(string style, string text, string expected)
    {
        (_, DocumentLayout layout, _) = Load(style, text);

        Assert.Equal(
            expected.Replace(" ", ""),
            string.Join(' ', Runs(layout).Select(run => $"{run.Text}:{(run.Context?.IsUpright == true ? "up" : "")}"))
                .Replace(" ", "")
        );
    }

    [Theory]
    [InlineData("writing-mode: vertical-rl", "\u3042\u3044\u3046 abc \u3048\u304A \u304B\u304D")]
    [InlineData("writing-mode: vertical-lr", "\u3042\u3044\u3046 <b style='padding: 5px 0'>abc \u3048\u304A</b> \u304B\u304D")]
    [InlineData("writing-mode: vertical-rl; text-orientation: upright", "\u3042\u3044\u3046 abc \u3048\u304A")]
    public void Every_painted_letter_is_found_where_it_is(string style, string content)
    {
        (_, DocumentLayout layout, HtmlElement box) = Load(style, content);
        int letters = 0;
        foreach (TextRunItem run in Runs(layout))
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
                LayoutRect found = Assert.Single(TextBoxes.Of(layout, new() { [node] = (offset, offset + 1) }));
                Assert.Equal(-run.LineBottom, found.X, 0.01f);
                Assert.Equal(from, found.Y, 0.01f);
                Assert.Equal(offset, At(from + (to - from) * 0.2f));
                Assert.Equal(offset + 1, At(from + (to - from) * 0.8f));

                int At(float y) => TextPlaces.At(layout, box, 4 - run.Baseline, y)!.Value.At.Offset;
            }
        }
        Assert.InRange(letters, 8, 20);
    }

    // The baseline of a line goes through the middle of its letters, that of a run does not.
    [Theory]
    [InlineData("")]
    [InlineData("; text-orientation: upright")]
    [InlineData("; text-orientation: sideways")]
    public void An_ellipsis_stands_on_the_baseline_of_the_letters(string orientation)
    {
        (_, DocumentLayout layout, _) = Load(
            $"writing-mode: vertical-rl; overflow: hidden; white-space: nowrap; text-overflow: ellipsis{orientation}",
            "aaaaaaaaaaaaaaa"
        );

        TextRunItem[] runs = Runs(layout);

        Assert.Equal("\u2026", runs[1].Text);
        Assert.Equal(runs[0].Baseline, runs[1].Baseline);
        Assert.Equal(runs[0].Context?.IsUpright, runs[1].Context?.IsUpright);
    }

    // In Chrome 150 a line leaves gaps for turned letters and none for upright ones.
    [Fact]
    public void A_line_beside_upright_letters_has_no_gaps()
    {
        (_, DocumentLayout layout, _) = Load(
            "writing-mode: vertical-rl; text-orientation: upright; text-decoration: underline",
            "gjpq"
        );

        Assert.Null(Assert.Single(layout.Paint().Items.OfType<DecorationItem>()).SkippedInk);
    }

    [Theory]
    [InlineData("vertical-rl", "\u3042\u3044\u3046\u3001\u3048\u304A", "\u304B\u304D ab \u304F\u3051\u3002")]
    [InlineData("vertical-rl", "\u3042\u3044\u3046\u3001\u3048\u304A", "abc def")]
    public void A_vertical_page_reads_back_from_its_file(string mode, string first, string second)
    {
        using var book = new MemoryBook(
            ("a.xhtml", MemoryBook.Page($"<div style=\"writing-mode: {mode}\"><p>{first}</p><p>{second}</p></div>"))
        );
        FontCollection fonts = new FontCollectionBuilder().AddFile(RepositoryFiles.Path(Font)).Build();
        BookPageOptions options = MemoryBook.SmallPages with
        {
            FontFamily = fonts.Fonts[0].Family,
            Fonts = fonts,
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
