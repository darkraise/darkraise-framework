namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class TableCellTests
{
    [Theory]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><div style=\"height:50%\">x</div></table>",
        "8 8 784 66, 8 8 22.02 66, 10 10 18.02 62, 10 10 18.02 62, 10 10 18.02 62, 11 26 16.02 30"
    )]
    [InlineData(
        "<!doctype html><table><tr style=\"height:60px\"><td><div style=\"height:50%\">x</div></table>",
        "8 8 784 64, 8 8 22.02 64, 10 10 18.02 60, 10 10 18.02 60, 10 10 18.02 60, 11 32 16.02 16"
    )]
    [InlineData(
        "<!doctype html><table style=\"height:60px\"><tr><td><div style=\"height:50%\">x</div></table>",
        "8 8 784 60, 8 8 22.02 60, 10 10 18.02 56, 10 10 18.02 56, 10 10 18.02 56, 11 24.5 16.02 27"
    )]
    [InlineData(
        "<!doctype html><table><tr><td><div style=\"height:50%\">x</div><td><p style=\"height:60px\"></table>",
        "8 8 784 98, 8 8 26.02 98, 10 10 22.02 94, 10 10 22.02 94, 10 10 18.02 94, 11 49 16.02 16, 30.02 10 2 94, 31.02 27 0 60"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><div style=\"height:100%\">x</div>y</table>",
        "8 8 784 66, 8 8 22.02 66, 10 10 18.02 62, 10 10 18.02 62, 10 10 18.02 62, 11 11 16.02 60"
    )]
    [InlineData(
        "<!doctype html><table style=\"height:100px\"><tr><td style=\"height:50%\"><div style=\"height:50%\">x</div><tr><td>b</table>",
        "8 8 784 100, 8 8 22.02 100, 10 10 18.02 96, 10 10 18.02 48, 10 10 18.02 48, 11 22.5 16.02 23, 10 60 18.02 46, 10 60 18.02 46"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><div style=\"min-height:50%\">x</div></table>",
        "8 8 784 66, 8 8 22.02 66, 10 10 18.02 62, 10 10 18.02 62, 10 10 18.02 62, 11 26 16.02 30"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><div style=\"height:100%;overflow:auto\"><p style=\"height:90px;width:9px\"></p></div></table>",
        "8 8 784 66, 8 8 15 66, 10 10 11 62, 10 10 11 62, 10 10 11 62, 11 11 9 60, 11 27 9 90"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><div><div style=\"height:50%\">x</div></div></table>",
        "8 8 784 66, 8 8 22.02 66, 10 10 18.02 62, 10 10 18.02 62, 10 10 18.02 62, 11 33 16.02 16, 11 33 16.02 16"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px;padding:5px\"><div style=\"height:50%\">x</div></table>",
        "8 8 784 74, 8 8 30.02 74, 10 10 26.02 70, 10 10 26.02 70, 10 10 26.02 70, 15 30 16.02 30"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><img style=\"height:50%;width:9px\"></table>",
        "8 8 784 66, 8 8 15 66, 10 10 11 62, 10 10 11 62, 10 10 11 62, 11 24.5 9 30"
    )]
    [InlineData(
        "<!doctype html><table><tr><td rowspan=2><div style=\"height:50%\">x</div><td style=\"height:30px\"><tr><td style=\"height:30px\"></table>",
        "8 8 784 70, 8 8 26.02 70, 10 10 22.02 66, 10 10 22.02 32, 10 10 18.02 66, 11 35 16.02 16, 30.02 10 2 32, 10 44 22.02 32, 30.02 44 2 32"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><div style=\"height:50%;overflow:hidden\"><p style=\"height:90px;width:9px;margin:0\"></p></div></table>",
        "8 8 784 96, 8 8 15 96, 10 10 11 92, 10 10 11 92, 10 10 11 92, 11 33.5 9 45, 11 33.5 9 90"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><div style=\"height:200%\">x</div></table>",
        "8 8 784 66, 8 8 22.02 66, 10 10 18.02 62, 10 10 18.02 62, 10 10 18.02 62, 11 11 16.02 120"
    )]
    [InlineData(
        "<!doctype html><table><tr><td><div style=\"height:100%;overflow:auto\"><p style=\"height:90px;width:9px\"></p></div></table>",
        "8 8 784 128, 8 8 15 128, 10 10 11 124, 10 10 11 124, 10 10 11 124, 11 11 9 122, 11 27 9 90"
    )]
    [InlineData(
        "<!doctype html><table style=\"height:80px\"><tr><td><div style=\"display:flex;height:100%\"><i style=\"align-self:end\">x</i></div><td><div style=\"height:100%;box-sizing:border-box;border:5px solid\">y</div></table>",
        "8 8 784 80, 8 8 52.03 80, 10 10 48.03 76, 10 10 48.03 76, 10 10 18.02 76, 11 11 16.02 74, 11 69 16.02 16, 30.02 10 28.02 76, 31.02 11 26.02 74"
    )]
    [InlineData(
        "<!doctype html><table><tr><td style=\"height:60px\"><a style=\"display:inline-block;height:100%\">x</a></table>",
        "8 8 784 66, 8 8 22.02 66, 10 10 18.02 62, 10 10 18.02 62, 10 10 18.02 62, 11 11 16.02 60"
    )]
    [InlineData(
        "<!doctype html><div style=\"display:table;height:60px\"><div style=\"display:table-row\"><div style=\"display:table-cell;vertical-align:middle\"><div style=\"height:50%\">x</div></div></div></div>",
        "8 8 784 60, 8 8 16.02 60, 8 8 16.02 60, 8 8 16.02 60, 8 23 16.02 30"
    )]
    public void A_percentage_height_in_a_cell_is_as_in_Chrome(string html, string boxes) =>
        FuzzedLayoutTests.MatchDocument(html, boxes);

    [Theory]
    [InlineData(
        "<div style=\"display:table;height:55px\"><div style=\"height:50%\">x</div></div>",
        "0 0 800 55, 0 0 16.02 55, 0 0 16.02 27.5"
    )]
    [InlineData(
        "<div style=\"display:table;height:55px\"><div style=\"display:table-cell\"><div style=\"height:50%\">x</div></div></div>",
        "0 0 800 55, 0 0 16.02 55, 0 0 16.02 55, 0 0 16.02 27.5"
    )]
    [InlineData(
        "<div style=\"display:table\"><div style=\"display:table-cell;height:55px\"><div style=\"height:50%\">x</div></div></div>",
        "0 0 800 55, 0 0 16.02 55, 0 0 16.02 55, 0 0 16.02 27.5"
    )]
    [InlineData(
        "<div style=\"display:table;height:55px\"><img style=\"height:100%;width:20px\"></div>",
        "0 0 800 55, 0 0 20 55, 0 0 20 55"
    )]
    [InlineData(
        "<div style=\"display:table;width:90px\"><div style=\"display:table-cell\">x</div><div style=\"display:table-cell\"><span style=\"position:absolute\">x</span></div></div>",
        "0 0 800 16, 0 0 90 16, 0 0 90 16, 90 0 0 16, 90 0 16.02 16"
    )]
    [InlineData(
        "<table><tr><td>x<td><span style=\"position:absolute\">x</span><td><div style=\"position:absolute\">x</div><td></table>",
        "0 0 800 22, 0 0 34.02 22, 2 2 30.02 18, 2 2 30.02 18, 2 2 18.02 18, 22.02 2 2 18, 23.02 11 16.02 16, 26.02 2 2 18, 27.02 11 16.02 16, 30.02 2 2 18"
    )]
    [InlineData(
        "<table><tr><td>x<td><span style=\"float:left\">x</span><td><div style=\"height:5px\"></div></table>",
        "0 0 800 22, 0 0 46.03 22, 2 2 42.03 18, 2 2 42.03 18, 2 2 18.02 18, 22.02 2 18.02 18, 23.02 3 16.02 16, 42.03 2 2 18, 43.03 8.5 0 5"
    )]
    [InlineData(
        "<table><tr style=\"vertical-align:baseline\"><td>x<td><div style=\"height:5px\"></div><td><span style=\"float:left;height:5px;width:5px\"></span><td><div style=\"position:absolute\">x</div></table>",
        "0 0 800 22, 0 0 39.02 22, 2 2 35.02 18, 2 2 35.02 18, 2 2 18.02 18, 22.02 2 2 18, 23.02 11 0 5, 26.02 2 7 18, 27.02 11 5 5, 35.02 2 2 18, 36.02 3 16.02 16"
    )]
    [InlineData(
        "<table><tr style=\"vertical-align:baseline\"><td>x<td><div style=\"height:5px\"></div><td><span style=\"position:absolute\">x</span><td style=\"padding-top:20px\"></table>",
        "0 0 800 25, 0 0 34.02 25, 2 2 30.02 21, 2 2 30.02 21, 2 2 18.02 21, 22.02 2 2 21, 23.02 11 0 5, 26.02 2 2 21, 27.02 3 16.02 16, 30.02 2 2 21"
    )]
    [InlineData(
        "<table><tr style=\"vertical-align:baseline\"><td>x<td><div style=\"height:5px\"></div><td> <a></a><span style=\"position:absolute\">x</span></table>",
        "0 0 800 22, 0 0 30.02 22, 2 2 26.02 18, 2 2 26.02 18, 2 2 18.02 18, 22.02 2 2 18, 23.02 11 0 5, 26.02 2 2 18, 27.02 16 0 0, 27.02 16 16.02 16"
    )]
    [InlineData(
        "<table><tr style=\"vertical-align:baseline\"><td>x<td><div><div style=\"height:5px\"></div><span style=\"position:absolute\">x</span></div></table>",
        "0 0 800 22, 0 0 26.02 22, 2 2 22.02 18, 2 2 22.02 18, 2 2 18.02 18, 22.02 2 2 18, 23.02 11 0 5, 23.02 11 0 5, 23.02 16 16.02 16"
    )]
    [InlineData(
        "<table><tr style=\"vertical-align:baseline\"><td>x<td><div><div style=\"height:5px\"></div><div style=\"position:absolute\">x</div></div></table>",
        "0 0 800 22, 0 0 26.02 22, 2 2 22.02 18, 2 2 22.02 18, 2 2 18.02 18, 22.02 2 2 18, 23.02 11 0 5, 23.02 11 0 5, 23.02 16 16.02 16"
    )]
    public void Empty_cells_and_css_tables_are_as_in_Chrome(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<table><tr><td>x<td colspan=2 style=\"width:65px\">x<tr><td>x<td>xxxxxxx xxxx</table>",
        "0 0 800 42, 0 0 218.03 42, 2 2 214.03 38, 2 2 214.03 18, 2 2 18.02 18, 22.02 2 194.02 18, 2 22 214.03 18, 2 22 18.02 18, 22.02 22 194.02 18"
    )]
    [InlineData(
        "<table style=\"width:400px\"><tr><td colspan=2 style=\"width:98px\">x<td>x<tr><td>a<td>b<td>c</table>",
        "0 0 800 42, 0 0 400 42, 2 2 396 38, 2 2 396 18, 2 2 333.13 18, 337.13 2 60.88 18, 2 22 396 18, 2 22 165.56 18, 169.56 22 165.56 18, 337.13 22 60.88 18"
    )]
    [InlineData(
        "<table style=\"width:400px\"><tr><td colspan=2 style=\"width:98px\">x<td>x<tr><td width=30>a<td>bbb<td>c</table>",
        "0 0 800 42, 0 0 400 42, 2 2 396 38, 2 2 396 18, 2 2 316.8 18, 320.8 2 77.2 18, 2 22 396 18, 2 22 32 18, 36 22 282.8 18, 320.8 22 77.2 18"
    )]
    [InlineData(
        "<table style=\"width:400px\"><tr><td colspan=2 style=\"width:98px\">x<td>x<tr><td width=30>a<td width=20>b<td>c</table>",
        "0 0 800 42, 0 0 400 42, 2 2 396 38, 2 2 396 18, 2 2 100 18, 104 2 294 18, 2 22 396 18, 2 22 58.06 18, 62.06 22 39.94 18, 104 22 294 18"
    )]
    [InlineData(
        "<table><tr><td colspan=2 style=\"width:198px\">x<td>x<tr><td>a<td>bbb<td>c</table>",
        "0 0 800 42, 0 0 224.02 42, 2 2 220.02 38, 2 2 220.02 18, 2 2 200 18, 204 2 18.02 18, 2 22 220.02 18, 2 22 52.42 18, 56.42 22 145.58 18, 204 22 18.02 18"
    )]
    [InlineData(
        "<table><tr><td colspan=2 style=\"width:198px\">x<td>x<tr><td width=30>a<td>bbb<td>c</table>",
        "0 0 800 42, 0 0 224.02 42, 2 2 220.02 38, 2 2 220.02 18, 2 2 200 18, 204 2 18.02 18, 2 22 220.02 18, 2 22 32 18, 36 22 166 18, 204 22 18.02 18"
    )]
    [InlineData(
        "<table><tr><td colspan=3 width=300>x<tr><td width=30>a<td width=20>b<td>c c c</table>",
        "0 0 800 42, 0 0 306 42, 2 2 302 38, 2 2 302 18, 2 2 302 18, 2 22 302 18, 2 22 32 18, 36 22 22 18, 60 22 244 18"
    )]
    [InlineData(
        "<table width=500><tr><td colspan=2 width=200>x<td colspan=2 width=100>y<tr><td>a<td>b<td>c<td>d</table>",
        "0 0 800 42, 0 0 500 42, 2 2 496 38, 2 2 496 18, 2 2 328.66 18, 332.66 2 165.34 18, 2 22 496 18, 2 22 163.33 18, 167.33 22 163.33 18, 332.66 22 81.66 18, 416.31 22 81.69 18"
    )]
    [InlineData(
        "<table width=500><tr><td colspan=2>x x x x x x x x x x<td>y<tr><td>a<td>b<td>c</table>",
        "0 0 800 42, 0 0 500 42, 2 2 496 38, 2 2 496 18, 2 2 466.45 18, 470.45 2 27.55 18, 2 22 496 18, 2 22 232.22 18, 236.22 22 232.23 18, 470.45 22 27.55 18"
    )]
    [InlineData(
        "<table><tr><td rowspan=2><div style=\"height:85px\"></div><td style=\"height:26px\">x<tr><td>x</table>",
        "0 0 800 91, 0 0 26.02 91, 2 2 22.02 87, 2 2 22.02 28, 2 2 2 87, 3 3 0 85, 6 2 18.02 28, 2 32 22.02 57, 6 32 18.02 57"
    )]
    [InlineData(
        "<table><tr><td rowspan=2><div style=\"height:85px\"></div><td style=\"height:26px\">x<tr><td height=10>x</table>",
        "0 0 800 91, 0 0 26.02 91, 2 2 22.02 87, 2 2 22.02 51.73, 2 2 2 87, 3 3 0 85, 6 2 18.02 51.73, 2 55.73 22.02 33.27, 6 55.73 18.02 33.27"
    )]
    [InlineData(
        "<table><tr><td rowspan=3><div style=\"height:125px\"></div><td>x<tr><td height=30>x<tr><td>x<br>x</table>",
        "0 0 800 131, 0 0 26.02 131, 2 2 22.02 127, 2 2 22.02 31.5, 2 2 2 127, 3 3 0 125, 6 2 18.02 31.5, 2 35.5 22.02 32, 6 35.5 18.02 32, 2 69.5 22.02 59.5, 6 69.5 18.02 59.5, 23.02 83.25 0 16"
    )]
    [InlineData(
        "<table><tr height=30><td rowspan=2><div style=\"height:85px\"></div><td>x<tr><td>x</table>",
        "0 0 800 91, 0 0 26.02 91, 2 2 22.02 87, 2 2 22.02 30, 2 2 2 87, 3 3 0 85, 6 2 18.02 30, 2 34 22.02 55, 6 34 18.02 55"
    )]
    [InlineData(
        "<table><tr><td rowspan=2><div style=\"height:85px\"></div><td>x<tr><td></table>",
        "0 0 800 91, 0 0 26.02 91, 2 2 22.02 87, 2 2 22.02 76.5, 2 2 2 87, 3 3 0 85, 6 2 18.02 76.5, 2 80.5 22.02 8.5, 6 80.5 18.02 8.5"
    )]
    [InlineData(
        "<table><tr><td rowspan=2><div style=\"height:85px\"></div><td>x<tr></table>",
        "0 0 800 91, 0 0 26.02 91, 2 2 22.02 87, 2 2 22.02 85, 2 2 2 87, 3 3 0 85, 6 2 18.02 85, 2 89 22.02 0"
    )]
    [InlineData(
        "<div style=\"display:table-cell;padding:9px\"><div style=\"position:absolute\">y</div></div><div style=\"display:table-cell\">x</div>",
        "0 0 800 22, 0 0 18 22, 9 9 16.02 16, 18 0 16.02 22"
    )]
    [InlineData(
        "<div style=\"display:table-cell;padding:9px\"></div><div style=\"display:table-cell\">x</div>",
        "0 0 800 18, 0 0 18 18, 18 0 16.02 18"
    )]
    [InlineData(
        "<div style=\"display:table-cell;padding:9px\"><i style=\"position:absolute\">y</i></div><div style=\"display:table-cell\">x</div>",
        "0 0 800 22, 0 0 18 22, 9 9 16.02 16, 18 0 16.02 22"
    )]
    public void Spanning_cells_share_their_size_as_in_Chrome(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<!doctype html><table><tr><td style=\"min-height:50px;height:30px\">x<td style=\"max-height:10px;height:40px\">y<tr><td style=\"min-height:60px\">z</table>",
        "8 8 784 66, 8 8 42.03 66, 10 10 38.03 62, 10 10 38.03 42, 10 10 18.02 42, 30.02 10 18.02 42, 10 54 38.03 18, 10 54 18.02 18"
    )]
    public void A_cell_has_no_least_or_most_height(string html, string boxes) => FuzzedLayoutTests.MatchDocument(html, boxes);

    // Each of these cells is laid out a second time at its height, and with it all that it holds.
    [Fact]
    public void Cells_that_are_filled_inside_each_other_take_no_time_without_end()
    {
        long few = Steps(10);

        Assert.InRange(Steps(40), few, few * 20);

        static long Steps(int depth)
        {
            string open = string.Concat(Enumerable.Repeat("<table><tr><td style='height:9px'><div style='height:100%'>x", depth));
            var meter = new LayoutBudgetTests.Meter { Most = 100_000_000 };
            LayoutBudgetTests.Lay(open, meter);
            return meter.Steps;
        }
    }

    // Limits by content count percentages, unless the width is max-content itself.
    [Theory]
    [InlineData(
        "<!doctype html><table style=\"min-width:max-content\"><tr><td style=\"width:120%\">x<td>x</table>",
        "8 8 784 22, 8 8 1000006 22, 10 10 1000002 18, 10 10 1000002 18, 10 10 999982 18, 999994 10 18 18"
    )]
    [InlineData(
        "<!doctype html><table style=\"width:max-content;min-width:max-content\"><tr><td style=\"width:120%\">x<td>x</table>",
        "8 8 784 22, 8 8 42.03 22, 10 10 38.03 18, 10 10 38.03 18, 10 10 18.02 18, 30.02 10 18.02 18"
    )]
    [InlineData(
        "<!doctype html><table style=\"width:max-content;min-width:max-content\"><tr><td style=\"width:50%\">x<td>x</table>",
        "8 8 784 22, 8 8 42.03 22, 10 10 38.03 18, 10 10 38.03 18, 10 10 18.02 18, 30.02 10 18.02 18"
    )]
    [InlineData(
        "<!doctype html><table style=\"min-width:max-content;width:10px\"><tr><td style=\"width:20%;padding:8px\"><td style=\"padding:8px\"></table>",
        "8 8 784 20, 8 8 86 20, 10 10 82 16, 10 10 82 16, 10 10 16 16, 28 10 64 16"
    )]
    [InlineData(
        "<!doctype html><table style=\"min-width:fit-content;width:10px\"><tr><td style=\"width:20%;padding:8px\"><td style=\"padding:8px\"></table>",
        "8 8 784 20, 8 8 86 20, 10 10 82 16, 10 10 82 16, 10 10 16 16, 28 10 64 16"
    )]
    [InlineData(
        "<!doctype html><table style=\"width:200px;max-width:max-content\"><tr><td style=\"width:20%;padding:8px\"><td style=\"padding:8px\"></table>",
        "8 8 784 20, 8 8 86 20, 10 10 82 16, 10 10 82 16, 10 10 16 16, 28 10 64 16"
    )]
    public void Limits_of_a_table_by_its_content_count_percentages(string html, string boxes) =>
        FuzzedLayoutTests.MatchDocument(html, boxes);

    // A column is as high as the rows, and as wide as its cells; one that joined another has no width.
    [Theory]
    [InlineData(
        "<style>table{border-spacing:3px 5px} td{padding:4px;width:30px}</style><table><colgroup><col><col></colgroup><col><tr><td>ab<td>c<td>d<tr><td>ab<td>c<td>d</table>",
        "0 0 800 63, 0 0 0 0, 0 0 128.02 63, 3 5 81.02 53, 3 5 40.02 53, 46.02 5 38 53, 87.02 5 38 53, 87.02 5 38 53, 3 5 122.02 53, 3 5 122.02 24, 3 5 40.02 24, 46.02 5 38 24, 87.02 5 38 24, 3 34 122.02 24, 3 34 40.02 24, 46.02 34 38 24, 87.02 34 38 24"
    )]
    [InlineData(
        "<style>td{padding:4px;width:30px}</style><table><colgroup span=1><colgroup span=3><colgroup span=3><tr><td>ab<td>c<td>d<td>a<td>b<tr><td>ab<td colspan=2>c</table>",
        "0 0 800 54, 0 0 0 0, 0 0 204.02 54, 2 2 40.02 50, 44.02 2 118 50, 164.02 2 38 50, 2 2 200.02 50, 2 2 200.02 24, 2 2 40.02 24, 44.02 2 38 24, 84.02 2 38 24, 124.02 2 38 24, 164.02 2 38 24, 2 28 200.02 24, 2 28 40.02 24, 44.02 28 78 24"
    )]
    [InlineData(
        "<table><col><col><col><col style=\"width:30px\"><tr><td>ab<td>c</table>",
        "0 0 800 22, 0 0 90.03 22, 2 2 86.03 18, 2 2 34.02 18, 38.02 2 18.02 18, 56.03 2 0 0, 58.03 2 30 18, 2 2 86.03 18, 2 2 86.03 18, 2 2 34.02 18, 38.02 2 18.02 18"
    )]
    [InlineData(
        "<table style=\"border-collapse:collapse\"><col><col><tr><td style=\"border:3px solid\">ab<td style=\"border:1px solid\">c</table>",
        "0 0 800 24, 0 0 59.03 24, 1.5 1.5 57.03 21, 1.5 1.5 37.02 21, 38.52 1.5 20.02 21, 1.5 1.5 57.03 21, 1.5 1.5 57.03 21, 1.5 1.5 37.02 21, 38.52 1.5 20.02 21"
    )]
    [InlineData(
        "<table style=\"table-layout:fixed;width:300px\"><caption>xyz</caption><col><col style=\"width:50px\"><thead><tr><td>ab<td>c<tbody><tbody><tr><td>ab<td>c</table>",
        "0 0 800 58, 0 0 300 58, 0 0 300 16, 2 18 296 38, 2 18 244 38, 248 18 50 38, 2 18 296 18, 2 18 296 18, 2 18 244 18, 248 18 50 18, 2 36 296 0, 2 38 296 18, 2 38 296 18, 2 38 244 18, 248 38 50 18"
    )]
    [InlineData(
        "<div style=\"display:table;border-spacing:4px\"><div style=\"display:table-column-group\"><div style=\"display:table-column;height:50px;border:3px solid\"></div><p>x</div><div style=\"display:table-cell\">ab</div></div>",
        "0 0 800 24, 0 0 40.02 24, 4 4 32.02 16, 4 4 32.02 16, 0 0 0 0, 4 4 32.02 16"
    )]
    [InlineData(
        "<table><col style=\"display:none\"><col><tr><td>ab<td>c</table>",
        "0 0 800 22, 0 0 58.03 22, 2 2 34.02 18, 0 0 0 0, 2 2 34.02 18, 2 2 54.03 18, 2 2 54.03 18, 2 2 34.02 18, 38.02 2 18.02 18"
    )]
    public void Columns_have_boxes(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData("<table style=\"border:1px solid\"><tbody></tbody></table>", "0 0 800 2, 0 0 2 2, 1 1 0 0")]
    [InlineData("<table style=\"height:50px\"><tbody></tbody></table>", "0 0 800 50, 0 0 0 50, 0 0 0 46")]
    [InlineData(
        "<table style=\"height:100px;border-spacing:0 10px\"><tbody></tbody><tr><td>a<tbody></tbody></table>",
        "0 0 800 100, 0 0 18.02 100, 0 0 18.02 0, 0 10 18.02 60, 0 10 18.02 60, 0 10 18.02 60, 0 70 18.02 0"
    )]
    [InlineData(
        "<table style=\"min-height:100px;border-spacing:0 10px\"><tr><td>a<tfoot></tfoot></table>",
        "0 0 800 100, 0 0 18.02 100, 0 10 18.02 70, 0 10 18.02 70, 0 10 18.02 70, 0 80 18.02 0"
    )]
    public void Row_groups_without_rows(string html, string boxes) => FuzzedLayoutTests.MatchesChrome(html, boxes);
}
