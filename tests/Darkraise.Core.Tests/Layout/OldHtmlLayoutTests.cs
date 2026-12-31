namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class OldHtmlLayoutTests
{
    [Theory]
    [InlineData(
        "<table border=3 cellpadding=4 bordercolor=red><tr><td>a<td bgcolor=yellow>b</table><table border=5 rules=rows frame=hsides><tr><td>a<tr><td>b</table><hr noshade size=6 width=100 align=left color=red>",
        "0 0 800 89, 0 0 64.03 36, 5 5 54.03 26, 5 5 54.03 26, 5 5 26.02 26, 33.02 5 26.02 26, 0 36 18.02 39, 0 36.5 18.02 38, 0 36.5 18.02 19, 0 36.5 18.02 19, 0 55.5 18.02 19, 0 55.5 18.02 19, 0 83 102 6"
    )]
    [InlineData(
        "<table bgcolor=#ff6600 border=0 cellpadding=0 cellspacing=0 width=85%><tr><td>a<td>b</table>",
        "0 0 800 20, 0 0 680 20, 2 2 676 16, 2 2 676 16, 2 2 337 16, 341 2 337 16"
    )]
    [InlineData(
        "<table border=1 cellpadding=10 cellspacing=5><tr><td>a<td>b<tr><td colspan=2>c</table>",
        "0 0 800 84, 0 0 84.03 84, 3 3 78.03 78, 3 3 78.03 38, 3 3 38.02 38, 43.02 3 38.02 38, 3 43 78.03 38, 3 43 78.03 38"
    )]
    [InlineData(
        "<table border><tr><td>a<td>b</table>",
        "0 0 800 26, 0 0 48.03 26, 3 3 42.03 20, 3 3 42.03 20, 3 3 20.02 20, 25.02 3 20.02 20"
    )]
    [InlineData(
        "<table border=5 cellpadding=0><tr><td>a<td bgcolor=red>b</table>",
        "0 0 800 32, 0 0 52.03 32, 7 7 38.03 18, 7 7 38.03 18, 7 7 18.02 18, 27.02 7 18.02 18"
    )]
    [InlineData(
        "<table width=300><tr><td align=right>a<td align=center>bb<br>b<td align=left>c<tr align=right><td>a<td align=center>b<td>c</table>",
        "0 0 800 58, 0 0 300 58, 2 2 296 54, 2 2 296 34, 2 2 75.09 34, 79.09 2 141.8 34, 166 3 0 16, 222.89 2 75.11 34, 2 38 296 18, 2 38 75.09 18, 79.09 38 141.8 18, 222.89 38 75.11 18"
    )]
    [InlineData(
        "<table height=100><tr><td valign=top>a<td valign=bottom>b<td valign=middle>c<tr valign=bottom><td>a<td valign=top>b<td valign=baseline>c</table>",
        "0 0 800 100, 0 0 62.05 100, 2 2 58.05 96, 2 2 58.05 47, 2 2 18.02 47, 22.02 2 18.02 47, 42.03 2 18.02 47, 2 51 58.05 47, 2 51 18.02 47, 22.02 51 18.02 47, 42.03 51 18.02 47"
    )]
    [InlineData(
        "<div style=\"width:50px\"><table><tr><td nowrap>a b c d<td nowrap width=20>a b c d</table></div>",
        "0 0 800 22, 0 0 50 22, 0 0 234.03 22, 2 2 230.03 18, 2 2 230.03 18, 2 2 114.02 18, 118.02 2 114.02 18"
    )]
    [InlineData(
        "<hr width=100><hr width=50% align=left><hr align=right width=100><hr size=5><hr noshade><hr size=1><hr noshade size=10><hr color=red><hr size=0>",
        "0 8 800 91, 349 8 102 2, 0 18 402 2, 698 28 102 2, 0 38 800 5, 0 51 800 2, 0 61 800 1, 0 70 800 10, 0 88 800 2, 0 98 800 1"
    )]
    [InlineData(
        "<div align=center><div style=\"width:100px\">a</div>x</div><div align=right><div style=\"width:100px\">a</div>x</div><p align=center>x<h1 align=right>x</h1>",
        "0 0 800 149.44, 0 0 800 32, 350 0 100 16, 0 32 800 32, 700 32 100 16, 0 80 800 16, 0 117.44 800 32"
    )]
    [InlineData(
        "<table align=center width=100><tr><td>a</table><center><table width=100><tr><td>a</table></center><table align=right><tr><td>a</table>",
        "0 0 800 44, 350 0 100 22, 352 2 96 18, 352 2 96 18, 352 2 96 18, 0 22 800 22, 350 22 100 22, 352 24 96 18, 352 24 96 18, 352 24 96 18, 777.98 44 22.02 22, 779.98 46 18.02 18, 779.98 46 18.02 18, 779.98 46 18.02 18"
    )]
    [InlineData(
        "<table rules=all border=1><tr><td>a<td>b</table><table rules=rows><tr><td>a<td>b<tr><td>a<td>b</table><table rules=cols><tr><td>a<td>b</table><table rules=none border=3><tr><td>a</table><table rules=groups><tr><td>a<tbody><tr><td>b</table>",
        "0 0 800 136, 0 0 39.03 20, 0.5 0.5 38.03 19, 0.5 0.5 38.03 19, 0.5 0.5 19.02 19, 19.52 0.5 19.02 19, 0 20 36.03 37, 0 20 36.03 37, 0 20 36.03 18.5, 0 20 18.02 18.5, 18.02 20 18.02 18.5, 0 38.5 36.03 18.5, 0 38.5 18.02 18.5, 18.02 38.5 18.02 18.5, 0 57 37.03 18, 0 57 37.03 18, 0 57 37.03 18, 0 57 18.52 18, 18.52 57 18.52 18, 0 75 24.02 24, 1.5 76.5 21.02 21, 1.5 76.5 21.02 21, 1.5 76.5 21.02 21, 0 99 18.02 37, 0 99 18.02 18.5, 0 99 18.02 18.5, 0 99 18.02 18.5, 0 117.5 18.02 18.5, 0 117.5 18.02 18.5, 0 117.5 18.02 18.5"
    )]
    [InlineData(
        "<table frame=box><tr><td>a</table><table frame=void border=4><tr><td>a</table><table frame=hsides><tr><td>a</table><table frame=lhs border=2><tr><td>a</table>",
        "0 0 800 96, 0 0 24.02 24, 3 3 18.02 18, 3 3 18.02 18, 3 3 18.02 18, 0 24 24.02 24, 2 26 20.02 20, 2 26 20.02 20, 2 26 20.02 20, 0 48 22.02 24, 2 51 18.02 18, 2 51 18.02 18, 2 51 18.02 18, 0 72 26.02 24, 4 74 20.02 20, 4 74 20.02 20, 4 74 20.02 20"
    )]
    [InlineData(
        "<ul type=square><li>a</ul><ol type=A><li>a</ol><ol type=i><li type=1>a</ol><ul compact><li>x</ul>",
        "0 16 800 112, 0 16 800 16, 40 16 760 16, 0 48 800 16, 40 48 760 16, 0 80 800 16, 40 80 760 16, 0 112 800 16, 40 112 760 16"
    )]
    [InlineData(
        "<table cellpadding=5%><tr><td>a</table><table cellspacing=-1><tr><td>a</table><table cellpadding=x><tr><td>a</table><table cellpadding=\" 7px\"><tr><td>a</table><table border=x><tr><td>a</table><table border=0x><tr><td>a</table>",
        "0 0 800 154, 0 0 30.02 30, 2 2 26.02 26, 2 2 26.02 26, 2 2 26.02 26, 0 30 22.02 22, 2 32 18.02 18, 2 32 18.02 18, 2 32 18.02 18, 0 52 20.02 20, 2 54 16.02 16, 2 54 16.02 16, 2 54 16.02 16, 0 72 34.02 34, 2 74 30.02 30, 2 74 30.02 30, 2 74 30.02 30, 0 106 26.02 26, 3 109 20.02 20, 3 109 20.02 20, 3 109 20.02 20, 0 132 22.02 22, 2 134 18.02 18, 2 134 18.02 18, 2 134 18.02 18"
    )]
    public void Attributes_of_old_html_lay_out_as_in_Chrome(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);

    [Theory]
    [InlineData(
        "<!doctype html><body marginwidth=20 marginheight=10 topmargin=3 leftmargin=5 text=red link=blue bgcolor=#eee background=x.png><a href=x>x</a><p>x</p></body>",
        "5 3 790 48, 5 3 16.02 16, 5 35 790 16"
    )]
    [InlineData(
        "<!doctype html><body topmargin=3 leftmargin=5 rightmargin=7 bottommargin=9><p>x</p></body>",
        "5 16 790 16, 5 16 790 16"
    )]
    [InlineData("<!doctype html><body bgcolor=yellow marginwidth=0 marginheight=0><p>x</p></body>", "0 16 800 16, 0 16 800 16")]
    public void Attributes_of_the_body_are_its_margins(string html, string boxes) => FuzzedLayoutTests.MatchDocument(html, boxes);

    [Theory]
    [InlineData(
        "<!doctype html><div style=\"float:left;width:9px;height:9px\"></div><div style=\"float:right;width:22px;height:40px\"></div><div align=center><table><tr><td>x</table></div><center><div style=\"width:50px;overflow:hidden\">y</div></center><div align=right><table><tr><td>x</table></div>",
        "8 8 784 60, 8 8 9 9, 770 8 22 40, 8 8 784 22, 382.48 8 22.02 22, 384.48 10 18.02 18, 384.48 10 18.02 18, 384.48 10 18.02 18, 8 30 784 16, 364 30 50 16, 8 46 784 22, 747.98 46 22.02 22, 749.98 48 18.02 18, 749.98 48 18.02 18, 749.98 48 18.02 18"
    )]
    [InlineData(
        "<!doctype html><table border=0 rules=groups><tr><td>a<tr><td>b</table>",
        "8 8 784 36, 8 8 18.02 36, 8 8 18.02 36, 8 8 18.02 18, 8 8 18.02 18, 8 26 18.02 18, 8 26 18.02 18"
    )]
    [InlineData(
        "<!doctype html><font size=6 face=\"'x\">a</font><font size=6 face=\"x /*\">a</font><font size=6 face=\"x(\">a</font>",
        "8 8 784 32, 8 8 32.02 32, 40.02 8 32.02 32, 72.03 8 32.02 32"
    )]
    [InlineData(
        "<!doctype html><svg height=30 width=\"50px /*\"></svg><svg width=20 height=\"'3\"></svg>",
        "8 8 784 153, 8 128 50 30, 58 8 20 150"
    )]
    public void Old_attributes_keep_to_themselves(string html, string boxes) => FuzzedLayoutTests.MatchDocument(html, boxes);
}
