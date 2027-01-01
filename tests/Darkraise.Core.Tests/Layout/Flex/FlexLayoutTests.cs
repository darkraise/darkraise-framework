using System.Text;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Flex;

[Trait("Category", "Webview")]
public sealed class FlexLayoutTests
{
    private static LayoutBox BoxOf(DocumentLayout layout, HtmlElement element) =>
        Boxes(layout.Root!).First(b => ReferenceEquals(b.Element, element));

    private static IEnumerable<LayoutBox> Boxes(LayoutBox box) => box.Children.SelectMany(Boxes).Prepend(box);

    private static LayoutRect Rect(HtmlDocument document, DocumentLayout layout, string id) =>
        layout.BorderBox(document.GetElementById(id)!)!.Value;

    [Fact]
    public void Items_are_in_order_modified_document_order_for_layout_and_painting()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=f style='display:flex'>"
                + "<div id=a style='order:2;width:10px'>a</div><div id=b style='width:20px'>b</div>"
                + "<div id=c style='order:-1;width:30px'>c</div><div id=d style='order:2;width:40px'>d</div></div>"
        );
        string[] order = [.. BoxOf(layout, document.GetElementById("f")!).Children.Select(child => child.Element!.Id)];
        Assert.Equal(["c", "b", "a", "d"], order);
        Assert.Equal(0, Rect(document, layout, "c").X);
        Assert.Equal(30, Rect(document, layout, "b").X);
        Assert.Equal(50, Rect(document, layout, "a").X);
        Assert.Equal(60, Rect(document, layout, "d").X);
    }

    // The inner column is measured after the outer one laid it out to find its own width. Chrome's widths.
    [Fact]
    public void A_column_that_is_measured_late_still_breaks_its_text()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<style>.c { display: flex; flex-flow: column wrap; height: 90px } p { margin: 0 }</style><fieldset><div class=c>"
                + "<div style='display: flex; width: 200px'><div class=c><p id=at>words that go on for a while</p><i>x</i></div></div>"
                + "<i>x</i></div></fieldset>"
        );
        LayoutBox text = BoxOf(layout, document.GetElementById("at")!);
        Assert.Equal(200, text.Width);
        Assert.Equal(3, text.Lines!.Count);
    }

    // 800 px are no whole number of 1/64 px for each of the items.
    [Theory]
    [InlineData("flex:1", 1)]
    [InlineData("flex:1", 1.25)]
    [InlineData("flex:0 1 20px", 1)]
    public void Many_items_share_all_of_the_space(string item, double ratio)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:flex;width:800px'>"
                + string.Concat(Enumerable.Range(0, 90).Select(i => $"<i id=i{i} style='{item}'></i>")),
            devicePixelRatio: ratio
        );
        Assert.Equal(800, Rect(document, layout, "i89").Right, 0.001f);
        for (int i = 0; i < 90; i++)
            Assert.Equal(800 / 90f, Rect(document, layout, $"i{i}").Width, 1 / 64f);
    }

    // Chrome 150's boxes at 125 %, where borders of 3px and 1px are 2.4 and 0.8 px wide.
    [Fact]
    public void Borders_of_whole_device_pixels_leave_the_items_the_widths_they_ask_for()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            """
            <body style='margin:0'><div style='display:flex;gap:22px;width:600px;align-items:flex-start'>
            <div id=a style='flex:none;box-sizing:border-box;width:112px;border:3px solid'></div>
            <img id=b style='flex:none;box-sizing:border-box;width:50px;border:3px solid' src='x.png'>
            <div id=c style='flex:1;border:3px solid'></div>
            <div id=d style='flex:1;border:1px solid'></div>
            <div id=e style='flex:0 1 300px;box-sizing:border-box;border:3px solid'></div></div>
            """,
            images: _ => new ImageSize(40, 40),
            devicePixelRatio: 1.25
        );
        (float X, float Width)[] expected = [(0, 112), (134, 50), (206, 26.6f), (254.6f, 23.4f), (300, 300)];
        foreach ((string id, (float x, float width)) in "a b c d e".Split(' ').Zip(expected))
        {
            Assert.Equal(x, Rect(document, layout, id).X, 0.001f);
            Assert.Equal(width, Rect(document, layout, id).Width, 0.001f);
        }
        Assert.Equal(50, Rect(document, layout, "b").Height, 0.001f);
    }

    [Fact]
    public void Text_runs_become_anonymous_items_and_white_space_between_items_does_not()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=f style='display:flex'>\n  <span>a</span>\n  loose <em>text</em>\n  <div>b</div>\n</div>"
        );
        List<LayoutBox> items = BoxOf(layout, document.GetElementById("f")!).Children;
        // Child elements are blockified into items of their own; "loose" alone is an anonymous item.
        Assert.Equal(["span", "", "em", "div"], items.Select(item => item.Element?.LocalName ?? ""));
        Assert.True(items[1].IsAnonymous);
    }

    [Fact]
    public void Out_of_flow_children_are_not_items()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:flex;justify-content:space-between;width:300px;position:relative'>"
                + "<div id=a style='width:50px'>a</div><div id=abs style='position:absolute;right:0;width:20px'>x</div>"
                + "<div id=b style='width:50px'>b</div></div>"
        );
        Assert.Equal(250, Rect(document, layout, "b").X);
        Assert.Equal(280, Rect(document, layout, "abs").X);
    }

    [Fact]
    public void A_stretched_items_percentage_heights_resolve_against_its_stretched_height()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:flex'><div style='height:90px'>tall</div>"
                + "<div id=s><div id=inner style='height:50%'>half</div></div></div>"
        );
        Assert.Equal(90, Rect(document, layout, "s").Height);
        Assert.Equal(45, Rect(document, layout, "inner").Height);
    }

    [Fact]
    public void A_column_grows_its_items_to_its_min_height()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:flex;flex-direction:column;min-height:300px'>"
                + "<div>header</div><div id=main style='flex:1'>main</div><div id=foot>footer</div></div>",
            height: 600
        );
        Assert.Equal(16, Rect(document, layout, "main").Y);
        Assert.Equal(268, Rect(document, layout, "main").Height);
        Assert.Equal(284, Rect(document, layout, "foot").Y);
    }

    private static string GrowingColumns(int depth)
    {
        var html = new StringBuilder("<body style='margin:0'><div style='display:flex;flex-direction:column;height:400px'>");
        for (int level = 0; level < depth; level++)
            html.Append("<div id=n").Append(level).Append(" style='display:flex;flex-direction:column;flex:1'>");
        html.Append('x');
        for (int level = 0; level <= depth; level++)
            html.Append("</div>");
        return html.ToString();
    }

    // Past the budget items are not laid out again: they keep their boxes, and the page reports it.
    [Fact]
    public void Nested_stretched_rows_past_the_budget_finish_and_report_it()
    {
        const int depth = 60;
        var html = new StringBuilder("<body style='margin:0'><div style='display:flex;height:400px'>");
        for (int level = 0; level < depth; level++)
            html.Append("<div id=n").Append(level).Append("><div style='display:flex;height:100%'>");
        html.Append('x');
        for (int level = 0; level < depth; level++)
            html.Append("</div></div>");
        HtmlDocument document = HtmlDocument.Parse(html.Append("</div>").ToString());
        DocumentLayout layout = WebUnitLayout.LoadDocument(document, maxBoxLayouts: 100);
        Assert.Contains(layout.Issues, issue => issue.Kind == LayoutIssueKind.LayoutBudget);
        Assert.NotNull(layout.BorderBox(document.GetElementById($"n{depth - 1}")!));
    }

    // A factor or size past float's range is infinite, which makes the free space NaN: the freezing loop still ends.
    [Theory]
    [InlineData("flex-grow:1e39", "flex-grow:1e39")]
    [InlineData("flex-grow:1e39", "flex-grow:1")]
    [InlineData("flex-shrink:1e39;width:400px", "flex-shrink:1e39;width:400px")]
    [InlineData("flex:1 1 1e39px", "flex:1 1 10px")]
    [InlineData("flex-grow:1;min-width:1e39px", "flex-grow:1")]
    public void Non_finite_flex_factors_and_sizes_finish(string first, string second)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:flex;width:300px'><div id=a style='{first}'>a</div>"
                + $"<div id=b style='{second}'>b</div></div>"
        );
        Assert.NotNull(layout.BorderBox(document.GetElementById("b")!));
    }

    [Fact]
    public void Nested_stretched_rows_within_the_budget_fill_the_outer_height()
    {
        const int depth = 6;
        var html = new StringBuilder("<body style='margin:0'><div style='display:flex;height:400px'>");
        for (int level = 0; level < depth; level++)
            html.Append("<div id=n").Append(level).Append("><div style='display:flex;height:100%'>");
        html.Append('x');
        for (int level = 0; level < depth; level++)
            html.Append("</div></div>");
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.Append("</div>").ToString());
        Assert.Empty(layout.Issues);
        Assert.Equal(400, Rect(document, layout, $"n{depth - 1}").Height);
    }

    [Fact]
    public void Nested_growing_columns_within_the_budget_fill_the_outer_height()
    {
        const int depth = 8;
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(GrowingColumns(depth));
        Assert.Empty(layout.Issues);
        Assert.Equal(400, Rect(document, layout, $"n{depth - 1}").Height);
    }

    [Fact]
    public void An_inline_flex_container_sits_on_its_first_items_baseline()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><p style='margin:0'>a<span id=f style='display:inline-flex;align-items:flex-end'>"
                + "<span style='font-size:32px'>B</span><span>c</span></span></p>"
        );
        LayoutBox flex = BoxOf(layout, document.GetElementById("f")!);
        LayoutBox first = flex.Children[0];
        Assert.Equal(first.Y + first.Lines![0].Baseline, flex.ContainerBaseline);
    }

    // Chrome's content height of the item (b) and of the percentage-height child (i), 16 px a line.
    [Theory]
    [InlineData("", "", 66, 16)]
    [InlineData("", "height:80px", 80, 40)]
    [InlineData("", "flex:0 0 80px", 80, 40)]
    [InlineData("min-height:400px", "flex:1", 400, 16)]
    [InlineData("min-height:400px", "flex-grow:1;height:80px", 400, 200)]
    [InlineData("height:200px", "flex:1", 200, 100)]
    public void A_column_items_height_is_definite_when_its_container_or_its_own_size_is(
        string container,
        string item,
        float itemHeight,
        float childHeight
    )
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:flex;flex-direction:column;{container}'><div id=b style='{item}'>"
                + "<div style='height:50px'>a</div><div id=i style='height:50%'>x</div></div></div>"
        );
        Assert.Equal(itemHeight, Rect(document, layout, "b").Height);
        Assert.Equal(childHeight, Rect(document, layout, "i").Height);
    }

    [Fact]
    public void A_growing_items_own_flex_and_grid_content_fills_an_indefinite_column()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:flex;flex-direction:column;min-height:200px'>"
                + "<div style='flex:1;display:flex;flex-direction:column'><div id=a style='flex:1'>x</div><div>y</div></div></div>"
                + "<div style='display:flex;flex-direction:column;min-height:200px'>"
                + "<div style='flex:1;display:grid;grid-template-rows:auto 1fr'><div>x</div><div id=b>y</div></div></div>"
                + "<div style='display:flex;flex-direction:column;min-height:200px'>"
                + "<div style='flex:1;display:flex'><div>y<div id=c style='height:50%'>z</div></div></div></div>"
        );
        Assert.Equal(184, Rect(document, layout, "a").Height);
        Assert.Equal(184, Rect(document, layout, "b").Height);
        Assert.Equal(100, Rect(document, layout, "c").Height);
    }

    // A 128x128 image in a 300 px column.
    [Theory]
    [InlineData("", "", 300, 300)]
    [InlineData("", "max-width:200px;margin:0 10px", 200, 200)]
    [InlineData("", "height:50px", 300, 50)]
    [InlineData("align-items:start", "", 128, 128)]
    [InlineData("flex-wrap:wrap", "", 300, 128)]
    public void A_stretched_column_image_keeps_its_ratio(string container, string image, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:flex;flex-direction:column;width:300px;{container}'><img id=x style='{image}'><div>y</div></div>",
            images: _ => new ImageSize(128, 128)
        );
        LayoutRect rect = Rect(document, layout, "x");
        Assert.Equal((width, height), (rect.Width, rect.Height));
    }

    // Chrome's size of an item with an aspect ratio in a 300 px container.
    [Theory]
    [InlineData("flex-direction:column", "aspect-ratio:2", "", 300, 150)]
    [InlineData("flex-direction:column", "aspect-ratio:2;max-width:100px", "x", 100, 50)]
    [InlineData("flex-direction:column;align-items:start", "aspect-ratio:2;height:40px", "x", 80, 40)]
    [InlineData("flex-direction:column;align-items:center", "aspect-ratio:1;height:24px", "1234", 64, 24)]
    [InlineData("flex-direction:column;align-items:center", "aspect-ratio:1;height:24px;max-width:40px", "1234", 40, 24)]
    [InlineData("flex-direction:column;align-items:center", "aspect-ratio:1;height:24px;overflow:hidden", "1234", 24, 24)]
    [InlineData("flex-direction:column;height:50px", "aspect-ratio:2", "x", 300, 150)]
    [InlineData("flex-direction:column;height:50px", "aspect-ratio:2;min-height:0", "x", 300, 50)]
    [InlineData("flex-direction:column", "aspect-ratio:4", "<div style='height:90px'></div>", 300, 90)]
    [InlineData("", "aspect-ratio:2;height:40px", "x", 80, 40)]
    [InlineData("height:60px", "aspect-ratio:2", "x", 120, 60)]
    [InlineData("", "aspect-ratio:1;height:40px;padding:5px;box-sizing:border-box", "", 40, 40)]
    [InlineData("align-items:start", "aspect-ratio:1;width:fit-content;max-height:30px", "a word", 30, 30)]
    public void An_item_takes_its_main_size_from_its_ratio(
        string container,
        string item,
        string content,
        float width,
        float height
    )
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:flex;width:300px;{container}'><div id=x style='{item}'>{content}</div></div>"
        );
        LayoutRect rect = Rect(document, layout, "x");
        Assert.Equal((width, height), (rect.Width, rect.Height));
    }

    // A percentage of a row's indefinite height is no auto height: it neither resolves nor stretches.
    [Theory]
    [InlineData("", "50%", 16)]
    [InlineData("min-height:60px", "100%", 16)]
    [InlineData("height:60px", "50%", 30)]
    [InlineData("", "auto", 40)]
    public void A_percentage_height_stretches_no_row_item(string container, string height, float expected)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='display:flex;{container}'><div id=x style='height:{height}'>a</div><div style='height:40px'>b</div></div>"
        );
        Assert.Equal(expected, Rect(document, layout, "x").Height);
    }
}
