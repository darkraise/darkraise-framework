using Darkraise.Layout.Painting;
using Darkraise.Win32UI.Controls.Web;
using Darkraise.Win32UI.Graphics;
using static Darkraise.Win32UI.Tests.WebViewPainting;

namespace Darkraise.Win32UI.Tests;

// Filters, masks and blend modes: a layer's items go into a picture, which is drawn with the effects.
public sealed class WebViewLayerPainterTests
{
    private const string Boxes = "<style>div { width: 100px; height: 50px }</style>";

    private static RecordingDrawingContext Paint(string body, bool hasLayers = true, WebPaintOptions? options = null)
    {
        using var page = new Page(Boxes + body);
        var context = new RecordingDrawingContext { HasLayers = hasLayers };
        page.Painter.Paint(context, page.List, page.Web.Images, options ?? new WebPaintOptions());
        AssertDisposed(context);
        return context;
    }

    private static void AssertDisposed(RecordingDrawingContext context)
    {
        foreach (RecordingDrawingContext.RecordedLayer layer in context.Layers)
        {
            Assert.True(layer.IsDisposed);
            if (layer.Drawing is { } inner)
                AssertDisposed(inner);
        }
    }

    private static void NearBounds(DisplayRect expected, RecordingDrawingContext.RecordedLayer layer)
    {
        Near(expected.X, layer.Bounds.X);
        Near(expected.Y, layer.Bounds.Y);
        Near(expected.Width, layer.Bounds.Width);
        Near(expected.Height, layer.Bounds.Height);
    }

    [Fact]
    public void A_filtered_box_is_drawn_through_a_picture_of_itself()
    {
        RecordingDrawingContext context = Paint(
            "<div style='margin: 20px; background: blue; filter: blur(4px); opacity: .5'></div>"
        );

        RecordingDrawingContext.RecordedLayerDraw draw = Assert.Single(context.LayerDraws);
        NearBounds(new DisplayRect(19, 19, 102, 52), draw.Layer);
        Assert.Equal(Blue, Assert.Single(draw.Layer.Drawing!.Rects).Color);
        Assert.DoesNotContain(context.Rects, rect => rect.Color == Blue);
        Assert.Equal((DisplayFilterKind.Blur, 4f), (draw.Paint.Filters[0].Kind, draw.Paint.Filters[0].Deviation));
        Assert.Equal(0.5f, draw.Paint.Opacity);
        Assert.Empty(context.OpacityPushes);
    }

    [Fact]
    public void Without_pictures_a_box_is_drawn_unfiltered_with_its_opacity()
    {
        RecordingDrawingContext context = Paint(
            "<div style='background: blue; filter: blur(4px); opacity: .5; mask: linear-gradient(red, red)'></div>",
            hasLayers: false
        );

        Assert.Contains(context.Rects, rect => rect.Color == Blue);
        Assert.Equal([0.5f], context.OpacityPushes);
    }

    // A blur brings in what lies three deviations outside the page, and no more.
    [Fact]
    public void A_picture_holds_what_reaches_the_page()
    {
        RecordingDrawingContext context = Paint(
            "<div style='width: 9000px; height: 9000px; margin: -500px; background: blue; filter: blur(10px)'></div>"
        );
        NearBounds(new DisplayRect(-30, -30, 460, 360), Assert.Single(context.Layers));

        context = Paint(
            "<div style='position: absolute; left: -290px; background: blue; filter: drop-shadow(200px 0 0 red)'></div>"
        );
        NearBounds(new DisplayRect(-200, 0, 11, 51), Assert.Single(context.Layers));
    }

    [Fact]
    public void A_layer_out_of_sight_is_not_painted()
    {
        RecordingDrawingContext context = Paint(
            "<div style='position: absolute; top: 400px; background: blue; filter: blur(4px)'><p>x</p></div><div style='background: red'></div>"
        );
        Assert.Empty(context.Layers);
        Assert.Contains(context.Rects, rect => rect.Color == Red);
        Assert.DoesNotContain(context.Rects, rect => rect.Color == Blue);
    }

    [Fact]
    public void A_picture_in_a_transform_is_measured_in_it()
    {
        RecordingDrawingContext context = Paint(
            "<div style='transform: scale(2); transform-origin: 0 0; background: blue; width: 300px; filter: invert(1)'></div>"
        );
        RecordingDrawingContext.RecordedLayer layer = Assert.Single(context.Layers);
        // The page ends at 400, which is 200 inside; two pixels more are kept for the turn a transform can make.
        Assert.InRange(layer.Bounds.Width, 201, 203);
        Near(0, layer.Drawing!.Rects.Single().X);
        Near(100, layer.Drawing!.Rects.Single().H);
    }

    [Fact]
    public void A_blend_mode_is_the_pictures()
    {
        RecordingDrawingContext context = Paint(
            "<div style='background: red'></div><div style='margin-top: -50px; background: blue; mix-blend-mode: difference'></div>"
        );
        RecordingDrawingContext.RecordedLayerDraw draw = Assert.Single(context.LayerDraws);
        Assert.Equal(DisplayBlend.Difference, draw.Paint.Blend);
        Assert.True(context.Rects.First(rect => rect.Color == Red).Sequence < draw.Sequence);
    }

