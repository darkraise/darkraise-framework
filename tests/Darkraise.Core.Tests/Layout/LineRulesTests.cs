namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class LineRulesTests
{
    [Theory]
    [InlineData("<div style=\"font-size:15px;line-height:153.3%\"><a>x</a></div>", "0 0 800 22.95, 0 0 800 22.95, 0 3 15.02 15")]
    [InlineData("<div style=\"font-size:15px;line-height:153.7%\"><a>x</a></div>", "0 0 800 22.95, 0 0 800 22.95, 0 3 15.02 15")]
    [InlineData("<div style=\"font-size:15px;line-height:150.99%\"><a>x</a></div>", "0 0 800 22.5, 0 0 800 22.5, 0 3 15.02 15")]
    [InlineData("<div style=\"font-size:100px;line-height:99.5%\"><a>x</a></div>", "0 0 800 99, 0 0 800 99, 0 -1 100 100")]
    [InlineData(
        "<div style=\"font-size:100px;line-height:calc(99.5% + 1px)\"><a>x</a></div>",
        "0 0 800 100.5, 0 0 800 100.5, 0 0 100 100"
    )]
    [InlineData("<div style=\"font-size:33.3px;line-height:120%\"><a>x</a></div>", "0 0 800 39.95, 0 0 800 39.95, 0 2 33.3 34")]
    [InlineData("<div style=\"font-size:15px;line-height:1.537\"><a>x</a></div>", "0 0 800 23.05, 0 0 800 23.05, 0 4 15.02 15")]
    [InlineData("<div style=\"font-size:11.5pt;line-height:1.5\">x</div>", "0 0 800 22.98, 0 0 800 22.98")]
    [InlineData("<div style=\"font-size:11.5pt;line-height:23px\">x</div>", "0 0 800 23, 0 0 800 23")]
    [InlineData("<div style=\"font-size:15px;line-height:22.995px\"><a>x</a></div>", "0 0 800 23, 0 0 800 23, 0 4 15.02 15")]
    [InlineData("<div style=\"font-size:15px;line-height:1.533\"><a>x</a></div>", "0 0 800 22.98, 0 0 800 22.98, 0 3 15.02 15")]
    public void Line_heights_are_whole_layout_units_as_in_Chrome(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb.<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb,<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb;<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb!<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb)<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bb.\"<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbbb<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb-<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb-<a style=\"unicode-bidi:isolate\">abcd</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb.<a style=\"unicode-bidi:isolate\">abcd</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbbb<a style=\"unicode-bidi:isolate\">abcd</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb <a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 32, 0 0 160 32, 0 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa <a style=\"unicode-bidi:isolate\">[12]</a>bbbb c</div>",
        "0 0 800 48, 0 0 160 48, 0 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaaa <a style=\"unicode-bidi:isolate\">[1]</a>[23] c</div>",
        "0 0 800 32, 0 0 160 32, 80.02 0 48.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aa bbb.<a style=\"unicode-bidi:isolate\">[1]</a><a style=\"unicode-bidi:isolate\">[23]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 48.02 16, 112.03 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaaa <a style=\"unicode-bidi:isolate\">[1]</a>-bbb c</div>",
        "0 0 800 32, 0 0 160 32, 80.02 0 48.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaaa <a style=\"unicode-bidi:isolate\">[1]</a>(bbb c</div>",
        "0 0 800 32, 0 0 160 32, 80.02 0 48.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb–<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb中<a style=\"unicode-bidi:isolate\">中中</a> c</div>",
        "0 0 800 32, 0 0 160 32, 0 0 144.03 32"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb?<a style=\"unicode-bidi:isolate\">abcd</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb%<a style=\"unicode-bidi:isolate\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:120px\">aaa bbb中<a style=\"unicode-bidi:isolate\">中中</a> c</div>",
        "0 0 800 32, 0 0 120 32, 16.02 16 32.02 16"
    )]
    [InlineData(
        "<div style=\"width:100px\">中中中中中<a style=\"unicode-bidi:isolate\">中中</a>中中</div>",
        "0 0 800 32, 0 0 100 32, 0 0 96.03 32"
    )]
    [InlineData(
        "<div style=\"width:100px\">中中中中中<a style=\"unicode-bidi:isolate\">abc</a>中中</div>",
        "0 0 800 32, 0 0 100 32, 16.02 16 48.02 16"
    )]
    [InlineData(
        "<div style=\"width:100px\">中中中中中<a style=\"unicode-bidi:isolate\">中中中中中中</a>中中</div>",
        "0 0 800 48, 0 0 100 48, 0 0 96.03 32"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb-<a style=\"unicode-bidi:bidi-override\">abcd</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb.<a style=\"unicode-bidi:embed\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData("<div style=\"width:160px\">aaa bbb.<a dir=ltr>[12]</a> c</div>", "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16")]
    [InlineData("<div style=\"width:160px\">aaa bbb.<bdi>[12]</bdi> c</div>", "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16")]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb.<a style=\"unicode-bidi:isolate-override\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb.<a style=\"unicode-bidi:plaintext\">[12]</a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa <a style=\"unicode-bidi:isolate\">bbb-</a>abcd c</div>",
        "0 0 800 32, 0 0 160 32, 64.02 0 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa <a style=\"unicode-bidi:isolate\">bbb-</a><i>abcd</i> c</div>",
        "0 0 800 32, 0 0 160 32, 64.02 0 64.02 16, 0 16 64.02 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb-<a style=\"unicode-bidi:isolate\"><i style=\"display:inline-block;width:64px\">x</i></a> c</div>",
        "0 0 800 48, 0 0 160 48, 64.02 16 64 16, 64.02 16 64 16"
    )]
    [InlineData(
        "<div style=\"width:160px\">aaa bbb-<a style=\"unicode-bidi:isolate\"> abcd</a> c</div>",
        "0 0 800 32, 0 0 160 32, 0 16 64.02 16"
    )]
    public void No_line_ends_in_front_of_an_isolate(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);

    // A multiple of the font size is one of the nearest layout unit to it: 21.609 px of 14.4 px, not 21.59.
    [Theory]
    [InlineData(
        "<!doctype html><div style=\"width:16px;font-size:14.4px;line-height:1.5\">a a a a a a a a a a a a a a a a a a a a</div><div style=\"width:16px;font-size:14.3px;line-height:1.43\">a a a a a a a a a a a a a a a a a a a a</div>",
        "8 8 784 840.94, 8 8 16 432.19, 8 440.19 16 408.75"
    )]
    public void A_number_for_a_line_height_counts_in_layout_units(string html, string boxes) =>
        FuzzedLayoutTests.MatchDocument(html, boxes);
}
