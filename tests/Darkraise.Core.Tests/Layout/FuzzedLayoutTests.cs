using System.Globalization;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

// Small documents that tools/webview/layout_fuzz.mjs found laid out unlike Chrome. The expected numbers are Chrome's: the
// border boxes of the body and all in it, in document order, in an 800 by 600 viewport.
[Trait("Category", "Webview")]
public sealed class FuzzedLayoutTests
{
    [Theory]
    [InlineData(
        "<div style='height:70px;min-height:fit-content;aspect-ratio:1'>xxx xxxx xxxxxxx</div>",
        "0 0 800 112, 0 0 112 112"
    )]
    [InlineData(
        "<div style='height:87px;min-height:min-content;aspect-ratio:3/2;padding-top:5%'>xxxxx xx xx xxxxxx xxxxxxx xxxxxx</div>",
        "0 0 800 127, 0 0 130.5 127"
    )]
    [InlineData(
        "<div style='max-height:min-content;aspect-ratio:3/2;width:60px'>xxxxx xx xx xxxxxx</div>",
        "0 0 800 40, 0 0 60 40"
    )]
    [InlineData(
        "<div style='height:10px;min-height:min-content;aspect-ratio:3/2;width:60px'>xxxxx xx xx xxxxxx</div>",
        "0 0 800 40, 0 0 60 40"
    )]
    [InlineData(
        "<div style='min-height:min-content;aspect-ratio:3/2;width:200px;box-sizing:border-box;padding:10px;height:5px'>xxxxx</div>",
        "0 0 800 133.33, 0 0 200 133.33"
    )]
    [InlineData(
        "<table style='min-height:max-content;aspect-ratio:2;border-left:5px solid'><tbody><tr><td>x xxxxxxx</td></tr></tbody></table>",
        "0 0 800 75, 0 0 155.02 75, 7 2 146.02 71, 7 2 146.02 71, 7 2 146.02 71"
    )]
    public void A_sizing_keyword_as_a_limit_of_the_height_follows_the_ratio(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='display:table;aspect-ratio:2;border-left:10px solid;border-top:6px solid;width:100px'>x</div>",
        "0 0 800 51, 0 0 110 51"
    )]
    [InlineData(
        "<div style='display:table;aspect-ratio:2;border-left:10px solid;border-top:6px solid;width:100px;box-sizing:border-box'>x</div>",
        "0 0 800 45, 0 0 100 45"
    )]
    [InlineData(
        "<table style='aspect-ratio:2;border-left:10px solid;border-top:6px solid;width:100px'><tr><td>x</table>",
        "0 0 800 45, 0 0 100 45, 12 8 86 35, 12 8 86 35, 12 8 86 35"
    )]
    [InlineData(
        "<table style='aspect-ratio:2;padding:10px;width:100px'><tr><td>x</table>",
        "0 0 800 42, 0 0 100 42, 12 12 76 18, 12 12 76 18, 12 12 76 18"
    )]
    [InlineData(
        "<div style='position:absolute;display:table;aspect-ratio:2;border-left:10px solid;border-top:6px solid;width:100px'>x</div>",
        "0 0 800 0, 0 0 110 51"
    )]
    public void A_tables_ratio_is_that_of_its_width_without_its_edges(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<table style='width:30px;table-layout:fixed'><tr><td style='width:40px'>x<td>x<td>x</table>",
        "0 0 800 22, 0 0 50 22, 2 2 46 18, 2 2 46 18, 2 2 42 18, 46 2 0 18, 48 2 0 18"
    )]
    [InlineData(
        "<table style='width:30px;table-layout:fixed'><tr><td style='width:40px'>x<td style='border:5px solid;padding:3px'>x y<td>x</table>",
        "0 0 800 52, 0 0 50 52, 2 2 46 48, 2 2 46 48, 2 2 42 48, 46 2 0 48, 48 2 0 48"
    )]
    [InlineData(
        "<table style='width:10px;table-layout:fixed'><tr><td style='border:5px solid;padding:3px'>x y<td>x</table>",
        "0 0 800 52, 0 0 10 52, 2 2 6 48, 2 2 6 48, 2 2 2 48, 6 2 2 48"
    )]
    [InlineData(
        "<table style='width:100px;table-layout:fixed'><tr><td style='width:100%'>x y<td style='padding:9px'>x</table>",
        "0 0 800 38, 0 0 100 38, 2 2 96 34, 2 2 96 34, 2 2 94 34, 98 2 0 34"
    )]
    [InlineData(
        "<table style='width:fit-content;table-layout:fixed'><tr><td>x<td>xxxxxx</table>",
        "0 0 800 22, 0 0 122.03 22, 2 2 118.03 18, 2 2 118.03 18, 2 2 58.02 18, 62.02 2 58.02 18"
    )]
    [InlineData(
        "<table style='width:min-content;table-layout:fixed'><tr><td>x<td>xxxxxx yy</table>",
        "0 0 800 38, 0 0 6 38, 2 2 2 34, 2 2 2 34, 2 2 0 34, 4 2 0 34"
    )]
    [InlineData(
        "<table style='width:min-content;table-layout:fixed'><tr><td style='width:50px'>x<td>xxxxxx yy</table>",
        "0 0 800 38, 0 0 58 38, 2 2 54 34, 2 2 54 34, 2 2 52 34, 56 2 0 34"
    )]
    [InlineData(
        "<table style='width:fit-content;table-layout:fixed'><tr><td>x<td>xxxxxx<tr><td>xxx<td>xxxxxxxxxx</table>",
        "0 0 800 42, 0 0 122.03 42, 2 2 118.03 38, 2 2 118.03 18, 2 2 58.02 18, 62.02 2 58.02 18, 2 22 118.03 18, 2 22 58.02 18, 62.02 22 58.02 18"
    )]
    [InlineData(
        "<div style='width:60px'><table style='width:fit-content;table-layout:fixed'><tr><td>x<td>xxxxxx yy</table></div>",
        "0 0 800 38, 0 0 60 38, 0 0 60 38, 2 2 56 34, 2 2 56 34, 2 2 27 34, 31 2 27 34"
    )]
    public void A_column_of_a_fixed_table_may_be_narrower_than_the_edges_of_its_cells(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("<div style='position:absolute;justify-self:center'>x</div>", "0 0 800 0, 391.98 0 16.02 16")]
    [InlineData("<div style='position:absolute;justify-self:right'>x</div>", "0 0 800 0, 783.98 0 16.02 16")]
    [InlineData(
        "<div style='width:200px;margin-left:50px;padding:10px;position:relative'>ab<div style='position:absolute;justify-self:center'>x</div></div>",
        "0 0 800 36, 50 0 220 36, 51.98 26 16.02 16"
    )]
    [InlineData(
        "<div style='width:200px;margin-left:50px;padding:10px'>ab<span style='position:absolute;justify-self:end'>x</span>cd</div>",
        "0 0 800 36, 50 0 220 36, 76 10 16.02 16"
    )]
    [InlineData("<div style='position:absolute;align-self:center'>x</div>", "0 0 800 0, 0 -8 16.02 16")]
    [InlineData(
        "<div style='position:relative;width:100px;height:100px;justify-items:center'><div style='position:absolute;'>x</div></div>",
        "0 0 800 100, 0 0 100 100, 41.98 0 16.02 16"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px;'><div style='position:absolute;justify-self:center;width:300px'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 50 100 300 16"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px;'><div style='position:absolute;align-self:end;left:0'>x</div><p>y</div>",
        "0 100 800 200, 100 100 200 200, 100 84 16.02 16, 100 100 200 16"
    )]
    public void Self_alignment_moves_an_absolute_box_about_its_static_position(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("<div style='position:absolute;justify-self:center;left:0;right:0'>x</div>", "0 0 800 0, 391.98 0 16.02 16")]
    [InlineData(
        "<div style='position:absolute;justify-self:center;left:100px;right:0;width:50px'>x</div>",
        "0 0 800 0, 425 0 50 16"
    )]
    [InlineData(
        "<div style='position:absolute;justify-self:end;left:100px;right:0;width:50px;margin-right:5px'>x</div>",
        "0 0 800 0, 745 0 50 16"
    )]
    [InlineData("<div style='position:absolute;align-self:center;top:0;bottom:0'>x</div>", "0 0 800 0, 0 292 16.02 16")]
    [InlineData(
        "<div style='position:absolute;align-self:end;top:100px;bottom:0;height:40px;margin:3px'>x</div>",
        "0 0 800 0, 3 557 16.02 40"
    )]
    [InlineData("<div style='position:absolute;align-self:end;top:100px;bottom:0'>x</div>", "0 0 800 0, 0 584 16.02 16")]
    [InlineData(
        "<div style='position:absolute;align-self:start;top:100px;bottom:0;left:0;right:0'>x</div>",
        "0 0 800 0, 0 100 800 16"
    )]
    [InlineData(
        "<div style='position:absolute;place-self:unsafe center;inset:0;width:900px;height:700px'>x</div>",
        "0 0 800 0, -50 -50 900 700"
    )]
    [InlineData(
        "<div style='position:relative;width:100px;height:100px;display:grid'><div style='position:absolute;inset:0;width:20px;height:20px;place-self:end'>x</div></div>",
        "0 0 800 100, 0 0 100 100, 80 80 20 20"
    )]
    [InlineData(
        "<div style='position:relative;width:100px;height:100px;'><div style='position:absolute;inset:0;place-self:center;display:table'>x</div></div>",
        "0 0 800 100, 0 0 100 100, 41.98 42 16.02 16"
    )]
    [InlineData(
        "<div style='position:relative;width:100px;height:100px;'><div style='position:absolute;inset:0;place-self:center;aspect-ratio:2;'>x</div></div>",
        "0 0 800 100, 0 0 100 100, 41.98 42 16.02 16"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px'><div style='position:absolute;place-self:center;left:80px;right:10px;top:80px;bottom:10px;width:160px;height:160px'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 140 140 160 160"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px'><div style='position:absolute;place-self:end;left:80px;right:80px;top:80px;bottom:80px;width:160px;height:160px'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 100 100 160 160"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px'><div style='position:absolute;place-self:center;left:80px;right:80px;top:80px;bottom:80px;width:260px;height:260px'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 100 100 260 260"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px'><div style='position:absolute;place-self:start;left:80px;right:80px;top:80px;bottom:80px;width:160px;height:160px'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 140 140 160 160"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px'><div style='position:absolute;place-self:unsafe end;left:80px;right:80px;top:80px;bottom:80px;width:160px;height:160px'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 60 60 160 160"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px'><div style='position:absolute;place-self:center;inset:0;margin:auto 0 0 auto'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 283.98 284 16.02 16"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px'><div style='position:absolute;place-self:self-end left;inset:0;'>x</div></div>",
        "0 100 800 200, 100 100 200 200, 100 284 16.02 16"
    )]
    [InlineData(
        "<div style='position:relative;width:200px;height:200px;margin:100px;'><div style='position:absolute;justify-self:center;align-self:center;top:0;bottom:0'>xxx xxx xxx xxx</div><p>y</div>",
        "0 100 800 200, 100 100 200 200, 100 184 200 32, 100 100 200 16"
    )]
    public void Self_alignment_places_an_absolute_box_between_its_insets(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("<span><b style='position:relative;right:13px'>x</b></span>", "0 0 800 16, -13 0 16.02 16, -13 0 16.02 16")]
    [InlineData(
        "<span>a<b style='position:relative;right:13px;top:4px'>x</b></span>",
        "0 0 800 16, 0 0 19.03 20, 3.02 4 16.02 16"
    )]
    [InlineData(
        "<span><b style='position:relative;right:13px'>x</b><i>y</i></span>",
        "0 0 800 16, -13 0 45.03 16, -13 0 16.02 16, 16.02 0 16.02 16"
    )]
    [InlineData(
        "<span>a<b style='background:red;padding:3px;margin:4px'>x</b></span>",
        "0 0 800 16, 0 0 46.03 16, 20.02 -3 22.02 22"
    )]
    [InlineData(
        "<div style='width:40px'><span>aa aa <b style='position:relative;right:13px'>x</b></span></div>",
        "0 0 800 48, 0 0 40 48, -13 0 45.02 48, -13 32 16.02 16"
    )]
    [InlineData("<i><b style='padding:3px;margin:4px 0'>x</b></i>", "0 0 800 16, 0 0 22.02 16, 0 -3 22.02 22")]
    [InlineData(
        "<i>a<b><u style='padding:3px 0;margin-right:4px'>x</u></b></i>",
        "0 0 800 16, 0 0 36.03 16, 16.02 0 20.02 16, 16.02 -3 16.02 22"
    )]
    public void An_inline_box_without_one_of_its_own_is_around_what_is_in_it(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div><span style='display:inline-block;max-height:11px;vertical-align:bottom'>x</span></div>",
        "0 0 800 16, 0 0 800 16, 0 5 16.02 11"
    )]
    [InlineData(
        "<div>y<span style='display:inline-block;height:6px;vertical-align:bottom'>x<br>x</span></div>",
        "0 0 800 16, 0 0 800 16, 16.02 10 16.02 6, 32.03 10 0 16"
    )]
    public void A_box_at_the_bottom_of_a_line_takes_no_more_than_its_height(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("x<span style='border-left:5px solid'><div>x</div></span>", "0 0 800 32, 0 0 800 32, 0 16 800 16")]
    [InlineData("<span style='border-right:5px solid'><div>x</div></span>", "0 0 800 32, 0 0 800 32, 0 0 800 16")]
    [InlineData(
        "<div style='width:fit-content'><span style='padding-left:19px'><div>x</div></span></div>",
        "0 0 800 32, 0 0 19 32, 0 0 19 32, 0 16 19 16"
    )]
    [InlineData(
        "<div style='width:fit-content'>xx<span style='padding-left:9px'><div>x</div>xx</span></div>",
        "0 0 800 48, 0 0 41.02 48, 0 0 41.02 48, 0 16 41.02 16"
    )]
    public void Edges_beside_a_block_in_an_inline_have_a_line_of_their_own(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<span>x<span style='position:absolute'>x</span><div>x</div></span>",
        "0 0 800 32, 0 0 800 32, 16.02 0 16.02 16, 0 16 800 16"
    )]
    [InlineData(
        "<span>x<br><span style='position:absolute'>x</span><div>x</div></span>",
        "0 0 800 32, 0 0 800 32, 16.02 0 0 16, 0 16 16.02 16, 0 16 800 16"
    )]
    public void An_out_of_flow_box_before_a_block_stays_on_the_line_it_ends(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='display:inline-block'>x<span><div>x</div></span></div>y",
        "0 0 800 32, 0 0 16.02 32, 0 16 16.02 16, 0 16 16.02 16"
    )]
    public void A_block_in_an_inline_gives_its_baseline_and_leaves_the_boxes_beside_it(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:90px'>xxx<span><b style='display:inline-block;width:80px'>x</b></span></div>",
        "0 0 800 32, 0 0 90 32, 0 16 80 16, 0 16 80 16"
    )]
    public void No_line_ends_between_a_word_and_an_inline_block_that_opens_a_box(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("<div style='width:fit-content;text-indent:calc(40% - 14px)'>x</div>", "0 0 800 16, 0 0 2.02 16")]
    public void A_calculated_indent_counts_in_a_width_that_fits_the_content(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("<span style='display:inline-block;height:56px;vertical-align:-20%'>x</span>", "0 0 800 59.19, 0 3.19 16.02 56")]
    public void A_percentage_vertical_align_is_of_the_line_height_of_an_inline_block(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:80px'><div style='width:111px;margin-left:auto'>x</div></div>",
        "0 0 800 16, 0 0 80 16, 0 0 111 16"
    )]
    [InlineData(
        "<div style='width:200px'><div style='width:120px;margin-left:auto;margin-right:100px'>x</div></div>",
        "0 0 800 16, 0 0 200 16, 0 0 120 16"
    )]
    public void An_auto_start_margin_is_never_negative(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:20px'><div style='display:flex;justify-content:flex-end'><div style='max-width:calc(10% - 9px)'>x</div></div></div>",
        "0 0 800 16, 0 0 20 16, 0 0 20 16, 20 0 0 16"
    )]
    public void A_negative_calculated_size_is_zero(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='text-align:right'><span style='position:absolute'>x</span></div>",
        "0 0 800 0, 0 0 800 0, 800 0 16.02 16"
    )]
    [InlineData(
        "<div style='text-align:center;text-indent:10px;width:100px'><div>b</div><span style='position:absolute'>x</span></div>",
        "0 0 800 16, 0 0 100 16, 0 0 100 16, 60 16 26.02 16"
    )]
    [InlineData(
        "<div style='text-align:center;text-indent:10px;width:100px'><div style='position:absolute'>x</div></div>",
        "0 0 800 0, 0 0 100 0, 0 0 26.02 16"
    )]
    public void An_absolute_inline_without_insets_starts_where_its_line_would(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='display:grid;grid-template-columns:80px auto'><div style='position:relative;left:10%;top:50%'>x</div></div>",
        "0 0 800 16, 0 0 800 16, 8 8 80 16"
    )]
    public void Relative_insets_in_a_grid_are_percentages_of_the_area(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("<div style='display:table-cell'>x</div>", "0 0 800 16, 0 0 16.02 16")]
    [InlineData(
        "<div style='width:200px;border:1px solid'>a<div style='display:table-cell;width:40px'>x</div> <div style='display:table-cell'>x</div>b</div>",
        "0 0 800 50, 0 0 202 50, 1 17 40 16, 41 17 16.02 16"
    )]
    [InlineData(
        "<div style='width:200px'><div style='display:table-row'><div style='display:table-cell'>x</div><div>y</div></div><div style='display:table-caption'>x</div></div>",
        "0 0 800 32, 0 0 200 32, 0 16 32.03 16, 0 16 16.02 16, 16.02 16 16.02 16, 0 0 32.03 16"
    )]
    public void Stray_table_parts_share_an_anonymous_table(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<table><tbody><tr><td>x</td><td style='width:105%'>x</td></tr></tbody></table>",
        "0 0 800 22, 0 0 800 22, 2 2 796 18, 2 2 796 18, 2 2 18.02 18, 22.02 2 775.98 18"
    )]
    [InlineData(
        "<div style='width:20px'><table><tbody><tr><td>x</td><td style='width:100%'>x</td></tr></tbody></table></div>",
        "0 0 800 22, 0 0 20 22, 0 0 42.03 22, 2 2 38.03 18, 2 2 38.03 18, 2 2 18.02 18, 22.02 2 18.02 18"
    )]
    public void Columns_that_ask_for_the_whole_table_make_it_as_wide_as_it_can_be(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='display:inline-table;padding:7px'><div style='display:table-cell;vertical-align:middle'>x</div></div>",
        "0 0 800 30, 0 0 30.02 30, 7 7 16.02 16"
    )]
    [InlineData(
        "<div style='display:inline-table;border:5px solid'><div style='display:table-cell;vertical-align:middle;padding:0 0 9px'>x</div></div>y",
        "0 0 800 35, 0 0 26.02 35, 5 5 16.02 25"
    )]
    [InlineData(
        "<div style='display:flex;align-items:baseline'><div style='display:table'><div style='display:table-cell;vertical-align:middle;padding:5px'>x</div></div>y</div>",
        "0 0 800 26, 0 0 800 26, 0 0 26.02 26, 0 0 26.02 26"
    )]
    public void A_table_without_a_baseline_cell_stands_on_its_first_rows_content(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='border-collapse:collapse'><div style='display:inline-block'><div style='display:table-cell;border:4px solid'>x</div></div></div>",
        "0 0 800 27, 0 0 800 27, 0 0 24.02 24, 2 2 20.02 20"
    )]
    public void An_anonymous_table_counts_its_collapsed_border(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<table style='aspect-ratio:1 / 2'><tbody><tr><td>x</td></tr></tbody></table>",
        "0 0 800 44.03, 0 0 22.02 44.03, 2 2 18.02 40.03, 2 2 18.02 40.03, 2 2 18.02 40.03"
    )]
    public void Rows_fill_the_height_a_ratio_gives_a_table(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:64px'><table style='min-width:max-content'><tbody><tr><td>xxxx xxx</td></tr></tbody></table></div>",
        "0 0 800 22, 0 0 64 22, 0 0 134.02 22, 2 2 130.02 18, 2 2 130.02 18, 2 2 130.02 18"
    )]
    [InlineData(
        "<div style='display:inline-block'><table style='max-width:36px'><tbody><tr><td>xx</td></tr></tbody></table></div>",
        "0 0 800 25, 0 0 38.02 22, 0 0 38.02 22, 2 2 34.02 18, 2 2 34.02 18, 2 2 34.02 18"
    )]
    public void No_limit_makes_a_table_narrower_than_its_columns_and_keywords_are_limits(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='display:flex'><table><tr><td style='width:20%'>xxxx</td><td>x</td></tr></table></div>",
        "0 0 800 22, 0 0 800 22, 0 0 90.03 22, 2 2 86.03 18, 2 2 86.03 18, 2 2 66.02 18, 70.02 2 18.02 18"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:max-content'><table><tr><td style='width:100%'>xx</td><td>x</td></tr></table></div>",
        "0 0 800 22, 0 0 800 22, 0 0 58.03 22, 2 2 54.03 18, 2 2 54.03 18, 2 2 34.02 18, 38.02 2 18.02 18"
    )]
    [InlineData(
        "<table><tr><td><table><tr><td style='width:100%'>x</td><td>x</td></tr></table></td></tr></table>",
        "0 0 800 28, 0 0 48.03 28, 2 2 44.03 24, 2 2 44.03 24, 2 2 44.03 24, 3 3 42.03 22, 5 5 38.03 18, 5 5 38.03 18, 5 5 18.02 18, 25.02 5 18.02 18"
    )]
    [InlineData(
        "<div style='display:flex;flex-direction:column;align-items:flex-start'><table><tr><td style='width:50%'>xxxx</td><td>x</td></tr></table></div>",
        "0 0 800 22, 0 0 800 22, 0 0 138.03 22, 2 2 134.03 18, 2 2 134.03 18, 2 2 66.02 18, 70.02 2 66.02 18"
    )]
    public void Percentage_columns_count_in_a_tables_own_width_but_not_in_that_of_an_item_or_a_cell_around_it(
        string html,
        string expected
    ) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<table style='width:max-content'><tr><td style='width:100%'>xx</td><td>x</td></tr></table>",
        "0 0 800 22, 0 0 58.03 22, 2 2 54.03 18, 2 2 54.03 18, 2 2 34.02 18, 38.02 2 18.02 18"
    )]
    public void A_table_whose_width_is_max_content_leaves_its_percentage_columns_out(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<table style='table-layout:fixed;width:112px;max-width:max-content'><tr><td>xxxxxx xxxxxx</td></tr></table>",
        "0 0 800 38, 0 0 112 38, 2 2 108 34, 2 2 108 34, 2 2 108 34"
    )]
    public void A_fixed_table_has_no_content_size_to_be_held_to(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:64px'><b style='display:inline-block'>xxxxxx</b><span style='line-height:30px'><div>x</div></span></div>",
        "0 0 800 46, 0 0 64 46, 0 0 96.02 16, 0 16 64 30, 0 16 64 30"
    )]
    [InlineData(
        "<div style='width:64px'>xx<span style='line-height:30px;padding:50px'><div>x</div></span></div>",
        "0 0 800 106, 0 0 64 106, 0 -27 64 176, 0 46 64 30"
    )]
    [InlineData(
        "<div style='width:64px'>xxxxxx<span style='line-height:30px;padding:2px'><div>x</div></span></div>",
        "0 0 800 90, 0 0 64 90, 0 5 98.02 80, 0 30 64 30"
    )]
    [InlineData(
        "<div style='width:64px;white-space:nowrap'>xx<span style='line-height:30px;padding:50px'><div>x</div></span></div>",
        "0 0 800 90, 0 0 64 90, 0 -43 82.02 176, 0 30 64 30"
    )]
    public void Boxes_open_behind_a_line_that_has_no_room_for_them_before_a_block(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<span style='display:inline-block'><span><div style='overflow:hidden;margin-bottom:4px'>x</div></span></span>",
        "0 0 800 23, 0 0 16.02 20, 0 0 16.02 16, 0 0 16.02 16"
    )]
    public void A_scroll_container_in_an_inline_gives_an_inline_block_its_bottom_edge(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='text-align:right;width:200px'><div>a</div><span style='position:absolute'>x</span>xx</div>",
        "0 0 800 32, 0 0 200 32, 0 0 200 16, 167.98 16 16.02 16"
    )]
    public void An_absolute_inline_before_text_starts_with_it(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='white-space:pre'>a <i style='display:table-cell'>x</i> <i style='display:table-cell'>y</i> b</div>",
        "0 0 800 80, 0 0 800 80, 0 16 16.02 16, 0 48 16.02 16"
    )]
    public void Preserved_white_space_keeps_stray_cells_apart(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<table><tr><td style='height:42px;padding:0;vertical-align:baseline'>x<td style='padding:11px;vertical-align:baseline'>x</table>",
        "0 0 800 46, 0 0 60.03 46, 2 2 56.03 42, 2 2 56.03 42, 2 2 16.02 42, 20.02 2 38.02 42"
    )]
    [InlineData(
        "<table><tr><td style='padding:0;height:50px;vertical-align:baseline'><td style='padding:11px;vertical-align:baseline'>x</table>",
        "0 0 800 54, 0 0 44.02 54, 2 2 40.02 50, 2 2 40.02 50, 2 2 0 50, 4 2 38.02 50"
    )]
    [InlineData(
        "<table><tr><td style='height:42px;padding:0;vertical-align:baseline'>x<br>x<br>x<td style='padding:11px;vertical-align:baseline'>x</table>",
        "0 0 800 63, 0 0 60.03 63, 2 2 56.03 59, 2 2 56.03 59, 2 2 16.02 59, 18.02 13 0 16, 18.02 29 0 16, 20.02 2 38.02 59"
    )]
    [InlineData(
        "<div style='display:table-cell;height:26px;border-bottom:3px solid'></div><div style='display:table-cell;padding-bottom:9px'>x</div>",
        "0 0 800 29, 0 0 0 29, 0 0 16.02 29"
    )]
    public void Only_the_content_of_a_cell_counts_below_the_baseline(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData("<span><div style='display:table-cell'>x</div></span>", "0 0 800 16, 0 0 16.02 16, 0 0 16.02 16")]
    [InlineData("<span><span style='display:table-cell'>x</span></span>", "0 0 800 16, 0 0 16.02 16, 0 0 16.02 16")]
    [InlineData("<span>a<span style='display:table-cell'>x</span>b</span>", "0 0 800 16, 0 0 48.05 16, 16.02 0 16.02 16")]
    [InlineData(
        "<a href=x><span style='display:table-cell'>x</span><span style='display:table-cell'>yy</span></a>",
        "0 0 800 16, 0 0 48.03 16, 0 0 16.02 16, 16.02 0 32.02 16"
    )]
    [InlineData(
        "<div><a href=x> <span style='display:table-cell'>x</span> <span style='display:table-cell'>yy</span> </a></div>",
        "0 0 800 16, 0 0 800 16, 0 0 48.03 16, 0 0 16.02 16, 16.02 0 32.02 16"
    )]
    [InlineData(
        "<div style='text-align:center'><b><i><span style='display:table-cell'>x</span></i></b></div>",
        "0 0 800 16, 0 0 800 16, 391.98 0 16.02 16, 391.98 0 16.02 16, 391.98 0 16.02 16"
    )]
    [InlineData(
        "<div><b><span style='display:table-row'><i style='display:table-cell'>x</i></span></b></div>",
        "0 0 800 16, 0 0 800 16, 0 0 16.02 16, 0 0 16.02 16, 0 0 16.02 16"
    )]
    [InlineData(
        "<div><b style='padding:3px'><span style='display:table-cell'>x</span></b></div>",
        "0 0 800 16, 0 0 800 16, 0 -3 22.02 22, 3 0 16.02 16"
    )]
    [InlineData(
        "<div><b><p>k</p><span style='display:table-cell'>x</span></b></div>",
        "0 16 800 48, 0 16 800 48, 0 16 800 48, 0 16 800 16, 0 48 16.02 16"
    )]
    [InlineData(
        "<div><b><span style='display:table-cell'>x</span><p>k</p></b></div>",
        "0 0 800 48, 0 0 800 48, 0 0 800 48, 0 0 16.02 16, 0 32 800 16"
    )]
    [InlineData(
        "<div><b style='position:relative'><span style='display:table-cell'>x</span></b><b>u</b></div>",
        "0 0 800 16, 0 0 800 16, 0 0 16.02 16, 0 0 16.02 16, 16.02 0 16.02 16"
    )]
    [InlineData(
        "<div>zz<b><span style='display:table-caption'>x</span></b></div>",
        "0 0 800 19, 0 0 800 19, 32.02 3 16.02 16, 32.02 0 16.02 16"
    )]
    public void Table_parts_in_an_inline_box_make_an_inline_table(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<table><tr><th style='position:absolute'>h</th><th>b</th></tr><tr><td>x</td><td>y</td></tr></table>",
        "0 0 800 42, 0 0 42.03 42, 2 2 38.03 38, 2 2 38.03 18, 2 2 18.02 18, 22.02 2 18.02 18, 2 22 38.03 18, 2 22 18.02 18, 22.02 22 18.02 18"
    )]
    [InlineData(
        "<table><tr><th>b</th><th style='position:absolute'>h</th></tr><tr><td>x</td><td>yyyy</td></tr></table>",
        "0 0 800 42, 0 0 90.03 42, 2 2 86.03 38, 2 2 86.03 18, 2 2 18.02 18, 22.02 2 18.02 18, 2 22 86.03 18, 2 22 18.02 18, 22.02 22 66.02 18"
    )]
    [InlineData(
        "<table><tr><th>b</th><th style='position:fixed;clip-path:inset(50%);width:1px;height:1px;overflow:hidden'>h</th></tr></table>",
        "0 0 800 22, 0 0 24.02 22, 2 2 20.02 18, 2 2 20.02 18, 2 2 18.02 18, 22.02 2 3 3"
    )]
    [InlineData(
        "<table><caption style='position:absolute'>k</caption><tr><td>x</td></tr></table>",
        "0 0 800 24, 0 0 22.02 24, 2 2 16.02 16, 2 4 18.02 18, 2 4 18.02 18, 2 4 18.02 18"
    )]
    [InlineData(
        "<table><thead style='position:absolute'><tr><th>k</th><th>k</th></tr></thead><tr><td>x</td></tr></table>",
        "0 0 800 24, 0 0 22.02 24, 2 2 42.03 22, 4 4 38.03 18, 4 4 18.02 18, 24.02 4 18.02 18, 2 4 18.02 18, 2 4 18.02 18, 2 4 18.02 18"
    )]
    [InlineData(
        "<table><thead style='position:absolute'><tr><th>k</th><th>k</th></tr></thead><tbody><tr><td>x</td></tr></tbody></table>",
        "0 0 800 24, 0 0 22.02 24, 2 2 42.03 22, 4 4 38.03 18, 4 4 18.02 18, 24.02 4 18.02 18, 2 4 18.02 18, 2 4 18.02 18, 2 4 18.02 18"
    )]
    [InlineData(
        "<table><tbody><tr><td>x</td></tr></tbody><tbody style='position:absolute'><tr><th>k</th><th>k</th></tr></tbody></table>",
        "0 0 800 24, 0 0 22.02 24, 2 2 18.02 18, 2 2 18.02 18, 2 2 18.02 18, 2 22 42.03 22, 4 24 38.03 18, 4 24 18.02 18, 24.02 24 18.02 18"
    )]
    [InlineData(
        "<table><tr style='position:absolute'><td>x</td></tr><tr><td>x</td></tr></table>",
        "0 0 800 24, 0 0 22.02 24, 2 2 18.02 20, 2 2 22.02 22, 4 4 18.02 18, 2 4 18.02 18, 2 4 18.02 18"
    )]
    [InlineData(
        "<table><tr style='position:absolute'><td>x</td></tr></table>",
        "0 0 800 4, 0 0 4 4, 2 2 0 0, 2 2 22.02 22, 4 4 18.02 18"
    )]
    [InlineData(
        "<table><tr><td style='position:absolute'>x</td></tr></table>",
        "0 0 800 4, 0 0 4 4, 2 2 0 0, 2 2 0 0, 2 2 18.02 18"
    )]
    [InlineData(
        "<div style='display:table'><span style='position:absolute'>x</span><div style='display:table-row'><div style='display:table-cell'>aa</div><span style='position:absolute'>x</span></div></div>",
        "0 0 800 16, 0 0 32.02 16, 0 0 16.02 16, 0 0 32.02 16, 0 0 32.02 16, 32.02 0 16.02 16"
    )]
    [InlineData(
        "<div style='display:table'><div style='display:table-cell'>aa</div><span style='position:absolute'>x</span><div style='display:table-cell'>bb</div></div>",
        "0 0 800 16, 0 0 64.03 16, 0 0 32.02 16, 32.02 0 16.02 16, 32.02 0 32.02 16"
    )]
    [InlineData(
        "<div style='display:table'><div style='display:table-cell'>aa</div> <span style='position:absolute'>x</span> </div>",
        "0 0 800 16, 0 0 32.02 16, 0 0 32.02 16, 32.02 0 16.02 16"
    )]
    [InlineData(
        "<div style='display:table;border-spacing:3px'><div style='display:table-cell'>aa</div><div style='position:absolute'>x</div></div>",
        "0 0 800 22, 0 0 41.02 22, 3 3 32.02 16, 38.02 3 16.02 16"
    )]
    [InlineData(
        "<div style='display:table;border-spacing:3px'><div style='position:absolute'>x</div>aa<div style='position:absolute'>x</div></div>",
        "0 0 800 22, 0 0 38.02 22, 3 3 16.02 16, 3 19 16.02 16"
    )]
    [InlineData(
        "<div style='display:table-row'><div style='display:table-cell'>aa</div><div style='position:absolute'>x</div></div>",
        "0 0 800 16, 0 0 32.02 16, 0 0 32.02 16, 32.02 0 16.02 16"
    )]
    [InlineData(
        "<div style='display:table;border-spacing:3px'><div style='display:table-row'><div style='display:table-cell'>aa</div></div><div style='position:absolute'>x</div><div style='display:table-row'><div style='display:table-cell'>aa</div></div></div>",
        "0 0 800 44, 0 0 38.02 44, 3 3 32.02 16, 3 3 32.02 16, 3 22 16.02 16, 3 25 32.02 16, 3 25 32.02 16"
    )]
    [InlineData(
        "<table><tbody><tr><td>x</td></tr><tr style='display:block;position:absolute;width:0;height:0'><td>y</td></tr><tr><td>z</td></tr></tbody></table>",
        "0 0 800 44, 0 0 22.02 44, 2 2 18.02 40, 2 2 18.02 18, 2 2 18.02 18, 2 22 0 0, 4 24 18.02 18, 2 24 18.02 18, 2 24 18.02 18"
    )]
    [InlineData(
        "<table><tbody><tr><td>x</td></tr><tr style='position:absolute'><td>y</td></tr></tbody></table>",
        "0 0 800 24, 0 0 22.02 24, 2 2 18.02 20, 2 2 18.02 18, 2 2 18.02 18, 2 22 22.02 22, 4 24 18.02 18"
    )]
    public void What_leaves_the_flow_of_a_table_has_a_cell(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='columns:2;width:400px;font-size:14.4px'><p>a</p><p>b</p></div>",
        "0 0 800 36.59, 0 0 400 36.59, 0 14.39 193 15, 207 0 193 15"
    )]
    [InlineData(
        "<div style='columns:2;width:400px;font-size:14.5px'><p>a</p><p>b</p></div>",
        "0 0 800 36.75, 0 0 400 36.75, 0 14.5 192.5 15, 207.5 0 192.5 15"
    )]
    [InlineData(
        "<div style='columns:2;width:400px;font-size:14.6px'><p>a</p><p>b</p></div>",
        "0 0 800 36.89, 0 0 400 36.89, 0 14.59 192.5 15, 207.5 0 192.5 15"
    )]
    [InlineData(
        "<div style='columns:2;width:400px;font-size:13.49px'><p>a</p><p>b</p></div>",
        "0 0 800 34.23, 0 0 400 34.23, 0 13.48 193.5 14, 206.5 0 193.5 14"
    )]
    [InlineData(
        "<div style='columns:2;width:400px;font-size:14.4px;column-gap:1em'><p>a</p><p>b</p></div>",
        "0 0 800 36.59, 0 0 400 36.59, 0 14.39 192.8 15, 207.2 0 192.8 15"
    )]
    public void The_normal_gap_of_columns_is_the_font_size_in_whole_pixels(string html, string expected) =>
        MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style=\"display:inline-grid\"><div style=\"aspect-ratio:3 / 2\">x</div></div>",
        "0 0 800 16, 0 0 24 16, 0 0 24 16"
    )]
    [InlineData(
        "<div style=\"display:inline-grid;grid-template-columns:auto auto\"><div style=\"aspect-ratio:1\"></div><div style=\"height:50px\">x</div></div>",
        "0 0 800 53, 0 0 66.02 50, 0 0 50 50, 50 0 16.02 50"
    )]
    [InlineData(
        "<div style=\"display:inline-flex;height:2.5em\"><table style=\"aspect-ratio:3 / 2\"><tbody><tr><td>x</td></tr></tbody></table></div>",
        "0 0 800 40, 0 0 60 40, 0 0 60 40, 2 2 56 36, 2 2 56 36, 2 2 56 36"
    )]
    [InlineData(
        "<table><tbody><tr><td><table style=\"height:82px;aspect-ratio:1\"><tbody><tr><td>x</td></tr></tbody></table></td></tr></tbody></table>",
        "0 0 800 88, 0 0 88 88, 2 2 84 84, 2 2 84 84, 2 2 84 84, 3 3 82 82, 5 5 78 78, 5 5 78 78, 5 5 78 78"
    )]
    [InlineData(
        "<table style=\"max-height:79px;aspect-ratio:1\"><tbody><tr><td>x xxxxx</td></tr></tbody></table>",
        "0 0 800 79, 0 0 86 79, 2 2 82 75, 2 2 82 75, 2 2 82 75"
    )]
    [InlineData(
        "<table style=\"min-height:79px;aspect-ratio:1\"><tbody><tr><td>x xxxxx</td></tr></tbody></table>",
        "0 0 800 118.02, 0 0 118.02 118.02, 2 2 114.02 114.02, 2 2 114.02 114.02, 2 2 114.02 114.02"
    )]
    [InlineData(
        "<table style=\"height:90px;aspect-ratio:2\"><tbody><tr><td>x xxxxx</td></tr></tbody></table>",
        "0 0 800 90, 0 0 180 90, 2 2 176 86, 2 2 176 86, 2 2 176 86"
    )]
    [InlineData(
        "<div style=\"display:inline-flex;flex-direction:column\"><div style=\"display:table;width:35%;aspect-ratio:1\">xxxx</div></div>",
        "0 0 800 64.02, 0 0 64.02 64.02, 0 0 64.02 64.02"
    )]
    [InlineData(
        "<div style=\"display:inline-flex;flex-direction:column-reverse;align-items:baseline\"><span style=\"max-height:2em;aspect-ratio:1\">xx xxxxxx</span></div>",
        "0 0 800 32, 0 0 32 32, 0 0 32 32"
    )]
    [InlineData(
        "<div style=\"display:flex;flex-direction:column;align-items:flex-start\"><span style=\"max-height:2em;aspect-ratio:1\">xx xxxxxx</span></div>",
        "0 0 800 32, 0 0 800 32, 0 0 32 32"
    )]
    [InlineData(
        "<div style=\"display:flex;flex-direction:column;align-items:baseline\"><span style=\"max-height:2em;aspect-ratio:1\">xx xxxxxx</span></div>",
        "0 0 800 32, 0 0 800 32, 0 0 32 32"
    )]
    public void A_ratio_follows_the_size_around_it(string html, string expected) => MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style=\"display:grid;padding:9px 0 0 4px;width:100px\"><div style=\"position:absolute;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 4 9 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;padding:9px 0 0 4px;width:100px\"><div style=\"position:absolute;grid-row:2;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 4 9 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;padding:9px 0 0 4px;width:100px\"><div style=\"position:absolute;justify-self:end;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 87.98 9 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;padding:9px 0 0 4px;width:100px\"><div style=\"position:fixed;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 4 9 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;padding:9px 0 0 4px;width:100px\"><div style=\"position:fixed;grid-row:2;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 4 9 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;position:relative;padding:9px 0 0 4px;width:100px\"><div style=\"position:absolute;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 0 0 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;position:relative;padding:9px 0 0 4px;width:100px\"><div style=\"position:absolute;grid-row:2;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 0 25 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;position:relative;padding:9px 0 0 4px;width:100px\"><div style=\"position:absolute;grid-column:1 / 3;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 4 0 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;position:relative;padding:9px 0 0 4px;width:100px\"><div style=\"position:absolute;justify-self:end;\">x</div><div>x</div></div>",
        "0 0 800 25, 0 0 104 25, 87.98 0 16.02 16, 4 9 100 16"
    )]
    [InlineData(
        "<div style=\"display:grid;position:relative;padding:5px;width:200px;grid-template:30px 40px / 50px 60px;gap:3px\"><div style=\"position:absolute;grid-area:2 / 2;inset:0\">x</div><div style=\"position:absolute;grid-area:1 / 2 / 3 / 3;left:0;bottom:0\">x</div><div style=\"position:absolute;grid-column:2;right:0;width:50%\">x</div><div style=\"position:absolute;grid-row:-2 / -1;height:100%\">x</div></div>",
        "0 0 800 83, 0 0 210 83, 58 38 152 45, 58 62 16.02 16, 134 0 76 16, 0 38 16.02 40"
    )]
    [InlineData(
        "<div style=\"display:grid;position:relative;padding:5px;width:200px;grid-template:30px 40px / [a] 50px [b] 60px;\"><div style=\"position:absolute;grid-column:b;inset:0\">x</div><div style=\"position:absolute;grid-column:7 / 9;inset:0\">x</div><div style=\"position:absolute;grid-column:span 2 / 2;inset:0\">x</div><div style=\"position:absolute;grid-column:1 / span 2;inset:0\">x</div><div style=\"position:absolute;grid-area:2 / 2;place-self:center\">x</div><div style=\"grid-row:4\">y</div><div style=\"position:absolute;grid-row:4;inset:0\">x</div></div>",
        "0 0 800 96, 0 0 210 96, 55 0 60 96, 0 0 210 96, 0 0 55 96, 5 0 110 96, 124.48 57.5 16.02 16, 5 75 50 16, 0 75 210 21"
    )]
    public void What_leaves_the_flow_of_a_grid_has_an_area(string html, string expected) => MatchesChrome(html, expected);

    // The space in front of the link starts no line, and the one behind it hangs.
    [Fact]
    public void Only_texts_that_take_room_count_in_a_least_width()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<!doctype html><div style='font-size:14.08px;width:min-content'><b><i style='display:inline-block;width:25px;height:5px'></i></b> <a style='white-space:nowrap'>xxxxxxxx</a> | x</div>"
        );
        Assert.Equal(112.640625f, layout.BorderBox(document.Body!.Descendants().OfType<HtmlElement>().First())!.Value.Width);
    }

    // What is beside such a box shows where its baseline is.
    [Theory]
    [InlineData(
        "<div>a<span style='vertical-align:middle'>x<i style='display:inline-block;width:10px;height:60px'></i></span><b>b</b></div>",
        "0 0 800 63, 0 0 800 63, 16.02 47 26.02 16, 32.03 0 10 60, 42.03 24.91 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:middle'><span style='vertical-align:5px'>x</span></span><b>b</b></div>",
        "0 0 800 21, 0 0 800 21, 16.02 5 16.02 16, 16.02 0 16.02 16, 32.03 3.91 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:middle'><span style='font-size:40px'>x</span></span><b>b</b></div>",
        "0 0 800 40, 0 0 800 40, 16.02 19 40 16, 16.02 0 40 40, 56.02 13.41 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:text-top'><span style='font-size:40px'>x</span></span><b>b</b></div>",
        "0 0 800 40, 0 0 800 40, 16.02 19 40 16, 16.02 0 40 40, 56.02 0 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:text-bottom'><span style='font-size:40px'>x</span></span><b>b</b></div>",
        "0 0 800 40, 0 0 800 40, 16.02 19 40 16, 16.02 0 40 40, 56.02 24 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:text-top'>x<i style='display:inline-block;width:10px;height:60px'></i></span><b>b</b></div>",
        "0 0 800 63, 0 0 800 63, 16.02 47 26.02 16, 32.03 0 10 60, 42.03 0 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:text-bottom'>x<i style='display:inline-block;width:10px;height:60px;vertical-align:-10px'></i></span><b>b</b></div>",
        "0 0 800 60, 0 0 800 60, 16.02 37 26.02 16, 32.03 0 10 60, 42.03 44 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:5px'><span style='vertical-align:middle'>x</span></span><b>b</b></div>",
        "0 0 800 22.41, 0 0 800 22.41, 16.02 1.41 16.02 16, 16.02 0 16.02 16, 32.03 6.41 16.02 16"
    )]
    [InlineData(
        "<div>a<span style='vertical-align:-webkit-baseline-middle'>x<i style='display:inline-block;width:10px;height:60px'></i></span><b>b</b></div>",
        "0 0 800 63, 0 0 800 63, 16.02 47 26.02 16, 32.03 0 10 60, 42.03 18.5 16.02 16"
    )]
    [InlineData(
        "<div style='line-height:30px'>a<span style='vertical-align:middle;line-height:10px'>x<i style='display:inline-block;width:10px;height:60px'></i></span><b>b</b></div>",
        "0 0 800 60, 0 0 800 60, 16.02 47 26.02 16, 32.03 0 10 60, 42.03 23.41 16.02 16"
    )]
    public void Vertical_align_moves_a_box_with_what_is_in_it(string html, string expected) => MatchesChrome(html, expected);

    [Fact]
    public void A_break_asked_for_in_a_grid_that_its_ratio_sizes_leaves_the_columns_a_height()
    {
        const string Html =
            "<style>.r { display: grid; grid-template-columns: auto auto; aspect-ratio: 2 } .f { display: flex; align-items: baseline }"
            + "</style><body style='columns: 3; column-gap: 4px; height: 50px'>longerword<span class=r><span class=f><ul class=r>"
            + "<div></div><legend class=r style='break-before: column'></legend></ul></span></span>";
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load("<!DOCTYPE html>" + Html, 800, 600);
        Assert.Equal(50, layout.BorderBox(document.Body!)!.Value.Height);
    }

    // Its punctuation is in a box that was built before the letter behind it was met.
    [Theory]
    [InlineData(
        "<style>p::first-letter{float:left;font-size:32px}</style><p style='width:90px'><i>(</i>a b c d</p>",
        "0 16 800 32, 0 0 0 0, 0 16 90 32, 32.02 16 0 16"
    )]
    [InlineData(
        "<style>p::first-letter{float:left;font-size:32px}</style><p style='width:90px'><b><i>(</i></b><u>a</u> b c d</p>",
        "0 16 800 32, 0 0 0 0, 0 16 90 32, 32.02 16 0 16, 32.02 16 0 16, 32.02 16 16.02 16"
    )]
    [InlineData(
        "<style>p::before{content:'('}p::first-letter{float:left;font-size:32px}</style><p style='width:90px'><u>a</u> b c d</p>",
        "0 16 800 32, 0 0 0 0, 0 16 90 32, 32.02 16 16.02 16"
    )]
    [InlineData(
        "<style>div::first-letter{float:left;font-size:32px}</style><div><p style='width:90px'><i>(</i>a b c d</p></div>",
        "0 16 800 32, 0 0 0 0, 0 16 800 32, 0 16 90 32, 32.02 16 0 16"
    )]
    public void A_floating_first_letter_may_be_punctuation_in_a_box_of_its_own(string html, string expected) =>
        MatchesChrome(html, expected);

    // Chrome 150: U+2028 and U+2029 are where a line may end, not where it must.
    [Theory]
    [InlineData("<p style='width:70px'><i>a&#x2028;b</i></p>", "0 16 800 16, 0 16 70 16, 0 16 48.02 16")]
    [InlineData("<p style='width:20px'><i>a&#x2028;b</i></p>", "0 16 800 32, 0 16 20 32, 0 16 32.02 32")]
    [InlineData("<p style='width:20px;white-space:pre'><i>a&#x2029;b</i></p>", "0 16 800 16, 0 16 20 16, 0 16 48.02 16")]
    [InlineData("<div style='float:left;width:min-content'><i>a&#x2029;b</i></div>", "0 0 800 0, 0 0 32.02 32, 0 0 32.02 32")]
    public void A_line_separator_only_allows_a_break(string html, string expected) => MatchesChrome(html, expected);

    internal static void MatchesChrome(string html, string expected, ImageSize? picture = null)
    {
        const string Start = "<!doctype html><style>body { margin: 0 } table { border-spacing: 2px }</style><body>";
        MatchDocument(Start + html, expected, picture);
    }

    internal static void MatchDocument(string html, string expected, ImageSize? picture = null)
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html, 800, 600, background: picture);
        var boxes = new List<string>();
        Collect(document.Body!, layout, boxes);
        string[] places = expected.Split(", ");
        Assert.Equal(places.Length, boxes.Count);
        for (int i = 0; i < places.Length; i++)
        {
            float[] chrome = [.. places[i].Split(' ').Select(n => float.Parse(n, CultureInfo.InvariantCulture))];
            float[] ours = [.. boxes[i].Split(' ').Select(n => float.Parse(n, CultureInfo.InvariantCulture))];
            for (int side = 0; side < 4; side++)
                Assert.True(Math.Abs(chrome[side] - ours[side]) < 0.05f, $"Box {i}: {boxes[i]}, Chrome {places[i]}");
        }
    }

    private static void Collect(HtmlElement element, DocumentLayout layout, List<string> boxes)
    {
        LayoutRect box = layout.BorderBox(element) ?? default;
        boxes.Add(string.Create(CultureInfo.InvariantCulture, $"{box.X} {box.Y} {box.Width} {box.Height}"));
        foreach (HtmlElement child in element.ChildNodes.OfType<HtmlElement>())
            Collect(child, layout, boxes);
    }
}