    [Fact]
    public void A_stacking_context_keeps_a_blended_box_to_itself()
    {
        RecordingDrawingContext context = Paint(
            "<div style='position: relative; z-index: 1; background: red'><div style='background: blue; mix-blend-mode: multiply'></div></div>"
        );
        RecordingDrawingContext.RecordedLayerDraw outer = Assert.Single(context.LayerDraws);
        Assert.Equal(DisplayBlend.Normal, outer.Paint.Blend);
        Assert.Equal(DisplayBlend.Multiply, Assert.Single(outer.Layer.Drawing!.LayerDraws).Paint.Blend);
    }

    [Fact]
    public void A_mask_keeps_what_it_covers()
    {
        RecordingDrawingContext context = Paint("<div style='background: blue; mask: linear-gradient(red, transparent)'></div>");

        RecordingDrawingContext.RecordedLayerDraw whole = Assert.Single(context.LayerDraws);
        RecordingDrawingContext.RecordedLayerDraw[] steps = [.. whole.Layer.Drawing!.LayerDraws];
        Assert.Equal([LayerComposition.Over, LayerComposition.KeepUnder], steps.Select(step => step.Paint.Composition));
        Assert.Contains(steps[0].Layer.Drawing!.Rects, rect => rect.Color == Blue);
        Assert.Single(steps[1].Layer.Drawing!.Images);
    }

    // The usual way to a border with a gradient: the content box cut out of the whole box.
    [Fact]
    public void A_masks_layers_are_joined_from_the_last_one_up()
    {
        RecordingDrawingContext context = Paint(
            "<div style='padding: 2px; background: blue; mask: linear-gradient(red, red) content-box exclude, linear-gradient(red, red)'></div>"
        );
        RecordingDrawingContext mask = Assert.Single(context.LayerDraws).Layer.Drawing!.LayerDraws[1].Layer.Drawing!;
        RecordingDrawingContext.RecordedLayerDraw upper = Assert.Single(mask.LayerDraws);
        Assert.Equal(LayerComposition.Either, upper.Paint.Composition);
    }

    [Fact]
    public void A_backdrop_is_drawn_through_the_rounded_box_and_under_it()
    {
        RecordingDrawingContext context = Paint(
            "<div style='background: rgb(0 0 255 / .5); border-radius: 8px; backdrop-filter: blur(6px) saturate(2)'></div>"
        );
        RecordingDrawingContext.RecordedLayerDraw draw = Assert.Single(context.LayerDraws);
        Assert.True(draw.Layer.IsCopy);
        Assert.True(draw.Paint.ExtendsEdges);
        Assert.Equal(2, draw.Paint.Filters.Count);
        NearBounds(new DisplayRect(0, 0, 100, 50), draw.Layer);
        Assert.Equal((0f, 0f, 100f, 50f), draw.ActiveClip);
        Assert.True(draw.Sequence < context.Rects.Last().Sequence);
        Assert.Equal(128, context.Rects.Last().Color.A);
    }

    [Fact]
    public void A_translucent_layers_backdrop_is_the_one_outside_it()
    {
        RecordingDrawingContext context = Paint("<div style='background: blue; opacity: .5; backdrop-filter: blur(6px)'></div>");
        RecordingDrawingContext.RecordedLayer copy = Assert.Single(context.Layers, layer => layer.IsCopy);
        RecordingDrawingContext.RecordedLayerDraw whole = Assert.Single(context.LayerDraws);
        Assert.Equal(0.5f, whole.Paint.Opacity);
        Assert.Same(copy, whole.Layer.Drawing!.LayerDraws[0].Layer);
    }

    // Two thousand layers of a whole page would be 14 GB.
    [Fact]
    public void A_frames_pictures_share_a_budget()
    {
        string many = string.Concat(
            Enumerable.Repeat(
                "<div style='position: fixed; inset: 0; width: auto; height: auto; background: blue; filter: invert(1)'></div>",
                2500
            )
        );
        var options = new WebPaintOptions { DeviceScale = 4 };
        RecordingDrawingContext context = Paint(many, options: options);

        Assert.InRange(context.Layers.Count, 100, DisplayListPainter.MostLayerPixels / (1600 * 1200));
        Assert.Equal(2500, context.Layers.Count + context.Rects.Count(rect => rect.Color == Blue));
    }

    // A dot blurred over the whole page costs what the page does, however small its own picture is.
    [Fact]
    public void A_wide_blur_counts_what_it_covers()
    {
        string dots = string.Concat(
            Enumerable.Repeat(
                "<div style='position: absolute; left: 200px; top: 150px; width: 1px; height: 1px; background: blue; filter: blur(300px)'></div>",
                3000
            )
        );
        RecordingDrawingContext context = Paint(dots);
        // The page has 120,000 pixels, and each dot's picture counts for 65,536.
        Assert.InRange(context.Layers.Count, 1400, 1500);
        Assert.Equal(3000 - context.Layers.Count, context.Rects.Count(rect => rect.Color == Blue));
    }

