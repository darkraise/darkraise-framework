using Darkraise.Css;
using Darkraise.Documents.Rendering;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Documents.Rendering;
using Darkraise.Tests.Layout.Painting;
using Darkraise.Text.Html.Core;
using Darkraise.Web;

namespace Darkraise.Tests.Layout.Inline;

/// <summary>Annotations beside their bases: what is painted, found and moved with them. Their boxes are compared with Chrome's.</summary>
[Trait("Category", "Webview")]
public sealed class RubyTests
{
    private const string Style =
        "<style>body { margin: 0; text-spacing-trim: space-all } p { margin: 0; font: 20px/40px WebBox; width: 200px }</style>";

    // The base has 8 characters behind 7 others, so that it and its annotation are on two lines.
    private const string Long =
        "<p id=p>\u6F22\u6F22\u6F22\u6F22\u6F22\u6F22<ruby id=r>\u5B57\u5B57\u5B57\u5B57\u5B57\u5B57\u5B57\u5B57"
        + "<rt id=t>\u304B\u3093\u3058\u304B</rt></ruby></p>";

    private static (HtmlDocument Document, DocumentLayout Layout, TextRunItem[] Runs) Load(string html)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(Style + html);
        DisplayList list = layout.Paint();
        Paint.AssertBalanced(list);
        return (document, layout, [.. list.Items.OfType<TextRunItem>()]);
    }

    [Theory]
    [InlineData("<p>\u6F22<ruby>\u5B57<rt>\u3058</rt></ruby>\u6F22</p>", "\u6F22 0 10; \u5B57 20 10; \u3058 25 0; \u6F22 40 10")]
    [InlineData("<p><ruby style='ruby-position: under'>\u5B57<rt>\u3058</rt></ruby></p>", "\u5B57 0 10; \u3058 5 30")]
    // A second annotation has an empty base, and a part that is no annotation stays hidden.
    [InlineData("<p><ruby>\u5B57<rp>(</rp><rt>\u3058</rt><rt>a</rt></ruby></p>", "\u5B57 0 10; \u3058 5 0; a 20 0")]
    // An annotation outside a ruby element is text of the line.
    [InlineData("<p>\u6F22<rt>\u5B57</rt></p>", "\u6F22 0 10; \u5B57 20 10")]
    // White space goes at the edges of a base and of an annotation.
    [InlineData("<p><ruby> \u5B57 <rt> \u3058 </rt> </ruby></p>", "\u5B57 0 10; \u3058 5 0")]
    public void Annotations_stand_beside_their_bases(string html, string expected)
    {
        (_, _, TextRunItem[] runs) = Load(html);

        Assert.Equal(
            expected,
            string.Join(
                "; ",
                runs.Where(run => !string.IsNullOrWhiteSpace(run.Text.Trim('\u200B')))
                    .Select(run => FormattableString.Invariant($"{run.Text.Trim()} {run.X:0.#} {run.LineTop:0.#}"))
            )
        );
    }

    [Theory]
    [InlineData(
        "<p id=p>\u6F22<ruby>\u5B57\u5B57<rt>\u304B\u3093</rt></ruby>\u6F22<ruby>\u5B57<rt>\u304B\u3093\u3058\u304B</rt></ruby></p>",
        11
    )]
    [InlineData(Long, 18)]
    public void Every_painted_letter_is_found_where_it_is(string html, int expected)
    {
        (_, DocumentLayout layout, TextRunItem[] runs) = Load(html);
        int letters = 0;
        foreach (TextRunItem run in runs)
        {
            var places = RunPlaces.Of(run);
            for (int i = 0; i < run.Text.Length; i++)
            {
                letters++;
                HtmlTextNode node = run.Node!;
                int offset = run.Offsets?[i] ?? i;
                (float from, float to) = (places.StartOf(run.Advances, 0, i), places.StartOf(run.Advances, 0, i + 1));
                float y = (run.LineTop + run.LineBottom) / 2;
                LayoutRect found = Assert.Single(TextBoxes.Of(layout, new() { [node] = (offset, offset + 1) }));
                Assert.Equal((from, run.LineTop), (found.X, found.Y));
                HtmlElement hit = layout.Paint().HitTest(from + 1, y)!;
                Assert.Same(node.ParentNode, hit);
                TextPlace place = TextPlaces.At(layout, hit, from + 1, y)!.Value;
                Assert.Equal((node, offset), (place.At.Node, place.At.Offset));
            }
        }
        Assert.Equal(expected, letters);
    }

    [Fact]
    public void An_annotation_has_a_rectangle_for_each_line_of_its_base()
    {
        (HtmlDocument document, DocumentLayout layout, _) = Load(Long);

        Assert.Equal(
            [new LayoutRect(120, 0, 80, 10), new LayoutRect(0, 40, 80, 10)],
            layout.PartsOf(document.GetElementById("t")!)
        );
    }

    // Hangul and other letters keep their places in a justified line, where ideographs take room on both sides.
    [Theory]
    [InlineData("\uAC00\uAC00 \uAC00\uAC00 \uAC00\uAC00\uAC00\uAC00\uAC00", "0 20 40 67.5 87.5 107.5 135")]
    [InlineData("\u6F22\u6F22aa\u6F22\u6F22\u6F22aaaaa", "0 23 46 66 89 112 135")]
    public void Ideographs_alone_are_spread_besides_spaces(string text, string expected)
    {
        (HtmlDocument document, DocumentLayout layout, _) = Load($"<p id=p style='width: 155px; text-align: justify'>{text}</p>");
        var node = (HtmlTextNode)document.GetElementById("p")!.FirstChild!;
        IEnumerable<LayoutRect> places = Enumerable
            .Range(0, text.Length)
            .Select(i => TextBoxes.Of(layout, new() { [node] = (i, i + 1) }).FirstOrDefault())
            .Where(box => box.Y < 40 && box.Width > 0);

        Assert.Equal(expected, string.Join(' ', places.Select(box => FormattableString.Invariant($"{box.X:0.#}"))));
    }

    [Theory]
    [InlineData("vertical-rl")]
    [InlineData("vertical-lr")]
    [InlineData("horizontal-tb")]
    public void An_annotation_is_on_the_page_of_its_base(string mode)
    {
        string lines = string.Concat(
            Enumerable.Range(0, 30).Select(i => $"<p><ruby><a id=b{i}>\u6F22</a><rt><a id=t{i}>{i}</a></rt></ruby></p>")
        );
        var book = new MemoryBook(
            (
                "a.xhtml",
                MemoryBook.Page(lines, $"<style>html {{ writing-mode: {mode} }} p {{ margin: 0; line-height: 30px }}</style>")
            )
        );
        using BookPages pages = new BookRenderer(book, MemoryBook.SmallPages).Open(0);

        Assert.True(pages.Count > 2);
        Assert.All(Enumerable.Range(0, 30), i => Assert.Equal(pages.FindPage($"b{i}"), pages.FindPage($"t{i}")));
    }

    [Fact]
    public void Annotations_in_annotations_and_long_bases_end()
    {
        string nested = string.Concat(Enumerable.Repeat("<ruby>\u6F22<rt>", 100)) + "\u3058";
        string wide =
            $"<ruby>{string.Concat(Enumerable.Repeat("<i>\u6F22</i>", 5000))}<rt>{new string('\u3058', 5000)}</rt></ruby>";

        (_, _, TextRunItem[] runs) = Load($"<p>{nested}</p>");
        Assert.Equal(101, runs.Length);
        (_, _, runs) = Load($"<p>{wide}</p>");
        Assert.Equal(5000, runs.Where(run => run.Text[0] == '\u3058').Sum(run => run.Text.Length));
    }
}
