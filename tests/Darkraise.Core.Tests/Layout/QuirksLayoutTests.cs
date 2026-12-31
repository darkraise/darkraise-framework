namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class QuirksLayoutTests
{
    [Theory]
    [InlineData(
        "<body><center><table><tr><td>a</table></center>",
        "8 8 784 584, 8 8 784 22, 388.98 8 22.02 22, 390.98 10 18.02 18, 390.98 10 18.02 18, 390.98 10 18.02 18"
    )]
    [InlineData(
        "<body style=\"font:italic bold 30px/50px x;white-space:pre;color:red\"><table width=300><tr><td>a  b</table>",
        "8 8 784 584, 8 8 300 22, 10 10 296 18, 10 10 296 18, 10 10 296 18"
    )]
    [InlineData(
        "<body text=green><div style=\"color:red\"><table><tr><td>a</table></div>",
        "8 8 784 584, 8 8 784 22, 8 8 22.02 22, 10 10 18.02 18, 10 10 18.02 18, 10 10 18.02 18"
    )]
    [InlineData("<body><form>a</form><form>b</form>", "8 8 784 576, 8 8 784 16, 8 40 784 16")]
    [InlineData("<body><input size=5><textarea cols=5 rows=2></textarea>", "8 8 784 584, 8 28 75 20, 83 8 88 34")]
    [InlineData(
        "<body><img align=left width=20 height=20 src=x><img align=right width=20 height=20 src=x>x",
        "8 8 784 584, 8 8 20 20, 772 8 20 20"
    )]
    [InlineData(
        "<body><div style=\"width:100;height:20\"></div><div style=\"padding:5 10\">x</div><div style=\"font-size:30\">x</div>",
        "8 8 784 584, 8 8 100 20, 8 28 784 26, 8 54 784 30"
    )]
    [InlineData(
        "<style>.Foo{width:50px} #BAR{height:9px}</style><body><div class=foo>x</div><div id=bar>x</div>",
        "8 8 784 584, 8 8 50 16, 8 24 784 9"
    )]
    [InlineData("<body><div style=\"height:50%;width:10px\"></div>", "8 8 784 584, 8 8 10 292")]
    [InlineData(
        "<body><div><div style=\"height:50%;width:10px\"></div></div><table height=50%><tr><td>x</table>",
        "8 8 784 584, 8 8 784 292, 8 8 10 292, 8 300 22.02 292, 10 302 18.02 288, 10 302 18.02 288, 10 302 18.02 288"
    )]
    [InlineData("<body><p>x</p><p>y</p>", "8 8 784 576, 8 8 784 16, 8 40 784 16")]
    [InlineData(
        "<body><table cellpadding=0 cellspacing=0><tr><td><img width=20 height=20 src=x><tr><td style=\"font-size:30px\"><img width=20 height=10 src=x><tr><td><img width=20 height=10 src=x> x</table>",
        "8 8 784 584, 8 8 52.02 46, 8 8 52.02 46, 8 8 52.02 20, 8 8 52.02 20, 8 8 20 20, 8 28 52.02 10, 8 28 52.02 10, 8 28 20 10, 8 38 52.02 16, 8 38 52.02 16, 8 41 20 10"
    )]
    [InlineData(
        "<body><div style=\"line-height:40px\"><img width=20 height=10 src=x></div><div style=\"line-height:40px\"><span style=\"line-height:10px\">x</span></div><div style=\"line-height:40px\"><b style=\"font-size:10px\">x</b>&nbsp;</div>",
        "8 8 784 584, 8 8 784 10, 8 8 20 10, 8 18 784 10, 8 15 16.02 16, 8 28 784 42, 8 45 10 10"
    )]
    [InlineData(
        "<body><div style=\"width:60px\"><table><tr><td nowrap width=20>a b c d<td nowrap>a b</table></div>",
        "8 8 784 584, 8 8 60 22, 8 8 170.03 22, 10 10 166.03 18, 10 10 166.03 18, 10 10 114.02 18, 126.02 10 50.02 18"
    )]
    [InlineData("<body style=\"margin:0\"><div style=\"height:100px;width:10px\"></div>", "0 0 800 600, 0 0 10 100")]
    [InlineData("<html><body><div style=\"height:10px;position:absolute;bottom:0;width:3px\"></div>", "8 8 784 584, 8 590 3 10")]
    [InlineData(
        "<body><font size=5>a<font size=3>b</font></font><table><tr><td><font size=5>a</table>",
        "8 8 784 584, 8 8 40.02 24, 32 14 16.02 16, 8 32 30 30, 10 34 26 26, 10 34 26 26, 10 34 26 26, 11 35 24 24"
    )]
    [InlineData("<body><div style=\"float:left;width:30px;height:10px\"></div><p>x</p>", "8 8 784 576, 8 8 30 10, 8 8 784 16")]
    [InlineData(
        "<body bgcolor=FFCC00><table bgcolor=ff0000 bordercolor=red border=1><tr><td bgcolor=chucknorris>x</table><font color=abc>x</font>",
        "8 8 784 584, 8 8 26.02 26, 11 11 20.02 20, 11 11 20.02 20, 11 11 20.02 20, 8 34 16.02 16"
    )]
    [InlineData("<body style=\"overflow:hidden\"><p style=\"margin:3px\">x</p><p>y</p>", "8 8 784 576, 11 8 778 16, 8 40 784 16")]
    [InlineData(
        "<body><div style=\"display:flex\"><div style=\"height:50%\">x</div></div><div style=\"float:left;width:10px;height:50%\"></div><span style=\"display:inline-block;height:10%\">x</span><div style=\"position:absolute\"><div style=\"height:50%\">x</div></div><textarea style=\"width:100px;height:50px\"></textarea>",
        "8 8 784 584, 8 8 784 16, 8 8 16.02 16, 8 24 10 292, 18 61 16.02 58.39, 8 119.39 16.02 16, 8 119.39 16.02 16, 34.02 24 100 50"
    )]
    [InlineData(
        "<html style=\"margin:3px;border:2px solid\"><body style=\"margin:10px;padding:4px\"><p style=\"height:10%\">x</p>",
        "15 15 770 570, 19 19 762 56.19"
    )]
    public void Quirks_mode_lays_out_as_Chrome_does(string html, string boxes) => FuzzedLayoutTests.MatchDocument(html, boxes);

    [Theory]
    [InlineData(
        "<!doctype html public \"-//W3C//DTD XHTML 1.0 Transitional//EN\" \"http://www.w3.org/TR/xhtml1/DTD/xhtml1-transitional.dtd\"><body><table cellspacing=0 cellpadding=0><tr><td><img width=20 height=10 src=x></table><p>a</p><table><tr><td><p>x</p></table><div style=\"height:50%\">x</div>",
        "8 8 784 128, 8 8 20 10, 8 8 20 10, 8 8 20 10, 8 8 20 10, 8 8 20 10, 8 34 784 16, 8 66 22.02 54, 10 68 18.02 50, 10 68 18.02 50, 10 68 18.02 50, 11 85 16.02 16, 8 120 784 16"
    )]
    public void Limited_quirks_mode_has_low_lines_of_pictures_alone(string html, string boxes) =>
        FuzzedLayoutTests.MatchDocument(html, boxes);

    [Theory]
    [InlineData(
        "<style>td{padding:5px;border:1px solid}</style><table><tr><td style=\"height:50px\">x<tr><td style=\"min-height:50px;height:30px\">x<tr><td style=\"box-sizing:content-box;height:40px\">x<tr><td height=50>x</table>",
        "8 8 784 584, 8 8 32.02 180, 10 10 28.02 176, 10 10 28.02 50, 10 10 28.02 50, 10 62 28.02 30, 10 62 28.02 30, 10 94 28.02 40, 10 94 28.02 40, 10 136 28.02 50, 10 136 28.02 50"
    )]
    [InlineData(
        "<body><li><img width=5 height=5></li><ul><li><img width=5 height=5></ul><li style=\"list-style-position:outside\"><img width=5 height=5>",
        "8 8 784 584, 8 8 784 16, 29 16 5 5, 8 40 784 16, 48 40 744 16, 48 48 5 5, 8 72 784 16, 8 80 5 5"
    )]
    [InlineData(
        "<!doctype html><li><img width=5 height=5></li><menu><li><img width=5 height=5></menu>",
        "8 8 784 48, 8 8 784 16, 8 16 5 5, 8 40 784 16, 48 40 744 16, 48 48 5 5"
    )]
    public void Cells_and_items_outside_of_lists_in_quirks_mode(string html, string boxes) =>
        FuzzedLayoutTests.MatchDocument(html, boxes);
}
