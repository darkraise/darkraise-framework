using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class HitTestTests
{
    private static string? Hit(DisplayList list, float x, float y) =>
        list.HitTest(x, y) is { } element
            ? element.Id is { Length: > 0 } id
                ? id
                : element.LocalName
            : null;

    [Fact]
    public void The_topmost_box_in_painting_order_is_hit()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <!doctype html>
            <body style='margin:0'>
            <div id=top style='position:absolute;z-index:1;left:0;top:0;width:20px;height:20px'></div>
            <div id=under style='position:absolute;left:0;top:0;width:40px;height:40px'></div>
            <div id=flow style='height:100px'></div>
            </body>
            """,
            400,
            300
        );
        Assert.Equal("top", Hit(list, 10, 10));
        Assert.Equal("under", Hit(list, 30, 30));
        Assert.Equal("flow", Hit(list, 50, 50));
        Assert.Equal("html", Hit(list, 50, 200));
        Assert.Null(list.HitTest(500, 10));
    }

    [Fact]
    public void Pointer_events_none_and_hidden_boxes_let_the_pointer_through()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div id=base style='width:100px;height:100px'>
              <div id=ghost style='position:absolute;top:0;width:50px;height:50px;pointer-events:none'></div>
              <div id=hidden style='position:absolute;top:50px;width:50px;height:50px;visibility:hidden'></div>
            </div>
            </body>
            """
        );
        Assert.Equal("base", Hit(list, 10, 10));
        Assert.Equal("base", Hit(list, 10, 60));
    }

    [Fact]
    public void Clips_hide_what_lies_outside_them()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            """
            <body style='margin:0'>
            <div id=s style='overflow:hidden;width:50px;height:50px'><div id=wide style='width:200px;height:200px'></div></div>
            <div id=round style='width:40px;height:40px;border-radius:20px'></div>
            </body>
            """
        );
        DisplayList list = layout.Paint();
        Assert.Equal("wide", Hit(list, 10, 10));
        Assert.Equal("body", Hit(list, 100, 10));
        Assert.Equal("round", Hit(list, 20, 70));
        Assert.Equal("body", Hit(list, 2, 52));

        layout.ScrollTo(document.GetElementById("s"), 100, 0);
        Assert.Equal("wide", Hit(layout.Paint(), 10, 10));
    }

    [Fact]
    public void Transforms_move_the_hit_area()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div id=t style='width:20px;height:20px;transform:translate(100px, 50px) scale(2)'></div></body>",
            400,
            300
        );
        Assert.Equal("t", Hit(list, 115, 65));
        Assert.Equal("t", Hit(list, 92, 42));
        // The box's own place is the body's: the transform moved the box away.
        Assert.Equal("body", Hit(list, 10, 10));
    }

    [Fact]
    public void Text_hits_its_parent_element()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><p style='margin:0'>aa <b id=b>bb</b> <span id=s style='padding:0 10px'>c</span></p></body>"
        );
        Assert.Equal("p", Hit(list, 5, 5));
        Assert.Equal("b", Hit(list, 50, 5));
        Assert.Equal("s", Hit(list, 101, 5));
        Assert.Equal("s", Hit(list, 125, 5));
    }
}
