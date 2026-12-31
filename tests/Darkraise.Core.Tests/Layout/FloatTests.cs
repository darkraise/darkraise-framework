using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

// The boxes, the computed values and what lies under a point are Chrome's.
[Trait("Category", "Webview")]
public sealed class FloatTests
{
    [Theory]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><b>aaa bbb ccc ddd eee fff ggg</b></div>",
        "0 0 800 32, 0 0 400 32, 0 0 100 40, 100 0 240.02 32"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div style='text-align:center'><b>aa</b></div><div style='text-align:right'><b>bb</b></div></div>",
        "0 0 800 32, 0 0 400 32, 0 0 100 40, 0 0 400 16, 233.98 0 32.02 16, 0 16 400 16, 367.98 16 32.02 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:300px;height:20px'></i><b>aaaaaaaaaa bb</b></div>",
        "0 0 800 36, 0 0 400 36, 0 0 300 20, 0 20 208.02 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px;margin:5px 7px 9px 11px'></i><b>aaa</b></div>",
        "0 0 800 16, 0 0 400 16, 11 5 100 40, 118 0 48.02 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><i style='float:left;width:150px;height:10px'></i><b>aaaa<span style='display:inline-block;height:30px'>a</span></b></div>",
        "0 0 800 30, 0 0 400 30, 0 0 100 40, 100 0 150 10, 250 0 80.03 16, 314.02 0 16.02 30"
    )]
    public void Lines_are_shortened_beside_floats_and_go_below_them(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:200px'><b>aaa bbb </b><i style='float:left;width:50px;height:20px'></i><b>ccc ddd</b></div>",
        "0 0 800 32, 0 0 200 32, 50 0 112.02 16, 0 0 50 20, 50 16 112.02 16"
    )]
    [InlineData(
        "<div style='width:200px'><b>aaa bbb ccc</b><i style='float:left;width:50px;height:20px'></i><b> ddd</b></div>",
        "0 0 800 32, 0 0 200 32, 0 0 176.02 16, 0 16 50 20, 50 16 48.02 16"
    )]
    [InlineData(
        "<div style='width:160px'><b>aaaa </b><i style='float:left;width:120px;height:20px'></i><i style='float:left;width:30px;height:20px'></i><b>bb cc dd</b></div>",
        "0 0 800 52, 0 0 160 52, 0 0 80.02 16, 0 16 120 20, 120 16 30 20, 0 0 112.03 52"
    )]
    [InlineData(
        "<div style='width:400px'><span>a<i style='float:left;width:100px;height:40px'></i><div>bb</div>c</span></div>",
        "0 0 800 48, 0 0 400 48, 0 0 400 48, 0 0 100 40, 0 16 400 16"
    )]
    public void A_float_met_in_a_line_stands_beside_it_or_below_it(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:250px'><i style='float:left;width:100px;height:40px'></i><i style='float:left;width:100px;height:40px'></i><i style='float:left;width:100px;height:40px'></i><i style='float:right;width:60px;height:24px'></i></div>",
        "0 0 800 0, 0 0 250 0, 0 0 100 40, 100 0 100 40, 0 40 100 40, 190 40 60 24"
    )]
    [InlineData(
        "<div style='width:150px'><i style='float:left;width:100px;height:40px'></i><i style='float:left;width:100px;height:40px'></i><i style='float:right;width:20px;height:10px'></i></div>",
        "0 0 800 0, 0 0 150 0, 0 0 100 40, 0 40 100 40, 130 40 20 10"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><i style='float:left;width:320px;height:10px;margin-left:-20px'></i></div>",
        "0 0 800 0, 0 0 400 0, 0 0 100 40, 80 0 320 10"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:inline-start;width:9px;height:9px'></i><i style='float:inline-end;width:9px;height:9px'></i></div>",
        "0 0 800 0, 0 0 400 0, 0 0 9 9, 391 0 9 9"
    )]
    public void Floats_stand_side_by_side_and_never_above_an_earlier_one(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><i style='float:right;width:60px;height:24px'></i><div style='clear:right'>a</div><div style='clear:both;margin-top:10px'>b</div></div>",
        "0 0 800 66, 0 0 400 66, 0 0 100 40, 340 0 60 24, 0 24 400 16, 0 50 400 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div>a</div><div style='clear:left;margin-top:80px'>b</div></div>",
        "0 0 800 112, 0 0 400 112, 0 0 100 40, 0 0 400 16, 0 96 400 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div style='clear:both'></div><p style='margin:20px 0'>a</p></div>",
        "0 0 800 76, 0 0 400 76, 0 0 100 40, 0 40 400 0, 0 60 400 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><b>a</b><br clear=left><b>b</b></div>",
        "0 0 800 56, 0 0 400 56, 0 0 100 40, 100 0 16.02 16, 116.02 0 0 16, 0 40 16.02 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div style='clear:inline-end'>a</div><i style='float:left;clear:left;width:9px;height:9px'></i></div>",
        "0 0 800 16, 0 0 400 16, 0 0 100 40, 0 0 400 16, 0 40 9 9"
    )]
    [InlineData(
        "<div style='width:400px'><div style='margin-top:10px'><i style='float:left;width:100px;height:40px'></i><div style='clear:left;margin-top:30px'>a</div></div></div>",
        "0 10 800 56, 0 10 400 56, 0 10 400 56, 0 10 100 40, 0 50 400 16"
    )]
    public void Clear_moves_a_box_below_the_floats_it_names(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:400px'><div><i style='float:left;width:100px;height:40px'></i></div><div style='display:flow-root'><i style='float:left;width:100px;height:40px'></i></div></div>",
        "0 0 800 40, 0 0 400 40, 0 0 400 0, 0 0 100 40, 100 0 300 40, 100 0 100 40"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div style='overflow:hidden'>aaa bbb</div></div>",
        "0 0 800 16, 0 0 400 16, 0 0 100 40, 100 0 300 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div style='overflow:hidden;width:350px'>aaa bbb</div></div>",
        "0 0 800 56, 0 0 400 56, 0 0 100 40, 0 40 350 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div style='overflow:hidden;margin-left:130px'>a</div></div>",
        "0 0 800 16, 0 0 400 16, 0 0 100 40, 130 0 270 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><table><tr><td style='padding:0'>aaa bbb</table></div>",
        "0 0 800 20, 0 0 400 20, 0 0 100 40, 100 0 116.02 20, 102 2 112.02 16, 102 2 112.02 16, 102 2 112.02 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><div style='display:flex'><i style='float:left;width:30px'>a</i>b</div></div>",
        "0 0 800 16, 0 0 400 16, 0 0 100 40, 100 0 300 16, 100 0 30 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><b style='display:inline-block;vertical-align:top'><i style='float:right;width:60px;height:24px'></i>aa</b></div>",
        "0 0 800 24, 0 0 400 24, 0 0 100 40, 100 0 92.02 24, 132.02 0 60 24"
    )]
    [InlineData(
        "<div style='width:400px'><div style='position:absolute'><i style='float:left;width:100px;height:40px'></i></div><table><tr><td style='padding:0'><i style='float:left;width:100px;height:40px'></i></table></div>",
        "0 0 800 44, 0 0 400 44, 0 0 100 40, 0 0 100 40, 0 0 104 44, 2 2 100 40, 2 2 100 40, 2 2 100 40, 2 2 100 40"
    )]
    public void A_formatting_context_holds_its_floats_and_stands_beside_those_outside(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:400px'><div style='margin-top:10px'><i style='float:left;width:100px;height:40px'></i><p style='margin:30px 0'>aaa</p></div></div>",
        "0 30 800 16, 0 30 400 16, 0 30 400 16, 0 30 100 40, 0 30 400 16"
    )]
    [InlineData(
        "<div style='width:400px'><p style='margin:0 0 20px'>a</p><i style='float:left;width:100px;height:40px'></i><p style='margin:30px 0'>b</p></div>",
        "0 0 800 62, 0 0 400 62, 0 0 400 16, 0 36 100 40, 0 46 400 16"
    )]
    [InlineData(
        "<div style='width:400px'><p style='margin:0 0 20px'>a</p><i style='float:left;width:100px;height:40px;margin:10px 0'></i><p style='margin:30px 0'>b</p></div>",
        "0 0 800 62, 0 0 400 62, 0 0 400 16, 0 46 100 40, 0 46 400 16"
    )]
    public void A_margin_that_collapses_through_the_container_takes_the_float_along(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:400px'><div style='float:right'><i style='float:left;width:50px;height:10px'></i>aaa</div></div>",
        "0 0 800 0, 0 0 400 0, 301.98 0 98.02 16, 301.98 0 50 10"
    )]
    [InlineData(
        "<div style='width:400px'><div style='width:max-content'><i style='float:left;width:100px;height:40px'></i><i style='float:right;width:60px;height:24px'></i><div style='clear:left'>aaa</div></div></div>",
        "0 0 800 56, 0 0 400 56, 0 0 160 56, 0 0 100 40, 100 0 60 24, 0 40 160 16"
    )]
    [InlineData(
        "<div style='width:400px'><div style='width:min-content'><i style='float:left;width:100px;height:40px'></i><i style='float:right;width:60px;height:24px'></i>aaa bb</div></div>",
        "0 0 800 80, 0 0 400 80, 0 0 100 80, 0 0 100 40, 40 40 60 24"
    )]
    public void Floats_count_in_a_width_that_fits_the_content(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><b style='position:absolute'>a</b></div>",
        "0 0 800 0, 0 0 400 0, 0 0 100 40, 100 0 16.02 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px'></i><ul style='margin:0;padding-left:40px'><li>aa</li></ul></div>",
        "0 0 800 16, 0 0 400 16, 0 0 100 40, 0 0 400 16, 40 0 360 16"
    )]
    [InlineData(
        "<div style='width:400px'><i style='float:left;width:100px;height:40px;position:relative;left:10px;top:5px'></i><b>aa</b></div>",
        "0 0 800 16, 0 0 400 16, 10 5 100 40, 100 0 32.02 16"
    )]
    public void What_is_positioned_from_a_line_starts_beside_the_floats(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='width:400px'><table align=left width=40 height=30 cellpadding=0></table><table align=right width=30 height=20></table>a</div>",
        "0 0 800 16, 0 0 400 16, 0 0 40 30, 370 0 30 20"
    )]
    public void Presentational_attributes_float(string html, string expected) => FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData(
        "<div style='display:table-cell'><i style='float:left'>x</i></div><div style='display:table-cell;height:48px'>x</div>",
        "0 0 800 48, 0 0 16.02 48, 0 0 16.02 16, 16.02 0 16.02 48"
    )]
    [InlineData(
        "<div style='display:table-cell'>x</div><div style='display:table-cell'><i style='float:right'>x</i></div>",
        "0 0 800 19, 0 0 16.02 19, 16.02 0 16.02 19, 16.02 0 16.02 16"
    )]
    [InlineData(
        "<table><tr><td style='padding:0;vertical-align:baseline'><i style='float:left;height:60px'>x</i><td style='padding:11px;vertical-align:baseline'>x</table>",
        "0 0 800 78, 0 0 60.03 78, 2 2 56.03 74, 2 2 56.03 74, 2 2 16.02 74, 2 2 16.02 60, 20.02 2 38.02 74"
    )]
    public void The_bottom_of_its_floats_is_the_baseline_of_a_cell_without_lines(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    [Theory]
    [InlineData("<i id=x style='float:left'>", "left none block")]
    [InlineData("<i id=x style='float:right;position:absolute'>", "none none block")]
    [InlineData("<i id=x style='float:left;position:fixed'>", "none none block")]
    [InlineData("<i id=x style='float:inline-start;display:inline-flex'>", "inline-start none flex")]
    [InlineData("<div style='display:flex'><i id=x style='float:left'></div>", "left none block")]
    [InlineData("<i id=x style='float:left;display:table-cell'>", "left none block")]
    [InlineData("<i id=x style='float:left;display:contents'>", "left none contents")]
    [InlineData("<img id=x align=left>", "left none block")]
    [InlineData("<iframe id=x align=left></iframe>", "left none block")]
    [InlineData("<img id=x align=RIGHT>", "right none block")]
    [InlineData("<img id=x align=middle>", "none none inline")]
    [InlineData("<table id=x align=left>", "left none table")]
    [InlineData("<table id=x align=center>", "none none table")]
    [InlineData("<br id=x clear=all>", "none both inline")]
    [InlineData("<br id=x clear=left>", "none left inline")]
    [InlineData("<i id=x style='clear:inline-end'>", "none inline-end inline")]
    [InlineData("<div id=x align=left>", "none none block")]
    public void A_float_is_a_block_unless_it_is_out_of_the_flow(string html, string expected)
    {
        HtmlDocument document = HtmlDocument.Parse("<!doctype html><body>" + html);
        using var engine = new StyleEngine(document);
        ComputedStyle style = engine.GetComputedStyle(document.GetElementById("x")!);
        string[] values = [.. new[] { "float", "clear", "display" }.Select(style.GetPropertyValue)];
        Assert.Equal(expected, string.Join(" ", values));
    }

    [Fact]
    public void A_scroller_reaches_the_margins_and_the_padding_beyond_a_float()
    {
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            """
            <!doctype html><div id=x style='overflow:auto;width:100px;height:50px;padding:10px'><i
            style='float:left;width:150px;height:90px;margin:5px'></i>a</div>
            """
        );
        LayoutBox box = layout.ScrollerOf(document.GetElementById("x")!)!;
        Assert.Equal((180, 136), (box.ScrollWidth, box.ScrollHeight));
    }

    [Theory]
    [InlineData(10, 10, "f")]
    [InlineData(80, 10, "text")]
    [InlineData(120, 10, "text")]
    [InlineData(80, 30, "rel")]
    [InlineData(120, 25, "low")]
    [InlineData(300, 10, "block")]
    public void A_float_lies_between_the_blocks_and_the_text(float x, float y, string expected)
    {
        (_, DisplayList list) = Paint.Load(
            """
            <!doctype html><body style='margin:0'><div style='width:400px'>
            <i id=f style='float:left;width:100px;height:40px;margin-right:-30px;background:red'></i>
            <div id=block style='height:20px;background:blue'><b id=text style='background:lime'>aaaa</b></div>
            <div id=low style='height:20px;background:gray'></div>
            <p id=rel style='position:relative;margin:0;height:10px;top:-10px;background:black'></p></div>
            """
        );
        Assert.Equal(expected, list.HitTest(x, y)?.Id);
        Assert.Equal(
            ["block", "low", "f", "text", "rel"],
            list.Items.OfType<FillItem>().Select(Paint.Id).Where(id => id is not null)
        );
    }

    [Fact]
    public void A_float_paints_all_that_is_in_it_at_once()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <!doctype html><body><div id=a style='float:left;background:red'><b id=b style='background:red'>a</b>
            <div id=c style='float:left;background:red'>a</div></div>
            <div id=d style='float:left;background:red'><p id=e style='background:red'>a</p></div>
            <span><i id=f style='float:left;background:red'>a</i></span>
            """
        );
        Paint.AssertBalanced(list);
        Assert.Equal(["a", "c", "b", "d", "e", "f"], list.Items.OfType<FillItem>().Select(Paint.Id).Where(id => id is not null));
    }

    // Each box is tried beside the floats, found too high there and moved below them; a try laid out anew at every level
    // would take 2^100 layouts.
    [Fact]
    public void Boxes_tried_beside_floats_in_one_another_stay_within_the_layout_budget()
    {
        const string Level =
            "<div><i style='float:left;width:10px;height:10px'></i><i style='float:left;width:100%;height:10px'></i>"
            + "<div style='display:flow-root;margin-top:3px;min-width:100px'>x<br>y";
        string html = "<div style='display:flow-root'>" + string.Concat(Enumerable.Repeat(Level, 100));
        DocumentLayout layout = WebUnitLayout.LoadDocument(HtmlDocument.Parse(html), maxBoxLayouts: 2_000);
        Assert.Equal(LayoutIssueKind.LayoutBudget, Assert.Single(layout.Issues).Kind);
    }
}
