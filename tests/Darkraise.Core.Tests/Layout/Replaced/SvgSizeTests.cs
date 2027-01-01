using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Replaced;

// Chrome's size of an inline svg in a 1,000 px page.
[Trait("Category", "Webview")]
public sealed class SvgSizeTests
{
    [Theory]
    [InlineData("width=30 height=20", "width:auto;height:auto", 30, 20)]
    [InlineData("width=30 height=20", "height:auto", 30, 20)]
    [InlineData("width=30 height=20", "width:50px;height:auto", 50, 33.33f)]
    [InlineData("width=30 height=20 viewBox='0 0 3 1'", "width:60px;height:auto", 60, 40)]
    [InlineData("width=30 viewBox='0 0 3 1'", "width:auto;height:auto", 30, 10)]
    [InlineData("height=20 viewBox='0 0 3 1'", "width:auto;height:auto", 60, 20)]
    [InlineData("viewBox='0 0 4 1'", "width:auto;height:auto", 1000, 250)]
    [InlineData("width=100% height=20", "", 1000, 20)]
    public void An_auto_size_keeps_the_natural_one(string attributes, string style, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0;width:1000px'><svg id=x {attributes} style='display:block;{style}'></svg>"
        );
        LayoutRect rect = layout.BorderBox(document.GetElementById("x")!)!.Value;
        Assert.Equal(width, rect.Width, 0.02f);
        Assert.Equal(height, rect.Height, 0.02f);
    }

    // The grid is measured at no width first, and its row is as high as its height set from outside then.
    [Theory]
    [InlineData("display:flex;min-height:40px")]
    [InlineData("display:grid")]
    [InlineData("display:block")]
    public void An_svg_follows_a_row_of_a_grid_in_boxes_that_measure_it(string around)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0;width:800px'><div style='display:grid'><div style='{around}'>"
                + "<div style='display:grid;place-items:center;height:26px'>"
                + "<svg id=x viewBox='0 0 104 27' style='display:block;width:auto;height:100%'></svg></div></div></div>"
        );
        LayoutRect rect = layout.BorderBox(document.GetElementById("x")!)!.Value;
        Assert.Equal(100.1f, rect.Width, 0.1f);
        Assert.Equal(26, rect.Height, 0.1f);
    }

    // A row that its content sizes is no higher for an svg that is a share of it.
    [Theory]
    [InlineData("height:26px", "height:100%", 100.1f, 26)]
    [InlineData("height:26px;place-items:center", "width:auto;height:100%", 100.1f, 26)]
    [InlineData("height:26px", "max-height:100%", 100.1f, 26)]
    [InlineData("height:26px", "height:50%", 50.1f, 13)]
    [InlineData("height:26px;grid-template-rows:1fr", "height:100%", 100.1f, 26)]
    [InlineData("height:26px;align-content:start", "height:100%", 100.1f, 26)]
    [InlineData("height:60px;grid-template-rows:auto auto", "height:100%", 231.1f, 60)]
    [InlineData("height:26px;grid-template-rows:min-content", "height:100%", 800, 207.7f)]
    [InlineData("min-height:26px", "height:100%", 800, 207.7f)]
    [InlineData("height:26px", "", 800, 207.7f)]
    public void An_svg_that_is_a_share_of_its_row_opens_none(string grid, string style, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0;width:800px'><div style='display:grid;{grid}'>"
                + $"<svg id=x viewBox='0 0 104 27' style='display:block;{style}'></svg></div>"
        );
        LayoutRect rect = layout.BorderBox(document.GetElementById("x")!)!.Value;
        Assert.Equal(width, rect.Width, 0.1f);
        Assert.Equal(height, rect.Height, 0.1f);
    }
}