    [Fact]
    public void Nested_pictures_share_one_too()
    {
        const int deep = 200;
        string nested = string.Concat(Enumerable.Repeat("<div style='width: 400px; height: 300px; filter: invert(1)'>", deep));
        RecordingDrawingContext? context = Paint(
            nested + "<div style='width: 400px; height: 300px; background: blue'></div>",
            options: new WebPaintOptions { DeviceScale = 4 }
        );
        int open = 0;
        while (context?.Layers is [var layer])
        {
            open++;
            context = layer.Drawing;
        }
        Assert.InRange(open, 10, DisplayListPainter.MostOpenLayerPixels / (1600 * 1200));
    }

    [Fact]
    public void Text_in_a_layer_is_shaped_and_drawn_there()
    {
        RecordingDrawingContext context = Paint("<div style='filter: blur(1px)'>abc</div>");
        Assert.Empty(context.ShapedDraws);
        Assert.Equal("abc", Assert.Single(Assert.Single(context.Layers).Drawing!.ShapedDraws).Text);
    }

    // What follows runs Direct2D. The expected pixels are Chrome 150's, for a box of rgb(200, 100, 50).
    [Theory]
    [InlineData("filter: brightness(.5)", 100, 50, 25)]
    [InlineData("filter: contrast(2)", 255, 73, 0)]
    [InlineData("filter: grayscale(1)", 118, 118, 118)]
    [InlineData("filter: sepia(1)", 165, 147, 114)]
    [InlineData("filter: hue-rotate(90deg)", 50, 146, 35)]
    [InlineData("filter: invert(1)", 55, 155, 205)]
    [InlineData("filter: opacity(.5)", 228, 178, 152)]
    [InlineData("filter: brightness(2) brightness(.5)", 128, 100, 50)]
    [InlineData("mask: linear-gradient(#000 0 0)", 200, 100, 50)]
    [InlineData("mask: linear-gradient(transparent 0 0)", 255, 255, 255)]
    [InlineData("mask: linear-gradient(#000 0 0) exclude, linear-gradient(#000 0 0)", 255, 255, 255)]
    [InlineData("mask: linear-gradient(#000 0 0) intersect, linear-gradient(#000 0 0)", 200, 100, 50)]
    public void Direct2D_draws_chromes_colours(string style, int red, int green, int blue) =>
        AssertPixel($"<div style='background: rgb(200, 100, 50); {style}'></div>", red, green, blue);

    // A box of rgb(80, 160, 240) over it.
    [Theory]
    [InlineData("multiply", 63, 63, 47)]
    [InlineData("screen", 217, 197, 243)]
    [InlineData("overlay", 179, 125, 94)]
    [InlineData("darken", 80, 100, 50)]
    [InlineData("lighten", 200, 160, 240)]
    [InlineData("color-dodge", 255, 255, 255)]
    [InlineData("color-burn", 80, 8, 37)]
    [InlineData("hard-light", 125, 139, 230)]
    [InlineData("soft-light", 184, 115, 106)]
    [InlineData("difference", 120, 60, 190)]
    [InlineData("exclusion", 154, 134, 196)]
    [InlineData("hue", 64, 139, 214)]
    [InlineData("saturation", 205, 98, 45)]
    [InlineData("color", 60, 140, 220)]
    [InlineData("luminosity", 220, 120, 70)]
    [InlineData("plus-lighter", 255, 255, 255)]
    public void Direct2D_blends_as_chrome_does(string mode, int red, int green, int blue) =>
        AssertPixel(
            "<div style='background: rgb(200, 100, 50)'></div>"
                + $"<div style='margin-top: -50px; background: rgb(80, 160, 240); mix-blend-mode: {mode}'></div>",
            red,
            green,
            blue
        );

    // Chrome's greys at 10 px inside, on and 10 px outside the edge of a black box blurred by 10 px on white.
    [Theory]
    [InlineData("filter: blur(10px); background: #000", 90, 42)]
    [InlineData("filter: blur(10px); background: #000", 100, 133)]
    [InlineData("filter: blur(10px); background: #000", 110, 219)]
    public void Direct2D_blurs_as_chrome_does(string style, int x, int grey)
    {
        D2DOffscreenHarness.Surface surface = Render($"<div style='height: 100px; {style}'></div>");
        Assert.InRange(surface.At(x, 50).R, grey - 4, grey + 4);
    }

    private static void AssertPixel(string body, int red, int green, int blue)
    {
        (byte b, byte g, byte r, _) = Render(body).At(50, 25);
        Assert.InRange(r, red - 2, red + 2);
        Assert.InRange(g, green - 2, green + 2);
        Assert.InRange(b, blue - 2, blue + 2);
    }

    private static D2DOffscreenHarness.Surface Render(string body)
    {
        using var page = new Page(Boxes + body);
        return D2DOffscreenHarness.Render(
            200,
            context =>
            {
                context.FillRectangle(0, 0, 200, 200, Color.White);
                page.Painter.Paint(context, page.List, page.Web.Images, new WebPaintOptions());
            }
        );
    }
}
