using Darkraise.Layout.Painting;

namespace Darkraise.Tests.Layout.Painting;

[Trait("Category", "Webview")]
public sealed class ShadowRasterizerTests
{
    private static readonly DisplayRect Box = new(100, 100, 200, 160);

    private static BoxShadowItem Shadow(
        float x = 0,
        float y = 0,
        float blur = 20,
        float spread = 0,
        bool inset = false,
        float radius = 0,
        float alpha = 1,
        bool opaque = false,
        DisplayRect? box = null
    )
    {
        var corner = new CornerRadius(radius, radius);
        return new BoxShadowItem(
            null,
            box ?? Box,
            new BoxRadii(corner, corner, corner, corner),
            x,
            y,
            blur,
            spread,
            new DisplayColor(1, 0.5f, 0, alpha),
            inset
        )
        {
            IsBoxOpaque = opaque,
        };
    }

    // The alpha a shadow leaves on each device pixel of a 400 x 400 page.
    private static float[,] Draw(BoxShadowItem shadow, float scale = 1, bool isWhole = false)
    {
        int side = (int)(400 * scale);
        float[,] page = new float[side, side];
        ShadowRaster raster = ShadowRasterizer.Rasterize(ShadowShape.Of(shadow, shadow.Bounds, scale, isWhole));
        foreach (ShadowPart part in raster.PartsFor(shadow.Bounds))
        {
            Assert.Equal(part.Width * part.Height * 4, part.Pixels.Length);
            int left = (int)MathF.Round(part.Bounds.X * scale);
            int top = (int)MathF.Round(part.Bounds.Y * scale);
            int right = (int)MathF.Round(part.Bounds.Right * scale);
            int bottom = (int)MathF.Round(part.Bounds.Bottom * scale);
            for (int y = Math.Max(0, top); y < Math.Min(side, bottom); y++)
            for (int x = Math.Max(0, left); x < Math.Min(side, right); x++)
            {
                Assert.Equal(0, page[y, x]);
                int column = part.Width == 1 ? 0 : x - left;
                int row = part.Height == 1 ? 0 : y - top;
                int at = 4 * (row * part.Width + column);
                page[y, x] = part.Pixels[at + 3] / 255f;
                Assert.Equal(part.Pixels[at + 3], part.Pixels[at + 2]);
                Assert.Equal(part.Pixels[at + 3] / 2f, part.Pixels[at + 1], 1f);
                Assert.Equal(0, part.Pixels[at]);
            }
        }
        return page;
    }

    // The share of a Gaussian of standard deviation 1 below a point, to within 0.001 (Abramowitz and Stegun 26.2.17).
    private static double Below(double x)
    {
        double t = 1 / (1 + 0.2316419 * Math.Abs(x));
        double tail =
            Math.Exp(-x * x / 2)
            / Math.Sqrt(2 * Math.PI)
            * t
            * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
        return x > 0 ? 1 - tail : tail;
    }

    [Theory]
    [InlineData(6, 1)]
    [InlineData(20, 1)]
    [InlineData(20, 2)]
    [InlineData(5, 1.5f)]
    public void A_shadow_fades_as_a_gaussian_of_half_its_blur(float blur, float scale)
    {
        float[,] page = Draw(Shadow(blur: blur), scale);

        for (float away = 0.5f / scale; away < 2 * blur; away += 1 / scale)
        {
            float alpha = page[(int)((100 - away) * scale), (int)(200 * scale)];
            Assert.Equal(1 - Below(away / (blur / 2)), alpha, 0.012);
        }
    }

    [Fact]
    public void Nothing_lies_under_the_box_and_an_inset_shadow_nowhere_else()
    {
        float[,] outer = Draw(Shadow(4, 6, 12, 5));
        float[,] inset = Draw(Shadow(4, 6, 12, 5, inset: true));

        for (int y = 0; y < 400; y++)
        for (int x = 0; x < 400; x++)
        {
            bool inside = x is >= 100 and < 300 && y is >= 100 and < 260;
            Assert.Equal(0, inside ? outer[y, x] : inset[y, x]);
        }
        Assert.True(outer[99, 200] > 0.3f);
        // Shifted right and down, an inset shadow is deepest at the left and the top.
        Assert.True(inset[180, 100] > 0.9f);
        Assert.InRange(inset[180, 299], 0.4f, 0.6f);
        Assert.Equal(0, inset[180, 200]);
    }

