using Darkraise.Css;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Tests.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

// What a pass of layout and painting may take: past a size the rest is left out and named once, past its time it ends.
[Trait("Category", "Webview")]
public sealed class LayoutBudgetTests
{
    internal sealed class Meter : ISelectorMeter
    {
        public long Steps { get; private set; }

        public long Most { get; set; } = long.MaxValue;

        public void Step(int count)
        {
            Assert.True(count >= 0);
            Steps += count;
            if (Steps > Most)
                throw new PassEndedException();
        }

        public void Allocate(long bytes) { }
    }

    internal static DocumentLayout Lay(string html, Meter? meter = null, int part = 1)
    {
        HtmlDocument document = HtmlDocument.Parse(html);
        using var styles = new StyleEngine(document, new CssMedia { ViewportWidth = 400, ViewportHeight = 300 })
        {
            Meter = meter,
        };
        return DocumentLayout.Run(
            document,
            styles,
            WebUnitLayout.Measurer(),
            SimpleLineBreaker.Instance,
            400,
            300,
            budget: new LayoutBudget(meter, part)
        );
    }

    private static long StepsOf(string html)
    {
        var meter = new Meter();
        Lay(html, meter).Paint();
        return meter.Steps;
    }

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    [Theory]
    [InlineData("<p>text</p>", 500)]
    [InlineData("<p>a text longer than the room left for every one of them</p>", 200)]
    [InlineData("<table><tr><td>cell</table>", 300)]
    public void Boxes_past_the_budget_are_left_out_and_reported_once(string part, int count)
    {
        DocumentLayout layout = Lay("<b id=first>first</b>" + Repeat(part, count) + "<i id=last>last</i>", part: 2048);
        Assert.Equal(1, Assert.Single(layout.Issues, issue => issue.Kind == LayoutIssueKind.ContentSize).Count);
        DisplayList list = layout.Paint();
        Paint.AssertBalanced(list);
        Assert.Equal("first", list.HitTest(12, 12)?.Id);
        Assert.DoesNotContain(list.Items, item => item.Element?.Id == "last");
    }

    [Fact]
    public void Text_is_cut_to_what_fits_between_characters()
    {
        var budget = new LayoutBudget(meter: null, part: 8192);
        string text = "a" + Repeat("\U0001F600", 5000);
        string shown = budget.TakeText(text);
        Assert.True(budget.IsContentCut);
        Assert.InRange(shown.Length, 100, 5000);
        Assert.Equal(1, shown.Length % 2);
        Assert.Equal("", budget.TakeText("more"));
    }

    [Fact]
    public void Lines_past_the_budget_are_left_unbroken_with_every_box_placed()
    {
        string words = Repeat("some words ", 300);
        DocumentLayout layout = Lay(
            $"<div style='width:50px'>{words}<b>{words}<div id=d style='height:20px'></div>end</b></div>",
            part: 1024
        );
        Assert.Equal(1, Assert.Single(layout.Issues, issue => issue.Kind == LayoutIssueKind.LineSize).Count);
        DisplayList list = layout.Paint();
        Paint.AssertBalanced(list);
        TextRunItem end = Assert.Single(list.Items.OfType<TextRunItem>(), run => run.Text == "end");
        TextRunItem[] runs = [.. list.Items.OfType<TextRunItem>()];
        Assert.InRange(runs.Length, 100, 2000);
        Assert.All(runs, run => Assert.True(run.Baseline <= end.Baseline));
        Assert.True(runs.Sum(run => run.Text.Length) > words.Length * 1.8);
    }

