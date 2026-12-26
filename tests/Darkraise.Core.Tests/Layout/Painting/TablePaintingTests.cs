using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class TablePaintingTests
{
    // Chrome's table layers: every row group, then every row, then the cells, so a later row's background never covers
    // a cell spanning into it.
    [Fact]
    public void Row_backgrounds_paint_before_any_cell()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'><table>
            <tbody id=g style='background:gray'>
            <tr id=r1 style='background:yellow'><td id=a rowspan=2 style='background:green'>a</td><td id=b style='background:blue'>b</td></tr>
            <tr id=r2 style='background:red'><td id=c style='background:black'>c</td></tr>
            </tbody></table>
            """
        );
        Paint.AssertBalanced(list);
        string?[] fills = [.. list.Items.OfType<FillItem>().Select(Paint.Id)];
        Assert.Equal([null, "g", "r1", "r2", "a", "b", "c"], fills);
    }

    // The table's background and border are its grid's: captions sit outside them.
    [Fact]
    public void A_table_paints_its_grid_area_not_its_captions()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'><table id=t style='background:yellow;border:2px solid black;border-spacing:0'>
            <caption style='height:30px'>c</caption><tr><td style='padding:0;height:20px'>x</td></tr></table>
            """
        );
        FillItem fill = Paint.Single<FillItem>(list, "t");
        BorderItem border = Paint.Single<BorderItem>(list, "t");
        Assert.Equal(30, fill.Bounds.Y);
        Assert.Equal(24, fill.Bounds.Height);
        Assert.Equal(fill.Bounds, border.Bounds);
    }

    // In the collapsing model a cell paints each side in the style that won its edge, at half the edge's width.
    [Fact]
    public void A_collapsed_cell_paints_the_winning_edge()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'><table style='border-collapse:collapse;border:4px solid red'>
            <tr><td id=a style='border:1px solid blue'>a</td><td id=b style='border:1px dotted green'>b</td></tr></table>
            """
        );
        BorderItem a = Paint.Single<BorderItem>(list, "a");
        var red = new DisplayColor(1, 0, 0, 1);
        var blue = new DisplayColor(0, 0, 1, 1);
        Assert.Equal(new BorderSide(2, BorderLineStyle.Solid, red), a.Top);
        Assert.Equal(new BorderSide(2, BorderLineStyle.Solid, red), a.Left);
        Assert.Equal(new BorderSide(0.5f, BorderLineStyle.Solid, blue), a.Right);
    }
}