    [Theory]
    [InlineData(20, 6, 10, false, 12)]
    [InlineData(-14, 9, 25, false, 30)]
    [InlineData(7, -5, 16, true, 18)]
    public void The_parts_of_a_stretched_shadow_look_like_the_whole_one(float x, float y, float blur, bool inset, float radius)
    {
        BoxShadowItem shadow = Shadow(x, y, blur, 3, inset, radius, box: new DisplayRect(100, 100, 200, 180));

        ShadowRaster raster = ShadowRasterizer.Rasterize(ShadowShape.Of(shadow, shadow.Bounds, 1));
        float[,] parts = Draw(shadow);
        float[,] whole = Draw(shadow, isWhole: true);

        Assert.True(raster.PartsFor(shadow.Bounds).Count() > 1);
        for (int row = 0; row < 400; row++)
        for (int column = 0; column < 400; column++)
            Assert.Equal(whole[row, column], parts[row, column], 0.005f);
    }

    [Fact]
    public void Boxes_large_enough_share_a_shape_and_smaller_ones_do_not()
    {
        BoxShadowItem shadow = Shadow(blur: 10, radius: 8);

        ShadowShape Of(float width, float height) => ShadowShape.Of(shadow, new DisplayRect(0, 0, width, height), 1);

        Assert.Equal(Of(200, 100), Of(640, 480));
        Assert.NotEqual(Of(200, 100), Of(30, 100));
        Assert.NotEqual(Of(30, 100), Of(31, 100));
    }

    [Fact]
    public void An_opaque_box_has_its_shadow_one_pixel_under_it()
    {
        float[,] open = Draw(Shadow(blur: 8, radius: 10));
        float[,] covered = Draw(Shadow(blur: 8, radius: 10, opaque: true));

        Assert.Equal(0, open[100, 200]);
        Assert.True(covered[100, 200] > 0.4f);
        Assert.Equal(0, covered[101, 200]);
    }

    // The last three are within half a pixel of what Chrome 150 and 159 draw.
    [Theory]
    [InlineData(100, 8, 4, 12)]
    [InlineData(1000, 4, 8, 11)]
    [InlineData(100, 0, 8, 0)]
    [InlineData(100, 8, -3, 5)]
    [InlineData(100, 8, -10, 0)]
    [InlineData(100, 50, 100, 150)]
    [InlineData(40, 20, 60, 63.36f)]
    [InlineData(100, 10, 60, 35.5556f)]
    public void A_spread_grows_the_corners_and_a_small_one_by_less(float height, float radius, float spread, float expected)
    {
        var corner = new CornerRadius(radius, radius);

        BoxRadii grown = ShadowShape.Spreading(new BoxRadii(corner, corner, corner, corner), 100, height, spread);

        Assert.Equal(expected, grown.TopLeft.X, 0.001f);
        Assert.Equal(expected, grown.BottomRight.Y, 0.001f);
    }

