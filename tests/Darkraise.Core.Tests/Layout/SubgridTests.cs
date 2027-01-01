using System.Text;
using Darkraise.Layout;
using Darkraise.Layout.Painting;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout;

// Subgrids (CSS Grid 2 section 9). The expected numbers are Chrome's: the border boxes of the body and all in it, in document
// order, in an 800 by 600 viewport.
[Trait("Category", "Webview")]
public sealed class SubgridTests
{
    [Theory]
    [InlineData(
        "<div style='display:grid;grid-template-columns:50px 1fr auto;width:400px;gap:10px'><div style='display:grid;grid-column:span 3;grid-template-columns:subgrid;padding:0 5px;border:1px solid;margin:0 3px'><p>aa</p><p>bb</p><p>cccc</p></div><b>x</b><b>y</b><b>zzzzzz</b></div>",
        "0 0 800 76, 0 0 400 76, 3 0 394 50, 9 17 41 16, 60 17 233.98 16, 303.98 17 87.02 16, 0 60 50 16, 60 60 233.98 16, 303.98 60 96.02 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto auto;width:400px;gap:10px'><div style='display:grid;grid-column:span 3;grid-template-columns:subgrid;column-gap:30px'><p>aa</p><p>bb</p><p>cccc</p></div><b>x</b><b>yyyy</b><b>z</b></div>",
        "0 0 800 74, 0 0 400 74, 0 0 400 48, 0 16 98.66 16, 128.66 16 110.67 16, 269.33 16 130.67 16, 0 58 108.66 16, 118.66 58 130.67 16, 259.33 58 140.67 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto auto;width:400px;gap:10px'><div style='display:grid;grid-column:span 3;grid-template-columns:subgrid;column-gap:0'><p>aa</p><p>bb</p><p>cccc</p></div><b>x</b><b>yyyy</b><b>z</b></div>",
        "0 0 800 74, 0 0 400 74, 0 0 400 48, 0 16 108.66 16, 108.66 16 150.67 16, 259.33 16 140.67 16, 0 58 103.66 16, 113.66 58 140.67 16, 264.33 58 135.67 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto 1fr;width:400px;gap:0 10px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><b>a</b><i>b</i></div><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><b>aaaaaa</b><i>b</i></div><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><b>aaa</b><i>b</i></div></div>",
        "0 0 800 48, 0 0 400 48, 0 0 400 16, 0 0 96.02 16, 106.02 0 293.98 16, 0 16 400 16, 0 16 96.02 16, 106.02 16 293.98 16, 0 32 400 16, 0 32 96.02 16, 106.02 32 293.98 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:100px 100px;gap:10px'><div style='display:grid;grid-row:span 3;grid-template-rows:subgrid'><p>aa aaaa aaaa aaaa</p><b>x</b><i>y</i></div><div style='display:grid;grid-row:span 3;grid-template-rows:subgrid'><p>aa</p><b>xxx xxxxx xxxxx</b><i>y</i></div></div>",
        "0 0 800 180, 0 0 800 180, 0 0 100 180, 0 16 100 64, 0 106 100 48, 0 164 100 16, 110 0 100 180, 110 16 100 64, 110 106 100 48, 110 164 100 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:100px 100px;gap:10px'><div style='display:grid;grid-row:span 3;grid-template-rows:subgrid;gap:4px;padding:6px;border:1px solid;margin:3px'><p>aa aaaa aaaa aaaa</p><b>x</b><i>y</i></div><div style='display:grid;grid-row:span 3;grid-template-rows:subgrid'><p>aa</p><b>xxx xxxxx xxxxx</b><i>y</i></div></div>",
        "0 0 800 194, 0 0 800 194, 3 3 94 188, 10 26 80 64, 10 110 80 54, 10 168 80 16, 110 0 100 194, 110 16 100 71, 110 113 100 48, 110 171 100 23"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto 1fr auto;width:500px'><div style='display:grid;grid-column:span 3;grid-template-columns:subgrid'><div style='display:grid;grid-column:span 3;grid-template-columns:subgrid;padding:0 7px'><b>aaa</b><b>b</b><b>cccc</b></div></div></div>",
        "0 0 800 16, 0 0 500 16, 0 0 500 16, 0 0 500 16, 7 0 48.02 16, 55.02 0 373.97 16, 428.98 0 64.02 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:repeat(3,auto);width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><b>a</b><b>b</b><b>c</b><b style='grid-column:3'>d</b><b style='grid-column:span 5'>e</b><b style='grid-column:-1'>f</b></div><i>xxxx</i></div>",
        "0 0 800 64, 0 0 300 64, 0 0 168 64, 0 0 84 16, 84 0 84 16, 0 16 84 16, 84 16 84 16, 0 32 168 16, 84 48 84 16, 168 0 132 64"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:repeat(3,auto);width:300px'><div style='display:grid;grid-column:span 2;grid-template:subgrid/subgrid'><b>a</b><b>b</b><b>c</b></div><i>xxxx</i></div>",
        "0 0 800 16, 0 0 300 16, 0 0 168 16, 0 0 84 16, 84 0 84 16, 0 0 84 16, 168 0 132 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:repeat(3,auto);width:300px;grid-template-rows:20px 30px 40px'><div style='display:grid;grid-area:1/1/span 3/span 2;grid-template:subgrid/subgrid'><b>a</b><b>b</b><b>c</b></div><i>xxxx</i></div>",
        "0 0 800 90, 0 0 300 90, 0 0 168 90, 0 0 84 20, 84 0 84 20, 0 20 84 30, 168 0 132 20"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:[l]50px[m]60px[r]70px[e];width:300px'><div style='display:grid;grid-column:m/e;grid-template-columns:subgrid [q] [w] [z]'><b style='grid-column:r'>a</b><b style='grid-column:w'>b</b><b style='grid-column:q/z'>c</b><b style='grid-column:m'>d</b></div></div>",
        "0 0 800 64, 0 0 300 64, 50 0 130 64, 110 0 70 16, 110 16 70 16, 50 32 130 16, 50 48 60 16"
    )]
    [InlineData(
        "<div style=\"display:grid;grid-template-columns:50px 60px 70px;width:300px;grid-template-areas:'a b b'\"><div style=\"display:grid;grid-area:b;grid-template-columns:subgrid\"><b style=\"grid-column:b-start\">a</b><b style=\"grid-area:b\">b</b></div></div>",
        "0 0 800 32, 0 0 300 32, 50 0 130 32, 50 0 60 16, 50 16 130 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:50px 60px 70px;width:300px'><div style='display:grid;grid-template-columns:subgrid [a] [b] [c]'><b>a</b><b>b</b></div></div>",
        "0 0 800 32, 0 0 300 32, 0 0 50 32, 0 0 50 16, 0 16 50 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:repeat(auto-fit,50px);width:300px'><div style='display:grid;grid-column:span 3;grid-template-columns:subgrid'><b>a</b><b>b</b></div></div>",
        "0 0 800 16, 0 0 300 16, 0 0 150 16, 0 0 50 16, 50 0 50 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;padding:0 30px'></div><b>a</b></div>",
        "0 0 800 16, 0 0 300 16, 0 0 300 0, 0 0 150 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;overflow:hidden'><b>aaaa</b><b>b</b></div></div>",
        "0 0 800 16, 0 0 300 16, 0 0 300 16, 0 0 174 16, 174 0 126 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;contain:layout'><b>aaaa</b><b>b</b></div></div>",
        "0 0 800 32, 0 0 300 32, 0 0 300 32, 0 0 300 16, 0 16 300 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;container-type:inline-size'><b>aaaa</b><b>b</b></div></div>",
        "0 0 800 32, 0 0 300 32, 0 0 300 32, 0 0 300 16, 0 16 300 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;width:50px;justify-self:start'><b>aaaa</b><b>b</b></div></div>",
        "0 0 800 16, 0 0 300 16, 0 0 300 16, 0 0 174 16, 174 0 126 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px;justify-content:space-between'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><b>aaaa</b><b>b</b></div></div>",
        "0 0 800 16, 0 0 300 16, 0 0 300 16, 0 0 64.02 16, 283.98 0 16.02 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;position:absolute'><b>aaaa</b><b>b</b></div></div>",
        "0 0 800 0, 0 0 300 0, 0 0 64.02 32, 0 0 64.02 16, 0 16 64.02 16"
    )]
    [InlineData(
        "<table style='display:grid;grid-template-columns:auto auto auto;width:300px'><thead style='display:grid;grid-column:span 3;grid-template-columns:subgrid'><tr style='display:grid;grid-column:span 3;grid-template-columns:subgrid'><th>a<th>bbbb<th>cc</thead><tbody style='display:grid;grid-column:span 3;grid-template-columns:subgrid'><tr style='display:grid;grid-column:span 3;grid-template-columns:subgrid'><td>aaaaaa<td>b<td>cc</table>",
        "0 0 800 36, 0 0 300 36, 0 0 300 18, 0 0 300 18, 0 0 132 18, 132 0 100 18, 232 0 68 18, 0 18 300 18, 0 18 300 18, 0 18 132 18, 132 18 100 18, 232 18 68 18"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:100px 100px;gap:10px;height:300px'><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid'><p>aa</p><b>x</b></div><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid'><p>aa</p><b>xxx xxxxx xxxxx</b></div></div>",
        "0 0 800 300, 0 0 800 300, 0 0 100 300, 0 16 100 113, 0 155 100 145, 110 0 100 300, 110 16 100 113, 110 155 100 145"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:100px 100px'><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid;height:30px'><p>aa</p><b>x</b></div><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid'><p>aa</p><b>xxx xxxxx xxxxx</b></div></div>",
        "0 0 800 96, 0 0 800 96, 0 0 100 96, 0 16 100 16, 0 48 100 48, 100 0 100 96, 100 16 100 16, 100 48 100 48"
    )]
    [InlineData(
        "<div style='display:inline-grid;grid-template-columns:auto 1fr auto;gap:5px'><div style='display:grid;grid-column:1/-1;grid-template-columns:subgrid'><b>aaaaa</b><b>b</b><b>cc</b></div><b style='grid-column:span 2'>aaaa bbbb</b></div>",
        "0 0 800 37, 0 0 181.03 37, 0 0 181.03 16, 0 0 80.02 16, 85.02 0 59 16, 149.02 0 32.02 16, 0 21 144.02 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='grid-column:span 2;display:block'><div style='display:grid;grid-template-columns:subgrid'><b>aaaa</b><b>b</b></div></div></div>",
        "0 0 800 32, 0 0 300 32, 0 0 300 32, 0 0 300 32, 0 0 300 16, 0 16 300 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:repeat(4,1fr);width:400px;gap:8px'><div style='display:grid;grid-column:2/span 3;grid-template-columns:subgrid'><b style='justify-self:end'>a</b><b style='grid-column:2/4;padding:5px'>bbbbbbbbbbbbbb</b></div></div>",
        "0 0 800 26, 0 0 400 26, 102 0 298 26, 179.98 0 16.02 26, 204 0 196 26"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:repeat(4,1fr);width:400px;gap:8px'><div style='display:grid;grid-column:2/span 3;grid-template-columns:subgrid;grid-auto-flow:column'><b>a</b><b>b</b><b>c</b><b>d</b></div></div>",
        "0 0 800 16, 0 0 400 16, 102 0 298 16, 102 0 94 16, 204 0 94 16, 306 0 94 16, 306 0 94 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-rows:auto auto;width:400px;gap:8px'><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid;grid-auto-flow:column'><b>a</b><p>b</p><b>c</b><b>d</b></div></div>",
        "0 0 800 72, 0 0 400 72, 0 0 400 72, 0 0 200 16, 0 40 200 16, 200 0 200 16, 200 24 200 48"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-rows:auto auto;width:400px'><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid'><b>a</b><p>b</p><b>c</b><b>d</b></div></div>",
        "0 0 800 64, 0 0 400 64, 0 0 400 64, 0 0 400 16, 0 32 400 16, 0 16 400 48, 0 16 400 48"
    )]
    [InlineData(
        "<div style='display:grid;width:400px;grid-template-columns:1fr 1fr'><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid'><p>b</p><div style='display:grid;grid-template-rows:subgrid;grid-template-columns:auto auto;padding:3px'><b>c</b><b>d</b></div></div><b>x</b><b style='height:80px'>y</b></div>",
        "0 0 800 128, 0 0 400 128, 0 0 200 128, 0 16 200 16, 0 48 200 80, 3 51 97 74, 100 51 97 74, 200 0 200 48, 200 48 200 80"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;padding:0 60px'><b style='grid-column:2'>a</b></div><b>a</b></div>",
        "0 0 800 32, 0 0 300 32, 0 0 300 16, 141.98 0 98.02 16, 0 16 141.98 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:max-content max-content;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;padding:0 60px;border:3px solid'></div><b>a</b></div>",
        "0 0 800 22, 0 0 300 22, 0 0 126 6, 0 6 63 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:100px 100px'><div style='display:grid;grid-row:span 2;grid-template-rows:subgrid;padding:20px 0'><b>a</b></div><i>x</i></div>",
        "0 0 800 56, 0 0 800 56, 0 0 100 56, 0 20 100 16, 100 0 100 36"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid;padding:0 60px'></div></div><b>a</b></div>",
        "0 0 800 16, 0 0 300 16, 0 0 300 0, 0 0 300 0, 0 0 150 16"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-columns:fit-content(80px) minmax(0,1fr);width:300px;gap:10%'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><b>aaaa aaaa aaaa</b><i>bbb</i></div></div>",
        "0 0 800 48, 0 0 300 48, 0 0 300 48, 0 0 80 48, 110 0 190 48"
    )]
    [InlineData(
        "<fieldset style='display:grid;grid-template-columns:auto auto;width:300px'><div style='display:grid;grid-column:span 2;grid-template-columns:subgrid'><b>aaaa</b><i>bbb</i></div></fieldset>",
        "0 0 800 35.59, 2 0 328 35.59, 16 7.59 300 16, 16 7.59 158 16, 174 7.59 142 16"
    )]
    [InlineData(
        "<ul style='display:grid;grid-template-columns:auto auto;width:300px'><li style='display:grid;grid-column:span 2;grid-template-columns:subgrid;align-items:center'><img style='width:30px;height:40px'><i>bbb</i></li><li style='display:grid;grid-column:span 2;grid-template-columns:subgrid;height:100px;min-height:80px'><img style='width:50px;height:20px'><i>bbb</i></li></ul>",
        "0 16 800 140, 0 16 340 140, 40 16 300 40, 40 16 30 40, 190.98 28 149.02 16, 40 56 300 100, 40 56 50 20, 190.98 56 149.02 100"
    )]
    [InlineData(
        "<div style='display:grid;grid-template-rows:20px 1fr auto;width:300px;height:300px;gap:5px'><div style='display:grid;grid-row:1/-1;grid-template-rows:subgrid;row-gap:10%'><b>aaaa</b><i>bbb</i><i>c</i></div></div>",
        "0 0 800 300, 0 0 300 300, 0 0 300 300, 0 0 300 7.5, 0 37.5 300 231.5, 0 299 300 1"
    )]
    public void A_subgrid_takes_the_tracks_it_spans(string html, string expected) =>
        FuzzedLayoutTests.MatchesChrome(html, expected);

