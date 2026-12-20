using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Inline;

[Trait("Category", "Webview")]
public sealed class InlineLayoutTests
{
    private static LayoutBox BoxOf(DocumentLayout layout, HtmlElement element) =>
        Boxes(layout.Root!).First(b => ReferenceEquals(b.Element, element));

    private static IEnumerable<LayoutBox> Boxes(LayoutBox box) => box.Children.SelectMany(Boxes).Prepend(box);

    // The min-content width of text that cannot break holds its spaces; breakable text's ends before a space.
    [Theory]
    [InlineData("nowrap", 128)]
    [InlineData("normal", 32)]
    public void Min_content_widths_keep_the_spaces_of_unbreakable_text(string whiteSpace, float width)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:grid;grid-template-columns:min-content'><div id=d style='white-space:{whiteSpace}'>ab cd ef</div></div>"
        );
        Assert.Equal(width, layout.BorderBox(document.GetElementById("d")!)!.Value.Width);
    }

    [Theory]
    [InlineData("pre", 3)]
    [InlineData("pre-wrap", 3)]
    [InlineData("pre-line", 3)]
    [InlineData("normal", 1)]
    public void A_windows_line_ending_is_one_line_break(string whiteSpace, int lines)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=a style='font-size:10px;line-height:10px;white-space:{whiteSpace}'>a\r\nb\r\nc</div></body>"
        );
        Assert.Equal(lines * 10f, layout.BorderBox(document.GetElementById("a")!)!.Value.Height);
    }

    [Fact]
    public void Text_overflow_marks_the_first_character_past_the_ellipsis()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=d style='width:160px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis'>abcdefghijklmnop</div>"
        );
        LineBox line = Assert.Single(BoxOf(layout, document.GetElementById("d")!).Lines!);
        Assert.Equal(9, line.EllipsisAt);
        Assert.Equal(144, line.EllipsisX);
        Assert.Equal(256, line.ContentWidth);
    }

    [Fact]
    public void Line_clamp_ends_the_height_at_its_last_line_and_marks_its_end()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=d style='display:-webkit-box;-webkit-box-orient:vertical;-webkit-line-clamp:2;overflow:hidden;width:160px'>aaaa bbbb cccc dddd eeee ffff</div>"
        );
        LayoutBox box = BoxOf(layout, document.GetElementById("d")!);
        Assert.Equal(3, box.Lines!.Count);
        Assert.Equal(32, box.Height);
        Assert.Equal(-1, box.Lines[0].EllipsisAt);
        Assert.Equal(19, box.Lines[1].EllipsisAt);
        Assert.Equal(144, box.Lines[1].EllipsisX);
    }

    [Fact]
    public void Decorations_propagate_to_text_but_not_into_inline_blocks()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=d style='text-decoration:underline'>a <span id=s style='text-decoration:line-through'>b</span> <span id=i style='display:inline-block'>c</span></div>"
        );
        LayoutBox div = BoxOf(layout, document.GetElementById("d")!);
        LayoutBox span = BoxOf(layout, document.GetElementById("s")!);
        LayoutBox block = BoxOf(layout, document.GetElementById("i")!);
        Assert.Equal([div.Style], div.Children[0].Decorations);
        Assert.Equal([div.Style, span.Style], span.Children[0].Decorations);
        Assert.Empty(block.Children[0].Decorations);
    }

    [Fact]
    public void Justified_lines_spread_their_spaces_but_the_last_line_does_not()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><p id=p style='width:160px;text-align:justify;margin:0'>aa bb cc dd ee ff</p>"
        );
        LayoutBox box = BoxOf(layout, document.GetElementById("p")!);
        Assert.Equal(2, box.Lines!.Count);
        Assert.Equal(160, box.Lines[0].ContentWidth);
        Assert.Equal(16, box.Lines[0].Expansion);
        Assert.Equal(0, box.Lines[1].Expansion);
    }

    // Each was quadratic, minutes at these sizes: a run of preserved spaces, and the inline boxes of one line.
    [Fact]
    public void A_long_run_of_preserved_spaces_lays_out()
    {
        const int Spaces = 1_000_000;
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=d style='white-space:pre-wrap'>a{new string(' ', Spaces)}b</div>"
        );
        LayoutBox box = BoxOf(layout, document.GetElementById("d")!);
        Assert.Equal(2, box.Lines!.Count);
        Assert.Equal(Spaces + 2, box.Inline!.Text.Length);
    }

    [Theory]
    [InlineData("baseline")]
    [InlineData("top")]
    [InlineData("bottom")]
    public void A_line_of_many_inline_boxes_lays_out(string align)
    {
        const int Spans = 100_000;
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<style>i {{ vertical-align: {align} }}</style><body style='margin:0'><div id=d style='white-space:nowrap'>{string.Concat(Enumerable.Repeat("<i>a</i>", Spans))}<b id=last>b</b></div>"
        );
        Assert.Single(BoxOf(layout, document.GetElementById("d")!).Lines!);
        Assert.Equal(Spans * 16f, layout.BorderBox(document.GetElementById("last")!)!.Value.X);
    }

    [Fact]
    public void Generated_boxes_are_flex_grid_and_table_containers()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>.b::before{content:'ab';display:grid;place-items:center;width:100px;height:50px}"
                + ".c::after{content:'';display:table;clear:both}</style>"
                + "<body style='margin:0'><div id=b class=b></div><div id=c class=c>x</div>"
        );
        LayoutBox badge = BoxOf(layout, document.GetElementById("b")!).Children[0];
        LayoutBox label = Assert.Single(badge.Children);
        Assert.Equal((34f, 17f, 32f), (label.X, label.Y, label.Width));
        Assert.Equal(16, BoxOf(layout, document.GetElementById("c")!).Height);
    }

    // A ::before or ::after has a box only where a rule that sets content matches it, through var() too.
    [Fact]
    public void Generated_content_needs_a_rule_that_sets_content()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>*::before,*::after{box-sizing:border-box} .v{--t:'ab'} .v::before{content:var(--t)} .n::after{color:red}</style>"
                + "<body style='margin:0'><div id=v class=v></div><div id=n class=n></div>"
        );
        LayoutBox generated = Assert.Single(BoxOf(layout, document.GetElementById("v")!).Children);
        Assert.Equal("ab", Assert.Single(generated.Children).Text);
        Assert.Empty(BoxOf(layout, document.GetElementById("n")!).Children);
    }

    // Chrome: the items at x 0 and 26 with their 10 px gap, the cells at 0 and 16.
    [Theory]
    [InlineData("display:flex;gap:10px", "", 26)]
    [InlineData("display:inline-table;border-spacing:0", "display:table-cell", 16)]
    public void White_space_between_items_and_table_parts_makes_no_box_whatever_white_space_is(
        string container,
        string item,
        float second
    )
    {
        foreach (string whiteSpace in new[] { "normal", "pre", "pre-wrap", "pre-line" })
        {
            (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
                $"<body style='margin:0'><div id=f style='{container};white-space:{whiteSpace}'>\n  <b style='{item}'>a</b>\n  <b id=b style='{item}'>b</b>\n</div>"
            );
            Assert.Equal(second, layout.BorderBox(document.GetElementById("b")!)!.Value.X);
            Assert.Equal(16, layout.BorderBox(document.GetElementById("f")!)!.Value.Height);
        }
    }

    // Chrome's height of a block holding text, an inline with these blocks, and text.
    [Theory]
    [InlineData("<div style='margin:20px 0'></div>", 52)]
    [InlineData("<div style='margin:20px 0'></div><div style='margin:30px 0'>x</div>", 108)]
    [InlineData("<div style='margin:-5px 0 10px'>x</div><div style='margin:-4px 0'>x</div>", 61)]
    public void Blocks_in_an_inline_collapse_their_margins_and_an_empty_ones_collapse_through_it(string blocks, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=c>t<span style='padding:0 5px'>{blocks}</span>u</div>"
        );
        Assert.Equal(height, layout.BorderBox(document.GetElementById("c")!)!.Value.Height);
    }
}
