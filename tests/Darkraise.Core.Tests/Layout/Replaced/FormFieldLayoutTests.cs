using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Replaced;

[Trait("Category", "Webview")]
public sealed class FormFieldLayoutTests
{
    // A drop-down select is as tall as its font's normal line plus 2 px, whatever its line-height (Chrome 150 probe).
    [Theory]
    [InlineData("font-size:14px;line-height:1.45", 16)]
    [InlineData("font-size:14px", 16)]
    [InlineData("font-size:16px", 18)]
    [InlineData("font-size:16px;line-height:40px", 18)]
    [InlineData("font-size:20px;line-height:1", 22)]
    [InlineData("font-size:14px;line-height:1.45;padding:5px 8px;border:1px solid", 28)]
    public void A_select_ignores_line_height(string style, float height)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body><select id=s style='padding:0;border:0;margin:0;display:block;{style}'><option>x</option></select>"
        );
        Assert.Equal(height, layout.BorderBox(document.GetElementById("s")!)!.Value.Height, 0.01f);
    }
}