    // The kinds of nesting that could lay the innermost box out again for each box around it.
    [Theory]
    [InlineData("grid-template:subgrid/subgrid", "grid-template:subgrid/subgrid")]
    [InlineData("grid-template:subgrid/auto auto", "grid-template:auto auto/subgrid")]
    public void Nested_subgrids_are_laid_out_in_few_steps(string even, string odd)
    {
        const int Depth = 200;
        var html = new StringBuilder(
            "<!doctype html><body style='margin:0'><div style='display:grid;grid-template:auto auto/auto auto'>"
        );
        for (int i = 0; i < Depth; i++)
            html.Append("<div style='display:grid;grid-area:1/1/span 2/span 2;padding:1px;")
                .Append(i % 2 == 0 ? even : odd)
                .Append("'>");
        html.Append("<b>x</b>");

        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(html.ToString(), 800, 600);

        Assert.Equal(416, layout.BorderBox(document.Body!)!.Value.Height);
    }

    [Fact]
    public void Names_past_the_last_line_are_left_out()
    {
        string many = string.Concat(Enumerable.Repeat("repeat(10000, [a b] [c])", 20));
        (HtmlDocument document, DocumentLayout layout) = WebUnitLayout.Load(
            "<body style='margin:0'><div style='display:grid;grid-template-columns:50px 60px;width:300px'>"
                + $"<div style='display:grid;grid-column:span 2;grid-template-columns:subgrid {many}'><b id=b style='grid-column:c'>x</b>",
            800,
            600
        );

        Assert.Equal(50, layout.BorderBox(document.GetElementById("b")!)!.Value.X);
    }

    // Each subgrid remembers the tracks and names it was given: past the budget for lines one is a grid of its own.
    [Fact]
    public void Subgrids_past_the_budget_are_given_no_tracks()
    {
        string names = string.Concat(Enumerable.Range(0, 400).Select(i => "n" + i + " "));
        DocumentLayout layout = LayoutBudgetTests.Lay(
            $"<style>div {{ display: grid; grid-template-columns: [{names}] 100px 100px }} p {{ display: grid; margin: 0; height: 1px; grid-column: span 2; grid-template-columns: subgrid }}</style><div>"
                + string.Concat(Enumerable.Repeat("<p><b>a</b><i>b</i></p>", 200))
                + "</div>",
            part: 256
        );
        TextRunItem[] runs = [.. layout.Paint().Items.OfType<TextRunItem>()];
        Assert.Equal(400, runs.Length);
        Assert.Single(runs.Select(run => run.X).Distinct());
    }
}