    // Four times the floats may take at most about four times the work, however they lie.
    [Theory]
    [InlineData("<i style='float:left;width:9px;height:9px'></i>", "text")]
    [InlineData("<i style='float:left;width:9px;height:9px'></i>a ", "")]
    [InlineData("<i style='float:left;width:390px;height:9px'></i><i style='float:right;width:390px;height:9px'></i>", "text")]
    [InlineData(
        "<i style='float:left;clear:left;width:9px;height:99px'></i><i style='float:right;width:300px;height:9px'></i>",
        "a b"
    )]
    [InlineData("<i style='float:left;width:200px;height:1px'></i><p style='overflow:hidden;width:300px'>a</p>", "")]
    [InlineData("<div style='margin:1px'><i style='float:left;width:9px;height:9px'></i></div>", "text")]
    [InlineData("<div><i style='float:left;width:9px;height:9px'></i> </div>", "")]
    public void The_work_for_floats_grows_with_their_number(string part, string end)
    {
        long few = StepsOf(Repeat(part, 200) + end);
        long many = StepsOf(Repeat(part, 800) + end);
        Assert.InRange(many, few, few * 6);
    }

    [Theory]
    [InlineData("<div style='display:inline-grid'>")]
    [InlineData("<div style='display:grid;grid-auto-flow:column'>")]
    [InlineData("<div style='display:flex'><div style='display:grid'>")]
    public void The_work_for_grids_around_a_ratio_does_not_double_with_each(string start)
    {
        string Page(int depth) => Repeat(start + "<i style='aspect-ratio:1;display:block;height:100%'>a</i>", depth);
        long few = StepsOf(Page(9));
        Assert.InRange(StepsOf(Page(15)), few, few * 8);
    }

    [Theory]
    [InlineData("box-shadow", "0 0 1px red")]
    [InlineData("text-shadow", "0 0 1px red")]
    [InlineData("background", "linear-gradient(red, blue)")]
    public void A_display_list_past_its_size_is_cut_and_reported_once(string property, string layer)
    {
        string layers = string.Join(",", Enumerable.Repeat(layer, 200));
        DocumentLayout layout = Lay(
            $"<style>p {{ {property}: {layers}; overflow: hidden }}</style><p>a</p>" + Repeat("<p>b</p>", 200) + "<p>last</p>"
        );
        Assert.Equal(DisplayListCut.None, layout.Paint().Cut);
        foreach (int _ in Enumerable.Range(0, 2))
        {
            DisplayList list = layout.Paint(500_000);
            Assert.Equal(DisplayListCut.Size, list.Cut);
            Paint.AssertBalanced(list);
            Assert.InRange(list.Items.Count, 50, 5000);
            Assert.DoesNotContain(list.Items.OfType<TextRunItem>(), run => run.Text == "last");
        }
        Assert.Equal(1, Assert.Single(layout.Issues).Count);
        Assert.Equal(LayoutIssueKind.DisplaySize, layout.Issues[0].Kind);
    }

    // What is worked out for each box counts, however long one value makes it, and boxes that share a style work it out once.
    [Theory]
    [InlineData("transform:", "rotate(1deg)", " ", ";background:red")]
    [InlineData("width:min(", "1px", ",", ")")]
    [InlineData("margin-left:min(100%,", "1px", ",", ")")]
    [InlineData("font-family:", "a", ",", "")]
    [InlineData("text-shadow:", "0 0 red", ",", "")]
    [InlineData("background-image:", "none", ",", "")]
    [InlineData("content:", "''", " ", "")]
    public void A_long_value_is_counted(string start, string part, string separator, string end)
    {
        string Page(int parts, int boxes) =>
            $"<style>p::before {{ content: 'a' }} p, p::before {{ {start}{string.Join(separator, Enumerable.Repeat(part, parts))}{end} }}</style>"
            + Repeat("<p>a</p>", boxes);
        long steps = StepsOf(Page(4000, 1)) - StepsOf(Page(2, 1));
        Assert.True(steps > 3900, $"{steps} steps");
        if (start[0] is 't' or 'w' or 'm' && !start.StartsWith("text", StringComparison.Ordinal))
            Assert.InRange(StepsOf(Page(4000, 100)) - StepsOf(Page(2, 100)), steps, steps * 2);
    }

