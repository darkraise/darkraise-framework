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
    [InlineData(
        "<div style=\"content-visibility:auto;width:200px;height:50px;margin:10px\"><div style=\"position:fixed;right:0;bottom:0;width:5px;height:5px\"></div></div>",
        "0 10 800 50, 10 10 200 50, 205 55 5 5"
    )]
    [InlineData(
        "<div style=\"content-visibility:auto;margin:10px\"><p style=\"margin:5px\">text</p></div>",
        "0 10 800 26, 10 10 780 26, 15 15 770 16"
    )]
    [InlineData(
        "<div style=\"content-visibility:hidden;padding:3px;margin:10px\"><p style=\"margin:5px\">text</p></div><p>x</p>",
        "0 10 800 38, 10 10 780 6, 18 18 764 16, 0 32 800 16"
    )]
    [InlineData(
        "<div style=\"content-visibility:hidden;padding:3px;display:inline-block\"><p style=\"margin:5px\">text</p></div><p>x</p>",
        "0 0 800 48, 0 7 6 6, 8 15 0 16, 0 32 800 16"
    )]
    public void Contained_and_changing_boxes_hold_what_is_positioned_in_them(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<div style=\"font-size:20px;line-height:40px;text-box:trim-both cap alphabetic;background:red\">xXx</div><div style=\"line-height:40px;text-box-trim:trim-start;text-box-edge:text\">x</div>",
        "0 0 800 44, 0 0 800 16, 0 16 800 28"
    )]
    public void Text_boxes_are_trimmed_as_in_Chrome(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<!doctype html><div style=\"height:30px\"></div><div style=\"display:inline-block;contain:layout\">xxxx<p>y</p></div>y",
        "8 8 784 97, 8 8 784 30, 8 38 64.02 64, 8 70 64.02 16"
    )]
    [InlineData(
        "<!doctype html><div style=\"display:flex;align-items:baseline\"><div style=\"contain:layout;height:20px\">x</div><div style=\"font-size:30px\">y</div></div>",
        "8 8 784 30, 8 8 784 30, 8 12 16.02 20, 24.02 8 30 30"
    )]
    [InlineData(
        "<!doctype html><p>q</p><div style=\"contain:size\"><p>x</p></div><p>q</p><div style=\"container-type:size\"><p>x</p></div><p>q</p>",
        "8 16 784 112, 8 16 784 16, 8 48 784 0, 8 48 784 16, 8 64 784 16, 8 96 784 0, 8 112 784 16, 8 112 784 16"
    )]
    [InlineData(
        "<!doctype html><div style=\"will-change:-webkit-transform;width:200px;height:50px;margin:10px\"><div style=\"position:fixed;right:0;bottom:0;width:5px;height:5px\"></div></div>",
        "8 10 784 50, 18 10 200 50, 213 55 5 5"
    )]
    public void Contained_boxes_have_no_baseline_and_share_their_margins(string html, string boxes) =>
        FuzzedLayoutTests.MatchDocument(html, boxes);
}
