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
}
