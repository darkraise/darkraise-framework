namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class CellHeightsTests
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
}
