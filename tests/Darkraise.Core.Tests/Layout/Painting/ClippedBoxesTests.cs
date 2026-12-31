using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class ClippedBoxesTests
{
    private static readonly DisplayColor Lime = new(0, 1, 0, 1);

    [Fact]
    public void Clip_cuts_an_absolute_box_and_what_is_in_it()
    {
        (_, DisplayList list) = Paint.Load(
            """
            <body style='margin:0'>
            <div style='position:absolute;left:20px;top:0;clip:rect(5px,60px,25px,10px);width:100px;height:100px'>
              <p id=in style='position:absolute;margin:0;width:50px;height:50px;background:red'></p></div>
            <div style='clip:rect(0,0,0,0)'><p id=seen style='height:9px;background:red'></p></div>
            """
        );

        var clip = Assert.IsType<PushClipItem>(Assert.Single(Paint.Enclosing(list, Paint.Single<FillItem>(list, "in"))));

        Assert.Equal(new DisplayRect(30, 5, 50, 20), clip.Bounds);
        Assert.Empty(Paint.Enclosing(list, Paint.Single<FillItem>(list, "seen")));
        Paint.AssertBalanced(list);
    }

    [Fact]
    public void An_automatic_side_of_clip_does_not_cut()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><p id=a style='position:absolute;margin:0;clip:rect(auto,auto,7px,auto);width:50px;height:50px;background:red'></p>"
        );

        var clip = Assert.IsType<PushClipItem>(Assert.Single(Paint.Enclosing(list, Paint.Single<FillItem>(list, "a"))));

        Assert.Equal(7, clip.Bounds.Bottom);
        Assert.True(clip.Bounds is { X: <= 0, Y: <= 0, Right: >= 50 });
    }

    // CSS Fragmentation 3 §5.4.1: the lines of an inline box are cut from one box that holds them side by side.
    [Fact]
    public void A_background_goes_on_over_the_lines_of_an_inline_box()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div style='width:50px'><b id=a style='background:linear-gradient(90deg,red,blue)'>xx xx</b></div>"
        );

        GradientItem[] parts = [.. list.Items.OfType<GradientItem>()];

        Assert.Equal(2, parts.Length);
        Assert.Equal(2 * parts[0].Bounds.Width, parts[0].Tile.Width, 0.1f);
        Assert.Equal(parts[0].Tile.Width, parts[1].Tile.Width);
        Assert.Equal(0, parts[0].Tile.X);
        Assert.Equal(-parts[0].Bounds.Width, parts[1].Tile.X, 0.1f);
    }

    [Fact]
    public void Each_line_of_a_cloned_box_has_its_own_background_and_borders()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><div style='width:60px'><b id=a style='box-decoration-break:clone;border:2px solid;"
                + "background:linear-gradient(90deg,red,blue)'>xx xx</b></div>"
        );

        GradientItem[] parts = [.. list.Items.OfType<GradientItem>()];
        BorderItem[] borders = [.. list.Items.OfType<BorderItem>()];

        Assert.Equal(2, parts.Length);
        Assert.Equal(parts[0].Tile.Width, parts[1].Tile.Width);
        Assert.Equal(parts[0].Tile.X, parts[1].Tile.X);
        Assert.Equal(2, borders.Length);
        Assert.All(borders, border => Assert.True(border.Left.IsVisible && border.Right.IsVisible));
    }

    // CSS Text Decoration 3 §2.1.
    [Fact]
    public void An_underline_does_not_reach_what_floats_or_is_positioned()
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0'><u>aa<i style='float:right'>bb</i><i style='position:absolute;top:50px'>cc</i>"
                + "<i style='position:relative'>dd</i></u>"
        );

        Assert.Equal(2, list.Items.OfType<DecorationItem>().Count());
        Assert.All(list.Items.OfType<DecorationItem>(), line => Assert.True(line.Bounds.Right < 100 && line.Bounds.Y < 20));
    }

    [Fact]
    public void Petite_capitals_are_drawn_as_small_ones()
    {
        (_, DisplayList list) = Paint.Load("<body style='font-variant-caps:petite-caps;color:#0f0'>ab");

        TextRunItem run = Assert.Single(list.Items.OfType<TextRunItem>());

        Assert.Equal("AB", run.Text);
        Assert.Equal(Lime, run.Color);
    }
}
