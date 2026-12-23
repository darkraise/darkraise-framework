using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Block;

[Trait("Category", "Webview")]
public sealed class AspectRatioLayoutTests
{
    // Chrome's size of a box in a 400 px container: a ratio makes an auto width of a height, and limits of the height's.
    [Theory]
    [InlineData("<div id=x style='aspect-ratio:2;height:40px'>a</div>", 80, 40)]
    [InlineData("<div id=x style='aspect-ratio:3;max-height:40px'>a</div>", 120, 40)]
    [InlineData("<div id=x style='aspect-ratio:3;min-height:140px'>a</div>", 420, 140)]
    [InlineData("<div id=x style='display:inline-block'><div style='aspect-ratio:2;height:40px'></div></div>", 80, 40)]
    [InlineData("<button id=x style='aspect-ratio:1;height:40px'>a</button>", 40, 40)]
    [InlineData("<div style='display:flex'><button id=x style='aspect-ratio:1;height:40px;padding:0'>a</button></div>", 40, 40)]
    public void A_width_follows_a_height_through_the_ratio(string html, float width, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div style='width:400px'>{html}</div>"
        );
        LayoutRect rect = layout.BorderBox(document.GetElementById("x")!)!.Value;
        Assert.Equal((width, height), (rect.Width, rect.Height));
    }
}