    [Theory]
    [InlineData("<g transform='", "rotate(1) ", "'/>")]
    [InlineData("<rect width='", "          ", "9'/>")]
    [InlineData("<path d='", "M0 0 L1 1 ", "'/>")]
    public void The_text_of_a_drawing_is_counted_when_its_shapes_are_read(string start, string part, string end)
    {
        long Steps(int parts)
        {
            var meter = new Meter();
            HtmlDocument document = HtmlDocument.Parse($"<svg id=s>{Repeat(start + Repeat(part, parts) + end, 5)}</svg>");
            using var styles = new StyleEngine(document);
            HtmlElement svg = document.GetElementById("s")!;
            styles.GetComputedStyle(svg);
            styles.Meter = meter;
            _ = new SvgDrawing(svg, styles, 100, 100, SvgDrawing.MaxPoints);
            return meter.Steps;
        }
        Assert.InRange(Steps(1000), 3000, 100_000);
        // Past what a page's drawings may take together it has no shapes, and the rest of it is not read.
        Assert.InRange(Steps(400_000), 200_000, 2_100_000);
    }

    // Two grids fit one after the other, since the first gives its names back, and not one inside the other.
    [Fact]
    public void The_line_names_a_grid_repeats_are_held_to_the_budget()
    {
        const string Grid = "<div style='display:grid;grid-template-rows:repeat(100,[a b c d e f g h i j] 1px)'>";
        Assert.Empty(Lay(Repeat(Grid + "x</div>", 2), part: 512).Issues);
        DocumentLayout nested = Lay(Grid + Grid + "x</div></div>", part: 512);
        Assert.Equal(LayoutIssueKind.LineSize, Assert.Single(nested.Issues).Kind);
    }

    [Fact]
    public void A_display_list_ends_with_its_time()
    {
        var meter = new Meter();
        DocumentLayout layout = Lay(Repeat("<div style='overflow:hidden'><p>text</p></div>", 200), meter);
        meter.Most = meter.Steps + 1000;
        DisplayList list = layout.Paint();
        Assert.Equal(DisplayListCut.Time, list.Cut);
        Paint.AssertBalanced(list);
        Assert.InRange(list.Items.Count, 10, 1100);
    }

    // The steps of one more of something, at least: what a pass costs is counted on its way, not after it.
    [Theory]
    [InlineData("<p>text</p>", 20)]
    [InlineData("<br>", 5)]
    [InlineData("<div style='display:grid;grid-template-columns:repeat(200,[a b c d e f g h i j] 1px)'>x</div>", 2000)]
    [InlineData("many characters in one paragraph ", 33)]
    [InlineData("<table><tr><td colspan=100 rowspan=2>cell</table>", 150)]
    [InlineData("<div style='display:grid;grid-template-columns:repeat(300,1px)'><i>a</i></div>", 600)]
    [InlineData("<div style='position:absolute'><i>a</i></div>", 20)]
    [InlineData("<p style='background:linear-gradient(red 1%,red 2%,red 3%,red 4%,red 5%,red 6%,blue)'>a</p>", 27)]
    public void Work_is_counted_as_it_is_done(string part, int steps) =>
        Assert.InRange(StepsOf(Repeat(part, 300)) - StepsOf(Repeat(part, 100)), 200 * steps, long.MaxValue);

    [Theory]
    [InlineData("repeat(auto-fill, minmax(20px, 1fr))", "")]
    [InlineData("repeat(auto-fill, minmax(20px, 1fr))", "grid-column: span 2")]
    [InlineData("repeat(1000, 1px)", "grid-area: span 30 / span 30")]
    [InlineData("repeat(7, 1px)", "grid-row: 1")]
    [InlineData("repeat(7, 1px)", "grid-column: 3")]
    public void Dense_placement_costs_what_it_places(string columns, string item)
    {
        string Grid(int count) =>
            $"<style>i {{ {item} }}</style><div style='display:grid;grid-auto-flow:dense;grid-template-columns:{columns}'>"
            + Repeat("<i></i>", count)
            + "</div>";
        Assert.InRange((double)StepsOf(Grid(1600)) / StepsOf(Grid(400)), 1, 5);
    }
}
