using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Positioned;

[Trait("Category", "Webview")]
public sealed class TransformedBoxTests
{
    // As getBoundingClientRect(): the bounding box of the border box under its own and its ancestors' transforms.
    [Fact]
    public void Border_boxes_include_the_transforms_of_the_element_and_its_ancestors()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=a style='width:100px;height:50px;transform:rotate(90deg)'>"
                + "<div id=b style='height:50px;transform:translate(10px,0)'></div></div><div id=c style='height:10px'></div>"
        );
        AssertRect([25, -25, 50, 100], layout.BorderBox(document.GetElementById("a")!)!.Value);
        AssertRect([25, -15, 50, 100], layout.BorderBox(document.GetElementById("b")!)!.Value);
        AssertRect([0, 50, 1280, 10], layout.BorderBox(document.GetElementById("c")!)!.Value);
    }

    private static void AssertRect(float[] expected, LayoutRect actual)
    {
        float[] values = [actual.X, actual.Y, actual.Width, actual.Height];
        for (int i = 0; i < 4; i++)
            Assert.Equal(expected[i], values[i], 0.01f);
    }
}
