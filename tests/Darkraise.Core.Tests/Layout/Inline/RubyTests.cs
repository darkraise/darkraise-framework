using Darkraise.Css;
using Darkraise.Documents.Rendering;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Documents.Rendering;
using Darkraise.Tests.Layout.Painting;
using Darkraise.Text.FontCollections;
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

    private static BookPageOptions SmallPages { get; } =
        MemoryBook.SmallPages with
        {
            FontFamily = "WebBox",
            Fonts = new FontCollectionBuilder()
                .AddFile(RepositoryFiles.Path("tests/assets/verification/webview/WebBox.ttf"))
                .Build(),
        };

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

    // Each line has as much of the annotation as of what is left of the base, and at least one place to break; as in Chrome.
    [Theory]
    [InlineData(
        "width: 60px",
        "<ruby>漢漢漢漢漢漢漢漢漢漢漢漢<rt>1き</rt></ruby>",
        "1@0 漢漢漢@10 き@40 漢漢漢@50 漢漢漢@90 漢漢漢@130"
    )]
    [InlineData(
        "",
        "In <ruby>the United Nations Organization<rt>UN is the acronym</rt></ruby>",
        "In@10 UN@0 the@10 is@40 United@50 the@80 Nations@90 acronym@120 Organization@130"
    )]
    // The outer annotation begins with the first of the inner pairs.
    [InlineData(
        "width: 60px",
        "漢漢<ruby><ruby>東<rt>と</rt></ruby><ruby>南<rt>な</rt></ruby><rt>southeast</rt></ruby>",
        "漢漢@10 southeast@30 と@40 東@50 な@80 南@90"
    )]
    // An annotation inside another goes with its own part.
    [InlineData(
        "width: 100px",
        "<ruby>漢漢漢漢漢漢漢漢<rt>かかかかか<ruby>き<rt>x</rt></ruby>きき</rt></ruby>",
        "かかかかか@0 漢漢漢漢漢@10 x@35 き@40 きき@40 漢漢漢@50"
    )]
    // A block in the base has a line of its own, and the annotation stands beside what is around it.
    [InlineData("", "<ruby><i style='display: block'>漢</i><rt>か</rt></ruby>", "漢@10 か@40")]
    [InlineData(
        "width: 100px",
        "<ruby><i style='display: block'>漢漢漢漢漢</i>漢漢漢漢漢<rt><b>かかかかかか</b>きき</rt></ruby>",
        "漢漢漢漢漢@10 かかかかかか@40 きき@40 漢漢漢漢漢@50"
    )]
    // Nothing of a base is shown at its end, or at all.
    [InlineData("white-space: pre-wrap", "漢<ruby>漢字   <rt>かんじかん</rt></ruby>", "かんじかん@0 漢@10 漢字@10")]
    [InlineData("", "漢<ruby><span></span><rt>x</rt></ruby>漢", "x@0 漢@10 漢@10")]
    [InlineData("", "x <ruby><ruby><span></span><rt>r</rt></ruby>YZ<rt>R</rt></ruby>", "R@0 r@10 x@20 YZ@20")]
    [InlineData("direction: rtl", "不<ruby>漢<rt></rt>字<rt>か</rt></ruby>", "か@0 不@10 漢@10 字@10")]
    // A float with its first line too narrow for the first try, which takes the annotation back.
    [InlineData(
        "width: 120px",
        "<i style='float: left; width: 20px; height: 70px'></i><i style='float: right; clear: left; width: 40px; height: 30px'></i>"
            + "<ruby>漢漢漢漢漢漢漢漢漢漢漢漢漢漢<rt><b>かかかかかかかか</b>きききき</rt></ruby>",
        null
    )]
    public void Annotations_are_shared_among_the_lines_of_their_bases(string style, string html, string? expected)
    {
        (_, _, TextRunItem[] runs) = Load($"<p style='{style}'>{html}</p>");
        var shown = runs.Where(run => run.Text.Trim('\u200B', ' ').Length > 0).ToList();

        if (expected is not null)
            Assert.Equal(
                expected.Split(' ').Order(StringComparer.Ordinal),
                shown
                    .Select(run => FormattableString.Invariant($"{run.Text.Trim('\u200B', ' ')}@{run.LineTop:0.#}"))
                    .Order(StringComparer.Ordinal)
            );
        else
            Assert.Equal((14, 8, 4), (Count('漢'), Count('か'), Count('き')));

        int Count(char c) => shown.Sum(run => run.Text.Count(x => x == c));
    }

    [Theory]
    [InlineData("<div style='display: flex; font: 20px/40px WebBox'><ruby>漢<rt>か</rt></ruby></div>")]
    [InlineData("<p><ruby style='float: left'>漢<rt>か</rt></ruby></p>")]
    public void A_ruby_that_is_a_block_keeps_its_annotation(string html)
    {
        (HtmlDocument document, DocumentLayout layout, TextRunItem[] runs) = Load(html);

        Assert.Equal("block ruby", layout.BoxOf(document.QuerySelector("ruby")!)!.Style.GetPropertyValue("display"));
        Assert.True(Array.Find(runs, run => run.Text == "か")!.LineTop < Array.Find(runs, run => run.Text == "漢")!.LineTop);
    }

    [Fact]
    public void An_annotation_that_cannot_break_takes_linear_time()
    {
        (_, _, TextRunItem[] runs) = Load(
            $"<p style='width: 20px'><ruby>{new string('漢', 40_000)}<rt>{new string('a', 40_000)}</rt></ruby></p>"
        );

        Assert.Equal(40_000, runs.Sum(run => run.Text.Count(c => c == 'a')));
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
        using BookPages pages = new BookRenderer(book, SmallPages).Open(0);

        Assert.True(pages.Count > 2);
        Assert.All(Enumerable.Range(0, 30), i => Assert.Equal(pages.FindPage($"b{i}"), pages.FindPage($"t{i}")));
    }

    // Three pages with one annotation on all of them, and one in it.
    [Theory]
    [InlineData("vertical-rl")]
    [InlineData("vertical-lr")]
    [InlineData("horizontal-tb")]
    public void Every_part_of_an_annotation_is_on_the_page_of_its_line(string mode)
    {
        string ruby = string.Concat(Enumerable.Range(0, 200).Select(i => $"<a href='#b{i}'>\u6F22</a>"));
        string annotation = string.Concat(
            Enumerable
                .Range(0, 200)
                .Select(i =>
                    i % 20 == 10
                        ? $"<ruby><a href='#t{i}'>\u3058</a><rt><a href='#n{i}'>x</a></rt></ruby>"
                        : $"<a href='#t{i}'>\u3058</a>"
                )
        );
        var book = new MemoryBook(
            (
                "a.xhtml",
                MemoryBook.Page(
                    $"<p><ruby>{ruby}<rt>{annotation}</rt></ruby></p>",
                    $"<style>html {{ writing-mode: {mode} }} p {{ line-height: 30px }}</style>"
                )
            )
        );
        using BookPages pages = new BookRenderer(book, SmallPages).Open(0);
        var of = Enumerable
            .Range(0, pages.Count)
            .SelectMany(page => pages.GetLinks(page).Select(link => (Name: link.Fragment!, page)))
            .GroupBy(link => link.Name)
            .ToDictionary(group => group.Key, group => group.Select(link => link.page).Distinct().ToArray());

        Assert.True(pages.Count > 2);
        Assert.All(Enumerable.Range(0, 200), i => Assert.Single(of[$"t{i}"]));
        Assert.All(Enumerable.Range(0, 200), i => Assert.InRange(of[$"t{i}"][0] - of[$"b{i}"][0], -1, 1));
        Assert.All(Enumerable.Range(0, 10), i => Assert.Equal(of[$"t{20 * i + 10}"], of[$"n{20 * i + 10}"]));
        for (int i = 1; i < 200; i++)
            Assert.True(of[$"t{i}"][0] >= of[$"t{i - 1}"][0]);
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
