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

    // Arabic letters join over the border of an element, unless it isolates its text.
    [Theory]
    [InlineData("b", "|\u0633\u0644 \u0644|\u0644 \u0644\u0633|")]
    [InlineData("bdi", "| | |")]
    public void Letters_join_over_a_border_that_does_not_isolate(string tag, string expected)
    {
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            Style + $"<p dir=rtl>\u0644<{tag} style='color: red'>\u0633</{tag}>\u0644</p>"
        );

        string contexts = string.Join(
            ' ',
            layout.Paint().Items.OfType<TextRunItem>().Select(run => $"{run.Context!.Before}|{run.Context.After}")
        );

        Assert.Equal(expected, contexts);
    }

    // Chrome 150's client rectangles of the same ranges, as x+width on each line from the left, those that touch in one.
    [Theory]
    [InlineData("rtl", 1, 6, "0:88+32 0:136+48")]
    [InlineData("rtl", 5, 10, "0:40+48 0:104+32")]
    [InlineData("rtl", 9, 15, "0:24+32 20:152+48")]
    [InlineData("rtl", 13, 22, "20:24+32 20:72+112")]
    [InlineData("rtl", 0, 26, "0:24+176 20:24+176 40:168+32")]
    [InlineData("ltr", 1, 6, "0:16+48 0:160+32")]
    [InlineData("ltr", 5, 10, "0:96+80")]
    [InlineData("ltr", 9, 15, "0:64+48 20:0+32")]
    [InlineData("ltr", 13, 22, "20:0+144")]
    [InlineData("ltr", 0, 26, "0:0+192 20:0+144 40:0+48")]
    public void A_range_covers_what_it_covers_in_Chrome(string dir, int from, int to, string expected)
    {
        string text =
            dir == "rtl"
                ? "\u05D0\u05D1\u05D2 abc \u05D3\u05D4\u05D5 (12) \u05D6\u05D7 def \u05D8\u05D9"
                : "abc \u05D0\u05D1\u05D2 (\u05D3\u05D4) 12 def \u05D5\u05D6 ghi";
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<style>body {{ margin: 0 }} p {{ margin: 0; font: 16px/20px WebBox; width: 200px }}</style><p id=p dir={dir}>{text}</p>"
        );
        var node = (HtmlTextNode)document.GetElementById("p")!.ChildNodes.First();

        var spans = new List<(float Top, float Left, float Right)>();
        foreach (
            LayoutRect box in TextBoxes
                .Of(layout, new() { [node] = (from, to) })
                .OrderBy(box => MathF.Floor(box.Y / 20))
                .ThenBy(box => box.X)
        )
        {
            float top = MathF.Floor(box.Y / 20) * 20;
            if (spans is [.., var last] && last.Top == top && box.X - last.Right < 0.1f)
                spans[^1] = last with { Right = Math.Max(last.Right, box.Right) };
            else
                spans.Add((top, box.X, box.Right));
        }

        Assert.Equal(
            expected,
            string.Join(' ', spans.Select(span => $"{span.Top}:{MathF.Round(span.Left)}+{MathF.Round(span.Right - span.Left)}"))
        );
    }

    // As it is searched for, and where it is seen: on one line in two places, and over the end of a line.
    [Theory]
    [InlineData("abc \u05D3")]
    [InlineData("12) \u05D6\u05D7 d")]
    public void A_match_over_both_directions_is_its_letters(string wanted)
    {
        const string Text = "\u05D0\u05D1\u05D2 abc \u05D3\u05D4\u05D5 (12) \u05D6\u05D7 def \u05D8\u05D9";
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(Style + $"<p id=p dir=rtl>{Text}</p>");
        var node = (HtmlTextNode)document.GetElementById("p")!.ChildNodes.First();
        int start = Text.IndexOf(wanted, StringComparison.Ordinal);
        var find = new TextFind(wanted, matchCase: true);

        find.Search(layout, () => false);

        Assert.Equal(1, find.Count);
        LayoutRect first = TextBoxes.Of(layout, new() { [node] = (start, start + 1) }).Single();
        LayoutRect match = find.BoxOf(0)!.Value;
        Assert.InRange(first.X, match.X - 0.1f, match.Right);
        Assert.InRange(first.Y, match.Y - 0.1f, match.Bottom);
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
