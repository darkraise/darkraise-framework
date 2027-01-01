namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class StyledBoxesTests
{
    [Theory]
    [InlineData(
        "<style>:root,:host{--w:200px} #a{width:var(--w)} p{height:5px;margin:0} ::slotted(p),p{width:70px}</style><div id=a>x</div><p></p>",
        "0 0 800 21, 0 0 0 0, 0 0 200 16, 0 16 70 5"
    )]
    [InlineData(
        "<style>div{height:10px} .x:not(:lang(ar)){padding-top:5px} div:lang(vi){width:100px} div:lang(vi-VN){width:90px}</style><div class=x lang=ar></div><div class=x></div><section lang=vi-VN><div></div></section><section lang=vi><div></div></section>",
        "0 0 800 45, 0 0 0 0, 0 0 800 10, 0 10 800 15, 0 25 800 10, 0 25 90 10, 0 35 800 10, 0 35 100 10"
    )]
    public void Selectors_of_shadow_trees_and_languages(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<style>@property --bs{syntax:\"*\";inherits:false;initial-value:solid} @property --w{syntax:\"<length>\";inherits:true;initial-value:40px} div{border-left:10px var(--bs)} p{margin:0;height:4px;width:var(--w)}</style><div><p></p><p style=\"--w:foo\"></p><p style=\"--w:50px\"></p><p style=\"--w:12\"></p></div>",
        "0 0 800 16, 0 0 0 0, 0 0 800 16, 10 0 40 4, 10 4 40 4, 10 8 50 4, 10 12 40 4"
    )]
    [InlineData(
        "<style>@property --n{syntax:\"<length>|auto\";inherits:false;initial-value:40px} p{margin:0;height:4px;width:var(--n)} div{height:3px}</style><section style=\"--n:77px\"><p></p><p style=\"--n:inherit\"></p><p style=\"--n:auto\"></p><div style=\"width:var(--n)\"></div></section>",
        "0 0 800 15, 0 0 0 0, 0 0 800 15, 0 0 40 4, 0 4 77 4, 0 8 800 4, 0 12 40 3"
    )]
    [InlineData(
        "<style>@property --bad{syntax:\"<length>\";inherits:false} @property --b2{syntax:\"<length>\";inherits:false;initial-value:2em} @property --b3{syntax:\"<foo>\";inherits:true;initial-value:3px} @property --b4{syntax:\"<length>+\";inherits:true;initial-value:3px 4px} p{margin:0;height:4px}</style><p style=\"width:var(--bad,10px)\"></p><p style=\"width:var(--b2,11px)\"></p><p style=\"width:var(--b3,12px)\"></p><p style=\"padding:var(--b4,13px)\"></p>",
        "0 0 800 22, 0 0 0 0, 0 0 10 4, 0 4 11 4, 0 8 12 4, 0 12 800 10"
    )]
    [InlineData(
        "<style>@property --a{syntax:\"<color>#\";inherits:true;initial-value:red,blue} @property --c{syntax:\"<custom-ident>\";inherits:false;initial-value:foo} @property --d{syntax:\"*\";inherits:false} p{margin:0;height:4px}</style><section style=\"--d:20px\"><p style=\"width:var(--d)\"></p><p style=\"width:var(--d,30px)\"></p><p style=\"--d:initial;width:var(--d,31px)\"></p></section>",
        "0 0 800 12, 0 0 0 0, 0 0 800 12, 0 0 800 4, 0 4 30 4, 0 8 31 4"
    )]
    public void Registered_custom_properties(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<div style=\"line-height:30px;font-size:20px\"><p style=\"margin:0;height:1lh\"></p><p style=\"margin:0;height:2lh;line-height:15px\"></p><p style=\"margin:0;height:3px;line-height:2lh\"></p><p style=\"margin:0;line-height:2lh\">x</p><p style=\"margin:0;height:1rlh\"></p><p style=\"margin:0;font-size:1lh\">x</p></div>",
        "0 0 800 169, 0 0 800 169, 0 0 800 30, 0 30 800 30, 0 60 800 3, 0 63 800 60, 0 123 800 16, 0 139 800 30"
    )]
    [InlineData(
        "<div style=\"font-size:20px\"><p style=\"margin:0;height:1lh\"></p><p style=\"margin:0;height:3lh;line-height:1.5\"></p><p style=\"margin:0;height:1lh;line-height:150%\"></p></div>",
        "0 0 800 140, 0 0 800 140, 0 0 800 20, 0 20 800 90, 0 110 800 30"
    )]
    public void Line_height_units(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<div style=\"width:200px;height:3px\"><p style=\"margin:0;height:3px;width:round(33%,10px)\"></p><p style=\"margin:0;height:3px;width:round(up,33%,7%)\"></p><p style=\"margin:0;height:3px;width:abs(-10%)\"></p><p style=\"margin:0;height:3px;width:hypot(30%,40%)\"></p><p style=\"margin:0;height:3px;width:calc(1px*sign(10%) + 5px)\"></p><p style=\"margin:0;height:3px;width:calc(1px * (100% / 1px))\"></p><p style=\"margin:0;height:3px;width:mod(33%,20px)\"></p></div>",
        "0 0 800 3, 0 0 200 3, 0 0 70 3, 0 3 70 3, 0 6 20 3, 0 9 100 3, 0 12 6 3, 0 15 200 3, 0 18 6 3"
    )]
    public void Math_functions_of_a_percentage(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<div>x<div style=\"display:inline-block\"><details><summary>s</summary><p>hidden<p>more</details></div>y</div>",
        "0 0 800 16, 0 0 800 16, 16.02 0 32.95 16, 16.02 0 32.95 16, 16.02 0 32.95 16, 16.02 32 32.95 16, 16.02 64 32.95 16"
    )]
    public void A_closed_details_has_the_baseline_of_its_summary(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<div style=\"font-size:20px\"><svg width=\"1.5em\" height=\"2em\" viewBox=\"0 0 10 10\"></svg><svg width=\"50%\" height=\"10\"></svg><svg width=\"10pt\" height=\"1rem\"></svg><svg width=\"-5\" height=\" 12 \"></svg><svg width=\"5abc\" height=\"7\"></svg></div>",
        "0 0 800 64, 0 0 800 64, 0 0 30 40, 30 30 400 10, 430 24 13.33 16, 443.33 28 0 12, 0 53 800 7"
    )]
    public void An_svg_takes_any_length_as_its_sides(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<ul><li>a<dl><dt>x<dd>y</dl></ul><dl><dt>a<dd>b<ul><li>c</ul><dl><dt>x</dl></dl>",
        "0 16 800 128, 0 16 800 48, 40 16 760 48, 40 32 760 32, 40 32 760 16, 80 48 720 16, 0 80 800 64, 0 80 800 16, 40 96 760 48, 40 112 760 16, 80 112 720 16, 40 128 760 16, 40 128 760 16"
    )]
    public void A_definition_list_in_a_list_has_no_margins(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<ul style=\"list-style-position:inside\"><li> a</li><li>  <b>a</b></li><li>a</li></ul><ol style=\"list-style-position:inside\"><li> a</li><li>a</li></ol><details><summary> s</summary></details>",
        "0 16 800 128, 0 16 800 48, 40 16 760 16, 40 32 760 16, 61 32 16.02 16, 40 48 760 16, 0 80 800 32, 40 80 760 16, 40 96 760 16, 0 128 800 16, 0 128 800 16"
    )]
    public void White_space_behind_a_marker_inside_its_item_goes_away(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<!doctype html><p><i><a style=\"padding:8px 0\">x</a></i> <i>y<a style=\"padding:8px 0\">x</a></i></p><p><i><b style=\"font-size:30px\">x</b></i></p><p><i><b style=\"border-left:3px solid;margin-left:5px\">x</b></i></p><p><i style=\"position:relative\"><a style=\"padding:8px 0\">x</a></i> <i style=\"background:red\"><a style=\"padding:8px 0\">x</a></i></p><p><i><b><a style=\"padding:8px 0\">x</a></b></i></p><p><i><img style=\"width:9px;height:30px\"><a style=\"padding:8px 0\">x</a></i> <i></i></p><p><span><i style=\"padding:3px\"></i></span></p>",
        "8 16 784 239, 8 16 784 16, 8 8 16.02 32, 8 8 16.02 32, 40.03 8 32.03 32, 56.05 8 16.02 32, 8 48 784 30, 8 59 30 16, 8 48 30 30, 8 94 784 16, 8 94 24.02 16, 13 94 19.02 16, 8 126 784 16, 8 126 16.02 16, 8 118 16.02 32, 40.03 126 16.02 16, 40.03 118 16.02 32, 8 158 784 16, 8 150 16.02 32, 8 150 16.02 32, 8 150 16.02 32, 8 190 784 33, 8 207 25.02 16, 8 190 9 30, 17 199 16.02 32, 33.02 207 0 16, 8 239 784 16, 8 236 6 22, 8 236 6 22"
    )]
    [InlineData(
        "<!doctype html><style>body { margin: 0 } i::before { content: 'x ' }</style><p><i></i></p><p><i></i> z</p>",
        "0 16 800 48, 0 16 800 16, 0 16 16.02 16, 0 48 800 16, 0 48 32.02 16"
    )]
    public void An_inline_box_that_shows_nothing_is_as_high_as_those_in_it(string html, string boxes) =>
        FuzzedLayoutTests.MatchDocument(html, boxes);
}
