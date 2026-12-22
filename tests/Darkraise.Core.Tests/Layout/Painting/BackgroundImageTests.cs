using Darkraise.Layout;
using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

// CSS Backgrounds 3 §3 for url() layers: an image 40 by 20 in a box of 100 by 100 with 10 pixels of padding.
[Trait("Category", "Webview")]
public sealed class BackgroundImageTests
{
    private static DisplayList Load(string style, ImageSize? natural) =>
        Paint
            .Load(
                $"<body style='margin:0'><div id=g style='width:80px;height:80px;padding:10px;background:{style}'></div>",
                background: natural
            )
            .List;

    private static ImageItem Layer(string background) => Paint.Single<ImageItem>(Load(background, new ImageSize(40, 20)), "g");

    [Theory]
    [InlineData("url(a.png)", 0, 0, 40, 20)]
    [InlineData("url(a.png) center", 30, 40, 40, 20)]
    [InlineData("url(a.png) right 5px bottom 10px", 55, 70, 40, 20)]
    [InlineData("url(a.png) 0 0 / 80px", 0, 0, 80, 40)]
    [InlineData("url(a.png) 0 0 / auto 50px", 0, 0, 100, 50)]
    [InlineData("url(a.png) 0 0 / 50% 25%", 0, 0, 50, 25)]
    [InlineData("url(a.png) center / contain", 0, 25, 100, 50)]
    [InlineData("url(a.png) center / cover", -50, 0, 200, 100)]
    [InlineData("url(a.png) 0 0 / contain content-box", 10, 10, 80, 40)]
    public void A_layer_is_sized_from_the_images_natural_size(string background, float x, float y, float width, float height)
    {
        ImageItem item = Layer(background);

        Assert.True(item.IsBackground);
        Assert.Equal("a.png", item.Source);
        Assert.Equal(new DisplayRect(x, y, width, height), item.Destination);
    }

    [Fact]
    public void A_layer_repeats_over_its_clip_area()
    {
        ImageItem both = Layer("url(a.png) padding-box");
        Assert.Equal((true, true), (both.RepeatX, both.RepeatY));
        Assert.Equal(new DisplayRect(0, 0, 100, 100), both.Clip);

        ImageItem content = Layer("url(a.png) no-repeat content-box");
        Assert.Equal((false, false), (content.RepeatX, content.RepeatY));
        Assert.Equal(new DisplayRect(10, 10, 80, 80), content.Clip);

        ImageItem spaced = Layer("url(a.png) space");
        Assert.Equal((20f, 0f), (spaced.SpacingX, spaced.SpacingY));

        // Two and a half images become three (CSS rounds a half up), and the auto height keeps their ratio.
        ImageItem round = Layer("url(a.png) round no-repeat");
        Assert.Equal(100f / 3, round.Destination.Width, 0.001f);
        Assert.Equal(50f / 3, round.Destination.Height, 0.001f);
    }

    [Fact]
    public void An_image_of_unknown_size_paints_only_the_layers_that_are_known()
    {
        DisplayList list = Load("url(a.png), linear-gradient(red, blue)", null);

        Assert.Empty(list.Items.OfType<ImageItem>());
        Paint.Single<GradientItem>(list, "g");
    }

    [Fact]
    public void The_canvas_takes_the_bodys_image_and_its_box_paints_none()
    {
        DisplayList list = Paint
            .Load("<body style='background:url(a.png)'>x</body>", 300, 200, background: new ImageSize(40, 20))
            .List;

        ImageItem item = Assert.Single(list.Items.OfType<ImageItem>());
        Assert.Equal((300f, 200f), (item.Clip.Width, item.Clip.Height));
    }
}
