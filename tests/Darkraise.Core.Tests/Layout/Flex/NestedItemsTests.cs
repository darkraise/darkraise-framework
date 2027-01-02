using System.Text;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Flex;

// An item is measured, then laid out at its used size. When the two differ at every level of a nest, laying each item
// out twice again would double the work with each level (D6: linear work in the box count).
[Trait("Category", "Webview")]
public sealed class NestedItemsTests
{
    private const int Depth = 40;

    [Theory]
    [InlineData("display:flex;max-height:440px;border:1px solid")]
    [InlineData("display:flex;max-height:440px;border:1px solid;overflow:auto")]
    [InlineData("display:block|display:flex;height:100%")]
    [InlineData("display:flex;flex-direction:column;height:200px|min-height:50px")]
    [InlineData("display:flex;flex-direction:column;height:200px|overflow:auto")]
    [InlineData("display:flex;flex-direction:column|aspect-ratio:2")]
    [InlineData("display:grid|height:100%")]
    [InlineData("display:inline-grid|height:100%")]
    [InlineData("display:grid;height:200px|overflow:auto")]
    [InlineData("display:grid;height:200px|min-height:50px")]
    public void Nested_containers_stay_within_the_layout_budget(string shape)
    {
        string[] styles = shape.Split('|');
        var html = new StringBuilder("<body style='margin:0'><div style='display:flex;height:400px'>");
        for (int level = 0; level < Depth; level++)
        {
            foreach (string style in styles)
                html.Append("<div style='").Append(style).Append("'>");
            html.Append('x');
        }
        html.Append("<div style='height:600px'></div>");
        DocumentLayout layout = WebUnitLayout.LoadDocument(HtmlDocument.Parse(html.ToString()), maxBoxLayouts: 10_000);
        Assert.Empty(layout.Issues);
    }

    // The image is as wide as the stretched height makes it, so each level asks for a few widths and heights, in turn.
    [Fact]
    public void Containers_measured_at_several_sizes_in_turn_are_not_laid_out_each_time()
    {
        string levels = string.Concat(Enumerable.Repeat("<div style='display:flex'>ab cd<br>ef", 12));
        HtmlDocument document = HtmlDocument.Parse($"<body style='margin:0;width:400px'>{levels}<img src=x>");
        DocumentLayout layout = WebUnitLayout.LoadDocument(document, images: _ => new ImageSize(40, 30), maxBoxLayouts: 3_000);
        Assert.Empty(layout.Issues);
    }

    // The inner item is measured at the same sizes each time its container is laid out; its content still ends at the
    // height the last layout gave it.
    [Theory]
    [InlineData("display:flex")]
    [InlineData("display:grid")]
    public void An_item_measured_before_is_still_laid_out_at_its_final_size(string container)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'>"
                + $"<div style='{container};height:300px'><div style='{container};min-height:100px'>"
                + "<div id=item><div id=inner style='height:100%'></div></div></div></div>"
        );
        Assert.Equal(300, layout.BorderBox(document.GetElementById("item")!)!.Value.Height);
        Assert.Equal(300, layout.BorderBox(document.GetElementById("inner")!)!.Value.Height);
    }
}
