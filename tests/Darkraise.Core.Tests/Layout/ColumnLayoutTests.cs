using Darkraise.Layout.Painting;
using Darkraise.Tests.Layout.Painting;

namespace Darkraise.Tests.Layout;

// Boxes of small documents with the box font, as Chrome 150 lays them out.
[Trait("Category", "Webview")]
public sealed class ColumnLayoutTests
{
    [Fact]
    public void A_box_in_two_columns_is_painted_in_two_parts_with_a_rule_between_the_columns()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div style='columns:2;column-gap:20px;column-rule:4px solid red;width:220px'>"
                + "<p id=a style='margin:0;height:100px;background:lime;border:1px solid'></p></div>"
        );

        FillItem[] parts = [.. list.Items.OfType<FillItem>().Where(fill => Paint.Id(fill) == "a")];
        BorderItem rule = Assert.Single(list.Items.OfType<BorderItem>(), border => border.Element is null);

        Assert.Equal([new DisplayRect(0, 0, 100, 102), new DisplayRect(120, -51, 100, 102)], parts.Select(part => part.Bounds));
        Assert.Equal(
            [new DisplayRect(0, 0, 100, 51), new DisplayRect(120, 0, 100, 51)],
            parts.Select(part => Assert.IsType<PushClipItem>(Assert.Single(Paint.Enclosing(list, part))).Bounds)
        );
        Assert.Equal(new DisplayRect(108, 0, 4, 51), rule.Bounds);
        Paint.AssertBalanced(list);
    }

    [Fact]
    public void Columns_in_columns_take_no_time_without_end()
    {
        string open = string.Concat(Enumerable.Repeat("<div style='columns:3 10px'><p>a b c d</p>", 40));

        (_, DisplayList list) = Paint.Load("<body>" + open);

        Assert.NotEmpty(list.Items);
    }

    [Theory]
    [InlineData(
        "<style>li{list-style:none} ul{margin:0;padding:0}</style><ul style=\"columns:3;width:300px\"><li>a<li>b<li>c<li>d<li>e<li>f<li>g</ul>",
        "0 0 800 48, 0 0 0 0, 0 0 300 48, 0 0 89.33 16, 0 16 89.33 16, 0 32 89.33 16, 105.33 0 89.33 16, 105.33 16 89.33 16, 105.33 32 89.33 16, 210.67 0 89.33 16"
    )]
    [InlineData(
        "<div style=\"column-count:2;width:216px\"><p>aaaa bbbb cccc</p><p>dddd eeee ffff gggg hhhh</p><p>iiii</p></div>",
        "0 0 800 112, 0 0 216 112, 0 16 100 48, 0 0 216 112, 116 64 100 16"
    )]
    [InlineData(
        "<div style=\"column-width:200px;column-gap:10px\"><div style=\"height:30px\"></div><div style=\"height:50px\"></div><div style=\"height:20px\"></div><div style=\"height:70px\"></div></div>",
        "0 0 800 56.67, 0 0 800 56.67, 0 0 260 30, 0 0 530 56.67, 270 23.33 260 20, 270 0 530 56.67"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><div style=\"height:30px\"></div><div style=\"break-inside:avoid\"><div style=\"height:20px\"></div><div style=\"height:20px\"></div></div><div style=\"height:10px\"></div></div>",
        "0 0 800 50, 0 0 216 50, 0 0 100 30, 116 0 100 40, 116 0 100 20, 116 20 100 20, 116 40 100 10"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><p>aaaa bbbb cccc</p><h2 style=\"column-span:all\">xx</h2><p>dddd eeee ffff gggg hhhh</p></div>",
        "0 0 800 167.81, 0 0 216 167.81, 0 0 216 48, 0 67.91 216 24, 0 111.81 216 56"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px;height:60px\"><p style=\"margin:0\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll mmmm nnnn</p></div>",
        "0 0 800 60, 0 0 216 60, 0 0 564 60"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px;height:60px;column-fill:auto\"><p style=\"margin:0\">aaaa bbbb cccc</p></div>",
        "0 0 800 60, 0 0 216 60, 0 0 100 48"
    )]
    [InlineData("<div style=\"columns:2;width:216px\">aaaa bbbb cccc dddd eeee ffff gggg</div>", "0 0 800 64, 0 0 216 64")]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><p style=\"margin:0;padding:5px;border:1px solid\">aaaa bbbb cccc dddd eeee ffff gggg</p></div>",
        "0 0 800 70, 0 0 216 70, 0 0 216 70"
    )]
    [InlineData(
        "<div style=\"columns:3 100px;width:250px;padding:10px;border:2px solid\"><p>a</p><p>b</p><p>c</p></div>",
        "0 0 800 80, 0 0 274 80, 12 28 117 16, 145 12 117 16, 145 44 117 16"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><div style=\"height:100px\"></div><div style=\"height:20px\"></div></div>",
        "0 0 800 60, 0 0 216 60, 0 0 216 60, 116 40 100 20"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><ul><li>aaaa<li>bbbb<ul><li>cccc<li>dddd</ul><li>eeee</ul></div>",
        "0 0 800 56, 0 0 216 56, 0 0 216 56, 40 16 60 16, 40 0 176 56, 156 0 60 32, 196 0 20 16, 196 16 20 16, 156 32 60 16"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><p style=\"margin:0\">aaaa bbbb cccc dddd eeee</p><p style=\"margin:0\">aaaa bbbb cccc dddd eeee ffff gggg</p></div>",
        "0 0 800 112, 0 0 216 112, 0 0 100 80, 0 0 216 112"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><div style=\"float:left;width:30px;height:40px\"></div><p>aaaa bbbb cccc dddd</p><div style=\"clear:both;height:10px\"></div></div>",
        "0 0 800 58, 0 0 216 58, 0 0 30 40, 0 0 216 58, 116 48 100 10"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><h3>aaaa</h3><p>bbbb</p><h3 style=\"break-after:avoid\">cccc</h3><p>dddd</p></div>",
        "0 0 800 80.44, 0 0 216 80.44, 0 18.72 100 19, 0 56.44 100 16, 116 0 100 19, 116 37.72 100 16"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px;position:relative\"><div style=\"height:30px;position:relative\"><i style=\"position:absolute;top:5px;left:5px;width:3px;height:3px\"></i></div><div style=\"height:30px;position:relative\"><i style=\"position:absolute;top:5px;left:5px;width:3px;height:3px\"></i></div><i style=\"position:absolute;right:0;bottom:0;width:3px;height:3px\"></i></div>",
        "0 0 800 30, 0 0 216 30, 0 0 100 30, 5 5 3 3, 116 0 100 30, 121 5 3 3, 213 27 3 3"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><div style=\"break-after:column;height:10px\"></div><div style=\"height:10px\"></div><div style=\"height:10px\"></div></div>",
        "0 0 800 20, 0 0 216 20, 0 0 100 10, 116 0 100 10, 116 10 100 10"
    )]
    [InlineData(
        "<div style=\"columns:4;width:216px;column-gap:0\"><div style=\"height:10px\"></div></div><div style=\"columns:2\"></div><div style=\"column-count:1;width:100px\"><p>a</p></div><div style=\"column-width:900px\"><p>a</p></div>",
        "0 0 800 98.5, 0 0 216 2.5, 0 0 216 2.5, 0 2.5 800 0, 0 2.5 100 48, 0 18.5 100 16, 0 50.5 800 48, 0 66.5 800 16"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px;max-height:50px\"><p style=\"margin:0\">aaaa bbbb cccc dddd eeee ffff gggg hhhh iiii jjjj kkkk llll</p></div>",
        "0 0 800 50, 0 0 216 50, 0 0 448 50"
    )]
    [InlineData(
        "<div style=\"columns:2;width:216px\"><p>aaaa bbbb cccc</p><p>dddd eeee ffff gggg hhhh</p><p style=\"column-span:all;margin:20px 0\">iiii</p></div><p>x</p>",
        "0 0 800 176, 0 0 216 144, 0 16 100 48, 116 0 100 80, 0 108 216 16, 0 160 800 16"
    )]
    public void Content_flows_from_column_to_column_as_in_Chrome(string html, string boxes) =>
        FuzzedLayoutTests.MatchesChrome(html, boxes);
}