    // Chrome 150 draws blurs of 256, 300 and 1000 device pixels alike, to the byte.
    [Theory]
    [InlineData(1, 256, 1000)]
    [InlineData(2, 128, 500)]
    public void A_blur_of_more_than_256_device_pixels_is_drawn_as_one_of_256(float scale, float widest, float wider)
    {
        ShadowShape Of(float blur) => ShadowShape.Of(Shadow(blur: blur), Box, scale);

        Assert.Equal(Of(widest), Of(wider));
        Assert.NotEqual(Of(widest), Of(widest - 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_shadow_of_a_huge_blur_is_rasterized_smaller_and_drawn_at_its_size(bool inset)
    {
        BoxShadowItem shadow = Shadow(blur: 900, inset: inset, radius: 40, box: new DisplayRect(0, 0, 3000, 2500));

        ShadowShape shape = ShadowShape.Of(shadow, shadow.Bounds, 2);

        ShadowPart[] parts = [.. ShadowRasterizer.Rasterize(shape).PartsFor(shadow.Bounds)];
        Assert.InRange(parts.Sum(part => (long)part.Width * part.Height), 1, ShadowRasterizer.MaxPixels);
        // Three standard deviations of the widest blur: 384 device pixels.
        float reach = inset ? 0 : 192;
        Assert.Equal(-reach, parts.Min(part => part.Bounds.X), 1f);
        Assert.Equal(3000 + reach, parts.Max(part => part.Bounds.Right), 1f);
        Assert.Equal(2500 + reach, parts.Max(part => part.Bounds.Bottom), 1f);
        // The host cuts the round corners, so an inset shadow's first pixel is there: two blurred edges cross in it, which
        // leave a half of a half of the hole.
        Assert.True(shape.NeedsClip);
        Assert.Equal(inset ? 0.75f : 0, parts.MinBy(part => part.Bounds.X + part.Bounds.Y).Pixels[3] / 255f, 0.03f);
    }

    [Fact]
    public void A_shadow_longer_than_a_picture_may_be_is_rasterized_smaller()
    {
        var box = new DisplayRect(0, 0, 4, 30_000);
        ShadowShape shape = ShadowShape.Of(Shadow(blur: 8, box: box), box, 1, isWhole: true);

        ShadowPart part = Assert.Single(ShadowRasterizer.Rasterize(shape).PartsFor(box));

        Assert.InRange(part.Height, 1, 16_384);
        // Three standard deviations of 4 px past each end.
        Assert.Equal(30_024, part.Bounds.Height, 4f);
    }

    [Theory]
    [InlineData(9999, 1)]
    [InlineData(9999, 1.25f)]
    [InlineData(700, 2)]
    public void A_wide_spread_is_rasterized_at_its_scale_without_the_edge_of_its_box(float spread, float scale)
    {
        ShadowShape shape = ShadowShape.Of(Shadow(blur: 10, spread: spread, radius: 8), Box, scale);

        ShadowPart[] parts = [.. ShadowRasterizer.Rasterize(shape).PartsFor(Box)];

        Assert.True(shape.NeedsClip);
        // Pixel for pixel, but where a single one is stretched along an edge.
        Assert.All(parts.Where(part => part.Width > 1), part => Assert.Equal(part.Width, part.Bounds.Width * scale, 0.01f));
        Assert.All(parts.Where(part => part.Height > 1), part => Assert.Equal(part.Height, part.Bounds.Height * scale, 0.01f));
        ShadowPart middle = Assert.Single(parts, part => part.Bounds.Contains(200, 180));
        Assert.Equal((1, 1, 255), (middle.Width, middle.Height, (int)middle.Pixels[3]));
        ShadowPart edge = Assert.Single(parts, part => part.Width > 1 && part.Height == 1 && part.Bounds.X < 0);
        for (int i = 0; i < edge.Width; i++)
        {
            double inside = edge.Bounds.X + (i + 0.5) / scale - (100 - spread);
            Assert.Equal(Below(inside / 5), edge.Pixels[4 * i + 3] / 255.0, 0.012);
        }
    }

    [Fact]
    public void A_box_or_a_shape_of_no_size_leaves_an_empty_or_a_full_shadow()
    {
        var none = new DisplayRect(100, 100, 0, 50);

        Assert.Empty(ShadowRasterizer.Rasterize(ShadowShape.Of(Shadow(inset: true, box: none), none, 1)).PartsFor(none));
        // A hole shrunk away leaves the shadow's colour over the whole box.
        Assert.Equal(1, Draw(Shadow(blur: 4, spread: 200, inset: true))[180, 200]);
        // A shape shrunk away casts nothing.
        Assert.Empty(ShadowRasterizer.Rasterize(ShadowShape.Of(Shadow(blur: 4, spread: -200), Box, 1)).PartsFor(Box));
    }

    [Fact]
    public void A_scale_that_is_not_positive_is_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ShadowShape.Of(Shadow(), Box, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ShadowShape.Of(Shadow(), Box, float.NaN));
        Assert.Throws<ArgumentNullException>(() => ShadowShape.Of(null!, Box, 1));
    }
}
