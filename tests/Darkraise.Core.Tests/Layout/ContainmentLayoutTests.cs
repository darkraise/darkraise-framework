namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class ContainmentLayoutTests
{
    [Theory]
    [InlineData(
        "<div style=\"contain:layout;width:200px;height:50px;margin:10px\"><div style=\"position:absolute;right:0;bottom:0;width:5px;height:5px\"></div><div style=\"position:fixed;left:0;top:0;width:5px;height:5px\"></div></div>",
        "0 10 800 50, 10 10 200 50, 205 55 5 5, 10 10 5 5"
    )]
    [InlineData(
        "<div style=\"contain:paint;width:200px;height:50px;margin:10px\"><div style=\"position:absolute;right:0;bottom:0;width:5px;height:5px\"></div></div>",
        "0 10 800 50, 10 10 200 50, 205 55 5 5"
    )]
    [InlineData(
        "<div style=\"contain:size;width:200px;margin:10px\">text</div><div style=\"contain:strict;margin:10px\">text</div><div style=\"contain:content;margin:10px\"><p style=\"margin:5px\">text</p></div><div style=\"contain:style\"><p style=\"margin:5px\">x</p></div><span style=\"contain:inline-size;display:inline-block\">text</span>",
        "0 10 800 93, 10 10 200 0, 10 20 780 0, 10 30 780 26, 15 35 770 16, 0 66 800 16, 5 66 790 16, 0 87 0 16"
    )]
    [InlineData(
        "<div style=\"will-change:transform;width:200px;height:50px;margin:10px\"><div style=\"position:fixed;right:0;bottom:0;width:5px;height:5px\"></div></div>",
        "0 10 800 50, 10 10 200 50, 205 55 5 5"
    )]
    [InlineData(
        "<div style=\"will-change:opacity;width:200px;height:50px;margin:10px\"><div style=\"position:absolute;right:0;bottom:0;width:5px;height:5px\"></div></div>",
        "0 10 800 50, 10 10 200 50, 795 595 5 5"
    )]
    [InlineData(
        "<div style=\"will-change:position;width:200px;height:50px;margin:10px\"><div style=\"position:absolute;right:0;bottom:0;width:5px;height:5px\"></div></div>",
        "0 10 800 50, 10 10 200 50, 205 55 5 5"
    )]
    [InlineData(
        "<div style=\"will-change:top, filter;width:200px;height:50px;margin:10px\"><div style=\"position:absolute;right:0;bottom:0;width:5px;height:5px\"></div></div>",
        "0 10 800 50, 10 10 200 50, 205 55 5 5"
    )]
    public void Contained_and_changing_boxes_hold_what_is_positioned_in_them(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<div style=\"font-size:20px;line-height:40px;text-box:trim-both cap alphabetic;background:red\">xXx</div><div style=\"line-height:40px;text-box-trim:trim-start;text-box-edge:text\">x</div>",
        "0 0 800 44, 0 0 800 16, 0 16 800 28"
    )]
    public void Text_boxes_are_trimmed_as_in_Chrome(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);
}
