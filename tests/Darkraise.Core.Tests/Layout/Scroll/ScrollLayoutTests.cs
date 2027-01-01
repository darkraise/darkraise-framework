using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Scroll;

[Trait("Category", "Webview")]
public sealed class ScrollLayoutTests
{
    private const string Tall = "<div style='height:2000px'></div>";

    // CSS Will Change 1 §3: a property that would make a box the containing block of its absolute descendants does so by its name.
    [Theory]
    [InlineData("position: relative")]
    [InlineData("will-change: position")]
    public void An_absolute_box_scrolls_with_the_box_it_is_placed_in(string style)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=v style='height:50px;overflow:auto;{style}'>{Tall}<p id=at style='position:absolute;top:40px;margin:0'>a</p></div></body>"
        );
        HtmlElement box = document.GetElementById("at")!;
        Assert.Equal(40, layout.BorderBox(box)!.Value.Y);
        Assert.True(layout.ScrollTo(document.GetElementById("v"), 0, 30));
        Assert.Equal(10, layout.BorderBox(box)!.Value.Y);
    }

    [Fact]
    public void Scrolling_a_box_that_is_not_a_scroll_container_changes_nothing()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<div id=v style='height:50px'>{Tall}</div><div id=c style='height:50px;overflow:clip'>{Tall}</div>"
        );
        HtmlElement clip = document.GetElementById("c")!;
        LayoutRect before = layout.BorderBox(clip)!.Value;
        Assert.False(layout.ScrollTo(document.GetElementById("v"), 0, 100));
        Assert.False(layout.ScrollTo(clip, 0, 100));
        Assert.Equal(before, layout.BorderBox(clip));
    }

    [Fact]
    public void The_root_element_scrolls_the_page_and_fixed_boxes_stay()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='margin:0'><div id=f style='position:fixed;top:0;height:10px'></div><div id=a>{Tall}</div></body>"
        );
        Assert.True(layout.ScrollTo(document.DocumentElement, 0, 500));
        Assert.Equal(500, layout.ScrollY);
        Assert.Equal(-500, layout.BorderBox(document.GetElementById("a")!)!.Value.Y);
        Assert.Equal(0, layout.BorderBox(document.GetElementById("f")!)!.Value.Y);
    }

    [Fact]
    public void The_body_gives_its_overflow_to_the_viewport_when_the_root_is_visible()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<body style='overflow:hidden;height:100px'>{Tall}</body>"
        );
        Assert.False(layout.ScrollTo(document.Body, 0, 100));
        Assert.True(layout.ScrollTo(null, 0, 100));
        Assert.Equal(100, layout.ScrollY);
    }

    [Fact]
    public void The_body_keeps_its_overflow_when_the_root_has_its_own()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            $"<html style='overflow:hidden'><body style='overflow:auto;height:100px;margin:0'>{Tall}</body></html>"
        );
        Assert.True(layout.ScrollTo(document.Body, 0, 100));
        Assert.Equal(0, layout.ScrollY);
        Assert.Equal(-100, layout.BorderBox((HtmlElement)document.Body!.FirstChild!)!.Value.Y);
    }

    [Fact]
    public void A_scroll_offset_is_clamped_to_the_scrollable_area()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div id=s style='height:100px;overflow:auto;padding:5px'><div style='height:300px'></div></div></body>"
        );
        HtmlElement scroller = document.GetElementById("s")!;
        Assert.True(layout.ScrollTo(scroller, 50, 1000));
        // 5 + 300 + 5 of content in a 110px padding box; nothing overflows horizontally.
        Assert.Equal(-200 + 5, layout.BorderBox((HtmlElement)scroller.FirstChild!)!.Value.Y);
        Assert.Equal(5, layout.BorderBox((HtmlElement)scroller.FirstChild!)!.Value.X);
    }

    // Chrome's scrollHeight is 50: the hidden content of a closed details element adds nothing to scroll to.
    [Fact]
    public void A_closed_details_element_adds_no_scrollable_overflow()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<div id=s style='height:50px;overflow:auto;position:relative'><details><summary>Sum</summary>"
                + "<p style='height:2000px'>x</p><i style='position:absolute;top:3000px'>y</i></details></div>"
        );
        Assert.Equal(50, layout.ScrollerOf(document.GetElementById("s")!)!.ScrollHeight);
    }
}
