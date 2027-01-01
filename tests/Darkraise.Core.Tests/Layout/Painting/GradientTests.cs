using System.Globalization;
using Darkraise.Layout;
using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class GradientTests
{
    private static readonly DisplayColor Red = new(1, 0, 0, 1);
    private static readonly DisplayColor Blue = new(0, 0, 1, 1);

    private static GradientItem Layer(string background, float width = 100, float height = 100)
    {
        (_, DisplayList list) = Paint.Load(
            $"<body style='margin:0'><div id=g style='width:{width}px;height:{height}px;background:{background}'></div></body>"
        );
        return Paint.Single<GradientItem>(list, "g");
    }

    private static float[] Offsets(DisplayGradient gradient) => [.. gradient.Stops.Select(stop => stop.Offset)];

    [Fact]
    public void A_linear_gradient_runs_its_line_through_the_box()
    {
        DisplayGradient right = Layer("linear-gradient(to right, red, blue)", 200, 50).Gradient;
        Assert.Equal((0f, 25f, 200f, 25f), (right.StartX, right.StartY, right.EndX, right.EndY));
        Assert.Equal(new DisplayColor(0.5f, 0, 0.5f, 1), right.ColorAt(0.5f));

        DisplayGradient down = Layer("linear-gradient(red, blue)", 200, 50).Gradient;
        Assert.Equal((100f, 0f, 100f, 50f), (down.StartX, down.StartY, down.EndX, down.EndY));

        // Towards a corner, the other two corners lie on the 50% line.
        DisplayGradient corner = Layer("linear-gradient(to top right, red, blue)", 200, 100).Gradient;
        Assert.Equal(0.5f, corner.OffsetAt(0, 0), 0.0001f);
        Assert.Equal(0.5f, corner.OffsetAt(200, 100), 0.0001f);
        Assert.Equal(0, corner.OffsetAt(0, 100), 0.0001f);
        Assert.Equal(1, corner.OffsetAt(200, 0), 0.0001f);

        DisplayGradient angled = Layer("linear-gradient(45deg, red, blue)").Gradient;
        Assert.Equal(0, angled.OffsetAt(0, 100), 0.0001f);
        Assert.Equal(1, angled.OffsetAt(100, 0), 0.0001f);
    }

    // The gradients of before the standard name the side that they start at, turn the other way, and join corners.
    [Theory]
    [InlineData("-webkit-linear-gradient(red, blue)", "100 0 100 50")]
    [InlineData("-webkit-linear-gradient(left, red, blue)", "0 25 200 25")]
    [InlineData("-webkit-linear-gradient(top left, red, blue)", "0 0 200 50")]
    [InlineData("-webkit-linear-gradient(90deg, red, blue)", "100 50 100 0")]
    [InlineData("-webkit-linear-gradient(0, red, blue)", "0 25 200 25")]
    [InlineData("-webkit-gradient(linear, left top, left bottom, from(red), to(blue))", "100 0 100 50")]
    [InlineData("-webkit-gradient(linear, 100% 0, 0 0, color-stop(1, blue), color-stop(0, red))", "200 25 0 25")]
    [InlineData("-webkit-gradient(linear, left bottom, right top, from(red), color-stop(50%, blue))", "0 50 200 0")]
    public void A_prefixed_gradient_starts_where_it_says(string image, string line)
    {
        DisplayGradient gradient = Layer(image, 200, 50).Gradient;
        float[] points = [gradient.StartX, gradient.StartY, gradient.EndX, gradient.EndY];
        Assert.Equal(line, string.Join(' ', points.Select(point => Math.Round(point, 3))));
        Assert.Equal(new DisplayColor(1, 0, 0, 1), gradient.ColorAt(0));
        Assert.Equal(new DisplayColor(0, 0, 1, 1), gradient.ColorAt(1));
    }

    [Theory]
    [InlineData("-webkit-radial-gradient(red, blue)", "radial-gradient(red, blue)")]
    [InlineData(
        "-webkit-radial-gradient(10px 20%, circle contain, red, blue)",
        "radial-gradient(circle closest-side at 10px 20%, red, blue)"
    )]
    [InlineData("-webkit-radial-gradient(50% 50%, 10px 20px, red, blue)", "radial-gradient(10px 20px, red, blue)")]
    public void A_prefixed_radial_gradient_is_one_of_today(string image, string today)
    {
        (DisplayGradient one, DisplayGradient other) = (Layer(image, 200, 50).Gradient, Layer(today, 200, 50).Gradient);
        foreach ((float x, float y) in new[] { (0f, 0f), (10f, 10f), (100f, 25f), (90f, 30f) })
            Assert.Equal(other.OffsetAt(x, y), one.OffsetAt(x, y), 0.0001f);
    }

    [Fact]
    public void Stop_positions_are_fixed_up()
    {
        AssertOffsets([0, 0.2f, 0.2f, 1], "linear-gradient(red, blue 20%, green 10%, yellow)");
        AssertOffsets([0.1f, 0.3f, 0.5f, 0.7f], "linear-gradient(red 10%, blue, green, yellow 70%)");
        AssertOffsets([0, 0.5f, 0.5f, 1], "linear-gradient(red, blue 50px 50px, green)");
    }

    private static void AssertOffsets(float[] expected, string background)
    {
        float[] actual = Offsets(Layer(background).Gradient);
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i], 0.0001f);
    }

    [Fact]
    public void A_colour_hint_moves_the_midpoint()
    {
        DisplayGradient gradient = Layer("linear-gradient(to right, red, 25%, blue)").Gradient;
        Assert.Equal(11, gradient.Stops.Count);
        DisplayColor mid = gradient.ColorAt(0.25f);
        Assert.Equal(0.5f, mid.R, 0.08f);
        Assert.Equal(0.5f, mid.B, 0.08f);
    }

    [Fact]
    public void Transparent_stops_interpolate_premultiplied()
    {
        DisplayColor half = Layer("linear-gradient(red, transparent)").Gradient.ColorAt(0.5f);
        Assert.Equal(new DisplayColor(1, 0, 0, 0.5f), half);
    }

    [Fact]
    public void A_repeating_gradient_repeats_between_its_first_and_last_stop()
    {
        DisplayGradient gradient = Layer("repeating-linear-gradient(to right, red 0, blue 10px)").Gradient;
        Assert.Equal(gradient.ColorAt(0.05f), gradient.ColorAt(0.15f));
        Assert.Equal(gradient.ColorAt(0.05f), gradient.ColorAt(-0.05f));
    }

    [Fact]
    public void Radial_gradients_size_their_ending_shape()
    {
        DisplayGradient circle = Layer("radial-gradient(circle closest-side at 30% 50%, red, blue)").Gradient;
        Assert.Equal((30f, 50f, 30f, 30f), (circle.CenterX, circle.CenterY, circle.RadiusX, circle.RadiusY));

        DisplayGradient ellipse = Layer("radial-gradient(red, blue)", 100, 50).Gradient;
        Assert.Equal(50 * MathF.Sqrt(2), ellipse.RadiusX, 0.001f);
        Assert.Equal(25 * MathF.Sqrt(2), ellipse.RadiusY, 0.001f);
        Assert.Equal(1, ellipse.OffsetAt(100, 50), 0.001f);

        DisplayGradient sized = Layer("radial-gradient(20px 50%, red, blue)").Gradient;
        Assert.Equal((20f, 50f), (sized.RadiusX, sized.RadiusY));
        Assert.Equal(Blue, sized.ColorAt(sized.OffsetAt(0, 0)));
    }

    [Fact]
    public void A_conic_gradient_turns_clockwise_from_its_start_angle()
    {
        DisplayGradient conic = Layer("conic-gradient(from 90deg, red, blue 180deg, red)").Gradient;
        Assert.Equal(90, conic.StartAngle);
        Assert.Equal(new float[] { 0, 0.5f, 1 }, Offsets(conic));
        Assert.Equal(0, conic.OffsetAt(60, 50), 0.0001f);
        Assert.Equal(0.25f, conic.OffsetAt(50, 60), 0.0001f);
        Assert.Equal(Blue, conic.ColorAt(conic.OffsetAt(40, 50)));
    }

    // The page's own, a box's, and a box's inside a transform, scrolled by 50 pixels.
    [Fact]
    public void A_fixed_layer_is_placed_in_the_viewport_except_inside_a_transform()
    {
        const string Gradient = "linear-gradient(red, blue) fixed";
        (_, Darkraise.Layout.DocumentLayout layout) = WebUnitLayout.Load(
            $"""
            <body id=page style='margin:0;height:5000px;background:{Gradient}'>
            <div id=box style='width:100px;height:100px;background:{Gradient}'></div>
            <div style='transform:rotate(1deg)'><div id=turned style='width:100px;height:100px;background:{Gradient}'></div></div>
            </body>
            """
        );
        layout.ScrollTo(null, 0, 50);
        DisplayList list = layout.Paint();
        var viewport = new DisplayRect(0, 0, list.Width, list.Height);

        Assert.Equal(viewport, Paint.Single<GradientItem>(list, "page").Tile);
        GradientItem box = Paint.Single<GradientItem>(list, "box");
        Assert.Equal((viewport, new DisplayRect(0, -50, 100, 100)), (box.Tile, box.Bounds));
        Assert.Equal(new DisplayRect(0, 50, 100, 100), Paint.Single<GradientItem>(list, "turned").Tile);
    }

    // What is thinner than a device pixel shows as one in Chrome, unless it is hardly there.
    [Theory]
    [InlineData(0.3f, 1)]
    [InlineData(0.05f, 0)]
    public void A_hairline_has_a_gradient_one_device_pixel_high(float height, int count)
    {
        (_, DisplayList list) = Paint.Load(
            string.Create(
                CultureInfo.InvariantCulture,
                $"<body style='margin:0'><div id=g style='width:100px;height:{height}px;background:linear-gradient(red,blue)'></div>"
            )
        );
        GradientItem[] layers = [.. list.Items.OfType<GradientItem>().Where(item => item.Tile.Height > 0)];
        Assert.Equal(count, layers.Length);
        Assert.All(layers, layer => Assert.Equal(new DisplayRect(0, 0, 100, 1), layer.Tile));
    }

    [Fact]
    public void Gradient_layers_take_size_position_and_repeat()
    {
        GradientItem tiled = Layer("linear-gradient(red, blue) 10px 5px / 20px 10px repeat-x");
        Assert.Equal(new DisplayRect(10, 5, 20, 10), tiled.Tile);
        Assert.True(tiled.RepeatX);
        Assert.False(tiled.RepeatY);
        Assert.Equal((20f, 10f), (tiled.Gradient.Width, tiled.Gradient.Height));

        GradientItem spaced = Layer("linear-gradient(red, blue) 0 0 / 30px 30px space");
        Assert.Equal(5, spaced.SpacingX, 0.001f);
        Assert.Equal(new DisplayRect(0, 0, 30, 30), spaced.Tile);

        // 2.5 images become three, and a third of the area is cut to 1/64 px, both as in Chrome.
        GradientItem round = Layer("linear-gradient(red, blue) 0 0 / 30px 40px round");
        Assert.Equal((33.328125f, 33.328125f), (round.Tile.Width, round.Tile.Height));
    }

    // The first image's start and height in device pixels, for a box 33 px high at 3 px from the top. All but the last row are
    // where Chrome 150 draws them. It places the last one from the area's exact height, half a pixel lower, and cuts it off.
    [Theory]
    [InlineData(1.5, "", 5, 49)]
    [InlineData(1.5, "0 0 / 100% 50%", 5, 24.5f)]
    [InlineData(1.5, "0 5px / 100% 15px", 12.5f, 22.5f)]
    [InlineData(1.25, "0 0 / 100% 15px", 4, 18.75f)]
    [InlineData(1.25, "0 0 / 100% 50%", 4, 20.5f)]
    [InlineData(1.1, "0 0 / 100% 7px", 3, 7.6875f)]
    [InlineData(1.5, "bottom / 100% 10px", 39, 15)]
    public void Images_are_measured_on_the_device_pixels_their_box_covers(
        double devicePixelRatio,
        string place,
        float start,
        float height
    )
    {
        (_, DisplayList list) = Paint.Load(
            "<body style='margin:0;padding-top:3px'>"
                + $"<div id=g style='height:33px;background:linear-gradient(red, blue) {place}'></div>",
            devicePixelRatio: devicePixelRatio
        );

        DisplayRect image = Paint.Single<GradientItem>(list, "g").Tile;
        Assert.Equal(start, image.Y * (float)devicePixelRatio, 0.001f);
        Assert.Equal(height, image.Height * (float)devicePixelRatio, 0.001f);
    }

    [Fact]
    public void Layers_paint_bottom_first_over_the_colour()
    {
        (_, DisplayList list) = Paint.Load(
            "<div id=g style='height:10px;background:linear-gradient(red, red), radial-gradient(blue, blue) green'></div>"
        );
        DisplayItem[] items = [.. list.Items.Where(item => Paint.Id(item) == "g")];
        Assert.IsType<FillItem>(items[0]);
        Assert.Equal(GradientKind.Radial, Assert.IsType<GradientItem>(items[1]).Gradient.Kind);
        Assert.Equal(GradientKind.Linear, Assert.IsType<GradientItem>(items[2]).Gradient.Kind);
    }

    [Fact]
    public void The_strip_samples_pixel_centres_along_the_line()
    {
        DisplayGradient gradient = Layer("linear-gradient(to right, red, blue)").Gradient;
        GradientRaster strip = GradientRasterizer.RasterizeStrip(gradient, 4);
        Assert.Equal((4, 1), (strip.Width, strip.Height));
        // BGRA: the first pixel is at 1/8 of the way, mostly red.
        Assert.Equal(new byte[] { 32, 0, 223, 255 }, strip.Pixels[..4]);
        Assert.Equal(new byte[] { 223, 0, 32, 255 }, strip.Pixels[12..16]);
        Assert.Throws<ArgumentException>(() =>
            GradientRasterizer.RasterizeStrip(Layer("radial-gradient(red, blue)").Gradient, 4)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => GradientRasterizer.RasterizeStrip(gradient, 0));
    }

    [Fact]
    public void A_raster_above_the_pixel_limit_is_made_smaller_at_the_same_ratio()
    {
        DisplayGradient gradient = Layer("radial-gradient(red, blue)", 400, 200).Gradient;
        GradientRaster small = GradientRasterizer.Rasterize(gradient, 40, 20);
        Assert.Equal((40, 20, 3200), (small.Width, small.Height, small.Pixels.Length));
        // Premultiplied: the centre is red, the corners blue.
        int centre = (10 * 40 + 20) * 4;
        Assert.True(small.Pixels[centre + 2] > 200 && small.Pixels[centre] < 50);
        Assert.True(small.Pixels[0] > 240 && small.Pixels[2] < 15 && small.Pixels[3] == 255);

        GradientRaster capped = GradientRasterizer.Rasterize(gradient, 4000, 2000);
        Assert.True((long)capped.Width * capped.Height <= GradientRasterizer.MaxPixels);
        Assert.Equal(2, capped.Width / (double)capped.Height, 0.01);
        Assert.Equal(capped.Width * capped.Height * 4, capped.Pixels.Length);
    }

    // The raster asks for a colour per pixel, so a search of every stop would take minutes here.
    [Fact]
    public void A_gradient_of_many_stops_rasterizes()
    {
        const int Count = 100_001;
        var stops = new GradientStop[Count];
        for (int i = 0; i < Count; i++)
            stops[i] = new GradientStop(i / (Count - 1f), i % 2 == 0 ? Red : Blue);
        var gradient = new DisplayGradient(GradientKind.Conic, false, stops, 512, 512) { CenterX = 256, CenterY = 256 };
        Assert.Equal(512 * 512 * 4, GradientRasterizer.Rasterize(gradient, 512, 512).Pixels.Length);
        Assert.Equal(stops[70_001].Color, gradient.ColorAt(stops[70_001].Offset));

        var flat = new DisplayGradient(GradientKind.Conic, true, [.. stops.Select(s => s with { Offset = 0 })], 512, 512);
        GradientRaster average = GradientRasterizer.Rasterize(flat, 512, 512);
        Assert.Equal(new byte[] { 127, 0, 128, 255 }, average.Pixels[..4]);
    }

    [Fact]
    public void Stops_past_the_limit_are_left_out_and_reported()
    {
        string stops = string.Join(',', Enumerable.Range(0, LayoutLimits.MaxGradientStops + 1).Select(i => $"red {i}px"));
        (_, DocumentLayout layout) = WebUnitLayout.Load(
            $"<div id=g style='height:9px;background:linear-gradient({stops})'></div>"
        );
        Assert.Equal(LayoutLimits.MaxGradientStops, Paint.Single<GradientItem>(layout.Paint(), "g").Gradient.Stops.Count);
        Assert.Equal(LayoutIssueKind.GradientStops, Assert.Single(layout.Issues).Kind);
    }
}
