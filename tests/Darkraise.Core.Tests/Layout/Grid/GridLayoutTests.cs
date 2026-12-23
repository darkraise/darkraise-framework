using System.Text;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Grid;

[Trait("Category", "Webview")]
public sealed class GridLayoutTests
{
    private static LayoutBox BoxOf(DocumentLayout layout, HtmlElement element) =>
        Boxes(layout.Root!).First(b => ReferenceEquals(b.Element, element));

    private static IEnumerable<LayoutBox> Boxes(LayoutBox box) => box.Children.SelectMany(Boxes).Prepend(box);

    private static LayoutRect Rect(HtmlDocument document, DocumentLayout layout, string id) =>
        layout.BorderBox(document.GetElementById(id)!)!.Value;

    [Fact]
    public void Out_of_flow_children_are_not_items()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:grid;grid-template-columns:100px 100px;position:relative'>"
                + "<div id=a>a</div><div id=abs style='position:absolute;right:0;width:20px'>x</div><div id=b>b</div></div>"
        );
        Assert.Equal(100, Rect(document, layout, "b").X);
        Assert.Equal(0, Rect(document, layout, "b").Y);
        Assert.Equal(1260, Rect(document, layout, "abs").X);
    }

    [Fact]
    public void Bare_text_in_a_grid_is_aligned_by_the_containers_place_items()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0;font-size:20px;line-height:30px'>"
                + "<div id=c style='display:grid;place-items:center;width:200px;height:100px'>ab</div>"
                + "<div id=s style='display:grid;width:200px;height:100px'>ab</div></body>"
        );
        LayoutBox centred = Assert.Single(BoxOf(layout, document.GetElementById("c")!).Children);
        Assert.Equal((80f, 35f, 40f, 30f), (centred.X, centred.Y, centred.Width, centred.Height));
        LayoutBox stretched = Assert.Single(BoxOf(layout, document.GetElementById("s")!).Children);
        Assert.Equal((0f, 0f, 200f, 100f), (stretched.X, stretched.Y, stretched.Width, stretched.Height));
    }

    [Fact]
    public void Items_are_placed_in_order_modified_document_order()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:grid;grid-template-columns:repeat(3,50px)'>"
                + "<div id=a style='order:1'>a</div><div id=b>b</div><div id=c style='order:-1'>c</div></div>"
        );
        Assert.Equal(0, Rect(document, layout, "c").X);
        Assert.Equal(50, Rect(document, layout, "b").X);
        Assert.Equal(100, Rect(document, layout, "a").X);
    }

    // Lines far past the track limit are clamped to it, and huge spans and repetitions stay within it.
    [Theory]
    [InlineData("grid-template-columns:repeat(10000,1fr)", "grid-column:span 10000", "grid-row:span 10000")]
    [InlineData("grid-template-columns:repeat(auto-fill,0.001px)", "grid-column:-100000", "grid-row:100000")]
    [InlineData("grid-template-columns:1e39fr 1fr", "grid-column:1", "grid-column:2")]
    [InlineData("grid-template-columns:repeat(2,minmax(1e39px,1fr))", "grid-row:1 / -1", "grid-column:span 3")]
    [InlineData("grid-template-areas:'a b' 'c d';grid-template-columns:1fr", "grid-area:d", "grid-column:nope -3")]
    public void Extreme_tracks_lines_and_spans_finish(string container, string first, string second)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:grid;{container}'><div id=a style='{first}'>a</div>"
                + $"<div id=b style='{second}'>b</div><div id=c>c</div></div>"
        );
        Assert.NotNull(layout.BorderBox(document.GetElementById("c")!));
    }

    // Auto-placement that runs past the track limit: the items past it are held on the grid's last track.
    [Theory]
    [InlineData("row", "grid-row:1;grid-column:span 10000")]
    [InlineData("row", "grid-column:1;grid-row:span 10000")]
    [InlineData("column", "grid-row:1;grid-column:span 10000")]
    [InlineData("row dense", "grid-row:span 10000;grid-column:span 10000")]
    public void Auto_placement_past_the_track_limit_finishes(string flow, string item)
    {
        var html = new StringBuilder("<body style='margin:0'><div style='display:grid;grid-auto-flow:").Append(flow).Append("'>");
        html.Append("<div style='grid-row:-10000;grid-column:-10000'></div>");
        for (int i = 0; i < 4; i++)
            html.Append("<div style='").Append(item).Append("'>x</div>");
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.Append("<div id=last>y</div></div>").ToString());
        Assert.NotNull(layout.BorderBox(document.GetElementById("last")!));
    }

    // Many auto-placed items that span many tracks: the cursor jumps past the areas it meets.
    [Fact]
    public void Auto_placement_of_many_wide_items_finishes()
    {
        var html = new StringBuilder("<body style='margin:0'><div style='display:grid;grid-template-columns:repeat(40,1px)'>");
        for (int i = 0; i < 2000; i++)
            html.Append("<div style='grid-column:span ").Append(1 + i % 40).Append("'></div>");
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.Append("<div id=last></div></div>").ToString());
        Assert.NotNull(layout.BorderBox(document.GetElementById("last")!));
    }

    // Items spanning thousands of intrinsic and flexible tracks: sharing their sizes stays n log n in the span.
    [Theory]
    [InlineData("repeat(10000,auto)")]
    [InlineData("repeat(5000,auto 1fr)")]
    [InlineData("repeat(10000,minmax(0,max-content))")]
    public void Items_spanning_thousands_of_tracks_finish(string columns)
    {
        var html = new StringBuilder($"<body style='margin:0'><div style='display:inline-grid;grid-template-columns:{columns}'>");
        for (int i = 0; i < 50; i++)
            html.Append("<div style='grid-column:1 / span ").Append(10000 - i).Append("'>word ").Append(i).Append("</div>");
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.Append("<div id=last>x</div></div>").ToString());
        Assert.NotNull(layout.BorderBox(document.GetElementById("last")!));
    }

    // Past the budget items are not laid out again: they keep their boxes, and the page reports it.
    [Fact]
    public void Nested_grids_past_the_budget_finish_and_report_it()
    {
        const int depth = 60;
        var html = new StringBuilder("<body style='margin:0'><div style='display:grid;height:400px'>");
        for (int level = 0; level < depth; level++)
            html.Append("<div id=n").Append(level).Append("><div style='display:grid;height:100%'>");
        html.Append('x');
        for (int level = 0; level < depth; level++)
            html.Append("</div></div>");
        HtmlDocument document = HtmlDocument.Parse(html.Append("</div>").ToString());
        DocumentLayout layout = WebUnitLayout.LoadDocument(document, maxBoxLayouts: 100);
        Assert.Contains(layout.Issues, issue => issue.Kind == LayoutIssueKind.LayoutBudget);
        Assert.NotNull(layout.BorderBox(document.GetElementById($"n{depth - 1}")!));
    }

    [Fact]
    public void Nested_grids_within_the_budget_fill_the_outer_height()
    {
        const int depth = 6;
        var html = new StringBuilder("<body style='margin:0'><div style='display:grid;height:400px'>");
        for (int level = 0; level < depth; level++)
            html.Append("<div id=n").Append(level).Append("><div style='display:grid;height:100%'>");
        html.Append('x');
        for (int level = 0; level < depth; level++)
            html.Append("</div></div>");
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.Append("</div>").ToString());
        Assert.Empty(layout.Issues);
        Assert.Equal(400, Rect(document, layout, $"n{depth - 1}").Height);
    }

    [Fact]
    public void A_grid_containers_baseline_is_its_first_rows_first_items()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=g style='display:grid;grid-template-columns:50px 50px;padding-top:7px'>"
                + "<div id=b style='grid-column:2;font-size:24px'>b</div><div id=a style='grid-row:1;grid-column:1'>a</div></div>"
        );
        LayoutBox grid = BoxOf(layout, document.GetElementById("g")!);
        LayoutBox first = BoxOf(layout, document.GetElementById("a")!);
        Assert.Equal(first.Y + first.Lines![0].Baseline, grid.ContainerBaseline);
    }

    // Where Chrome starts the second of two 1fr columns in 300 px: 150 unless the first item's minimum widens its own.
    [Theory]
    [InlineData("<pre style='margin:0;width:100%;overflow:auto'>abcdefghijklmnopqrst</pre>", 150)]
    [InlineData("<div style='width:100%;min-width:0'>abcdefghijklmnopqrst</div>", 150)]
    [InlineData("<div style='width:100%;min-width:200px'>a</div>", 200)]
    [InlineData("<img style='min-width:0'>", 150)]
    [InlineData("<img style='width:100%;min-width:200px'>", 200)]
    public void A_percentage_width_keeps_the_min_width_and_scroll_container_rules(string item, float second)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:grid;width:300px;grid-template-columns:1fr 1fr'>{item}<div id=y>y</div></div>",
            images: _ => new ImageSize(960, 640)
        );
        Assert.Equal(second, layout.BorderBox(document.GetElementById("y")!)!.Value.X);
    }

    // An item with a ratio in a 200 px column beside a 150 px one: Chrome's width and height.
    [Theory]
    [InlineData("aspect-ratio:16/9", 200, 112.5f)]
    [InlineData("aspect-ratio:1;height:100px", 100, 100)]
    [InlineData("aspect-ratio:2;height:60px;padding:10px;box-sizing:border-box", 120, 60)]
    [InlineData("aspect-ratio:1;width:100px", 100, 100)]
    [InlineData("aspect-ratio:2;align-self:stretch", 300, 150)]
    [InlineData("aspect-ratio:2;align-self:stretch;justify-self:stretch", 200, 150)]
    [InlineData("aspect-ratio:2;height:40px;justify-self:stretch", 200, 40)]
    [InlineData("aspect-ratio:1;justify-self:start", 150, 150)]
    public void An_item_with_a_ratio_keeps_it_unless_both_axes_are_set(string style, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:grid;width:300px;grid-template-columns:200px 1fr'><div id=x style='{style}'></div><div style='height:150px'></div></div>"
        );
        LayoutRect rect = layout.BorderBox(document.GetElementById("x")!)!.Value;
        Assert.Equal((width, height), (rect.Width, rect.Height));
    }

    [Theory]
    [InlineData("", 64)]
    [InlineData("min-width:0", 24)]
    [InlineData("overflow:hidden", 24)]
    public void An_item_s_width_from_its_ratio_holds_its_content(string style, float width)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:grid;justify-items:center'><div id=x style='aspect-ratio:1;height:24px;{style}'>1234</div></div>"
        );
        Assert.Equal(width, layout.BorderBox(document.GetElementById("x")!)!.Value.Width);
    }
}
