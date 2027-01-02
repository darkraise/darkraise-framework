using System.Numerics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Textures;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Textures;

public sealed class UvPaintingTests
{
    private static readonly ColorRgba Red = new(255, 0, 0, 255);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_dab_paints_a_disc_and_reports_what_it_touched()
    {
        using PixelBuffer texture = TextureImages.Solid(64, 64, 0, 0, 255);
        using PixelBuffer before = TextureImages.Convert(texture, PixelFormat.Rgba8);

        RectI dirty = UvPainting.Dab(texture, new Vector2(0.5f, 0.25f), 8f, Red, hardness: 1f);

        Assert.Equal((255, 0, 0, 255), TextureImages.At(texture, 32, 16));
        Assert.Equal((255, 0, 0, 255), TextureImages.At(texture, 37, 16));
        Assert.Equal((0, 0, 255, 255), TextureImages.At(texture, 44, 16));
        Assert.Equal((0, 0, 255, 255), TextureImages.At(texture, 32, 40));
        // Every changed pixel lies inside the rectangle returned.
        for (int y = 0; y < 64; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                if (TextureImages.At(texture, x, y) != TextureImages.At(before, x, y))
                    Assert.True(dirty.Contains(new PointI(x, y)), $"({x}, {y}) changed outside {dirty}");
            }
        }
        Assert.True(dirty.Width <= 20 && dirty.Height <= 20);
    }

    [Fact]
    public void Hardness_and_opacity_shape_the_mark()
    {
        using PixelBuffer soft = TextureImages.Solid(64, 64, 0, 0, 0);
        UvPainting.Dab(soft, new Vector2(0.5f, 0.5f), 16f, Red, hardness: 0f);
        int centre = TextureImages.At(soft, 32, 32).R;
        int middle = TextureImages.At(soft, 40, 32).R;
        int rim = TextureImages.At(soft, 47, 32).R;
        Assert.True(centre > 245 && centre > middle && middle > rim && rim < 20, $"{centre}, {middle}, {rim}");

        using PixelBuffer half = TextureImages.Solid(16, 16, 0, 0, 200);
        UvPainting.Dab(half, new Vector2(0.5f, 0.5f), 4f, Red, hardness: 1f, opacity: 0.5f);
        Assert.Equal((128, 0, 100, 255), TextureImages.At(half, 8, 8));

        // The paint's own alpha scales the opacity the same way.
        using PixelBuffer thin = TextureImages.Solid(16, 16, 0, 0, 200);
        UvPainting.Dab(thin, new Vector2(0.5f, 0.5f), 4f, new ColorRgba(255, 0, 0, 128), hardness: 1f);
        Assert.InRange(TextureImages.At(thin, 8, 8).R, 127, 129);
    }

    [Fact]
    public void Painting_on_transparency_builds_alpha_with_the_paint_colour()
    {
        using PixelBuffer texture = TextureImages.Solid(16, 16, 0, 255, 0, 0);

        UvPainting.Dab(texture, new Vector2(0.5f, 0.5f), 4f, Red, hardness: 1f, opacity: 0.5f);

        Assert.Equal((255, 0, 0, 128), TextureImages.At(texture, 8, 8));
        Assert.Equal((0, 255, 0, 0), TextureImages.At(texture, 0, 0));
    }

    [Fact]
    public void Wrap_carries_a_mark_over_the_edge_and_no_wrap_clips_it()
    {
        using PixelBuffer clipped = TextureImages.Solid(32, 32, 0, 0, 0);
        RectI clippedRect = UvPainting.Dab(clipped, new Vector2(0f, 0.5f), 4f, Red, hardness: 1f);
        Assert.Equal(255, TextureImages.At(clipped, 1, 16).R);
        Assert.Equal(0, TextureImages.At(clipped, 30, 16).R);
        Assert.Equal(0, clippedRect.X);
        Assert.True(clippedRect.Width <= 6);

        using PixelBuffer wrapped = TextureImages.Solid(32, 32, 0, 0, 0);
        RectI wrappedRect = UvPainting.Dab(wrapped, new Vector2(0f, 0.5f), 4f, Red, hardness: 1f, wrap: true);
        Assert.Equal(255, TextureImages.At(wrapped, 1, 16).R);
        Assert.Equal(255, TextureImages.At(wrapped, 30, 16).R);
        Assert.Equal((0, 32), (wrappedRect.X, wrappedRect.Width));

        // A mark wholly outside an unwrapped texture changes nothing.
        Assert.True(UvPainting.Dab(clipped, new Vector2(3f, 3f), 4f, Red).IsEmpty);
    }

    [Fact]
    public void A_stroke_is_an_even_capsule_between_its_ends()
    {
        using PixelBuffer texture = TextureImages.Solid(64, 32, 0, 0, 0);

        RectI dirty = UvPainting.Stroke(
            texture,
            new Vector2(0.25f, 0.5f),
            new Vector2(0.75f, 0.5f),
            3f,
            Red,
            hardness: 1f,
            opacity: 0.5f
        );

        // Even along its length: no build-up where dabs would overlap.
        Assert.Equal(128, TextureImages.At(texture, 16, 16).R);
        Assert.Equal(128, TextureImages.At(texture, 32, 16).R);
        Assert.Equal(128, TextureImages.At(texture, 47, 16).R);
        Assert.Equal(0, TextureImages.At(texture, 32, 22).R);
        Assert.Equal(0, TextureImages.At(texture, 8, 16).R);
        Assert.True(dirty.Contains(new PointI(16, 16)) && dirty.Contains(new PointI(47, 16)));
    }

    [Fact]
    public void Other_eight_bit_formats_are_painted_in_their_channel_order()
    {
        var paint = new ColorRgba(10, 20, 30, 255);
        using PixelBuffer bgra = PixelBuffer.Allocate(8, 8, PixelFormat.Bgra8);
        UvPainting.Dab(bgra, new Vector2(0.5f, 0.5f), 3f, paint, hardness: 1f);
        Assert.Equal(new byte[] { 30, 20, 10, 255 }, bgra.GetRow(0, 4).Slice(16, 4).ToArray());

        using PixelBuffer rgb = PixelBuffer.Allocate(8, 8, PixelFormat.Rgb8);
        UvPainting.Dab(rgb, new Vector2(0.5f, 0.5f), 3f, paint, hardness: 1f);
        Assert.Equal(new byte[] { 10, 20, 30 }, rgb.GetRow(0, 4).Slice(12, 3).ToArray());

        using PixelBuffer gray = PixelBuffer.Allocate(8, 8, PixelFormat.Gray8);
        UvPainting.Dab(gray, new Vector2(0.5f, 0.5f), 3f, new ColorRgba(255, 255, 255, 255), hardness: 1f);
        Assert.Equal(255, gray.GetRow(0, 4)[4]);

        using PixelBuffer deep = PixelBuffer.Allocate(8, 8, PixelFormat.Rgba16);
        Assert.Throws<NotSupportedException>(() => UvPainting.Dab(deep, new Vector2(0.5f, 0.5f), 3f, Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => UvPainting.Dab(bgra, new Vector2(0.5f, 0.5f), 0f, Red));
        Assert.Throws<ArgumentOutOfRangeException>(() => UvPainting.Dab(bgra, new Vector2(0.5f, 0.5f), 3f, Red, hardness: 2f));
        Assert.Throws<ArgumentException>(() => UvPainting.Dab(bgra, new Vector2(float.NaN, 0.5f), 3f, Red));
    }

    [Fact]
    public void Dilate_bleeds_covered_pixels_outwards_by_the_distance_asked()
    {
        // A 4x4 red island in the middle of a transparent blue background.
        static bool Island(int x, int y) => x is >= 6 and < 10 && y is >= 6 and < 10;
        using PixelBuffer texture = TextureImages.Make(
            16,
            16,
            (x, y) => Island(x, y) ? ((byte)255, 0, 0, 255) : ((byte)0, 0, 255, 0)
        );
        using PixelBuffer mask = TextureImages.Gray(16, 16, (x, y) => Island(x, y) ? (byte)255 : (byte)0);

        using PixelBuffer dilated = UvPainting.DilateEdges(texture, mask, 2, Ct);

        Assert.Equal((255, 0, 0, 255), TextureImages.At(dilated, 7, 7));
        Assert.Equal((255, 0, 0, 255), TextureImages.At(dilated, 5, 7));
        Assert.Equal((255, 0, 0, 255), TextureImages.At(dilated, 4, 4));
        Assert.Equal((255, 0, 0, 255), TextureImages.At(dilated, 11, 9));
        Assert.Equal((0, 0, 255, 0), TextureImages.At(dilated, 3, 7));
        Assert.Equal((0, 0, 255, 0), TextureImages.At(dilated, 12, 12));

        using PixelBuffer untouched = UvPainting.DilateEdges(texture, mask, 0, Ct);
        Assert.Equal(TextureImages.Bytes(texture), TextureImages.Bytes(untouched));

        using PixelBuffer small = TextureImages.Gray(4, 4, (_, _) => 255);
        Assert.Throws<ArgumentException>(() => UvPainting.DilateEdges(texture, small, 1, Ct));
    }

    [Fact]
    public void A_wrapped_stroke_longer_than_the_texture_paints_its_whole_length()
    {
        using PixelBuffer partial = TextureImages.Solid(16, 16, 0, 0, 0);
        UvPainting.Stroke(partial, new Vector2(0.5f, 0.5f), new Vector2(1.2f, 0.5f), 2f, Red, hardness: 1f, wrap: true);
        foreach (int x in Enumerable.Range(0, 16).Except([5, 6])) // where the round ends of the stroke meet
            Assert.Equal(255, TextureImages.At(partial, x, 8).R);
        Assert.Equal((0, 0, 0, 255), TextureImages.At(partial, 8, 2));

        using PixelBuffer full = TextureImages.Solid(16, 16, 0, 0, 0);
        RectI dirty = UvPainting.Stroke(
            full,
            new Vector2(1.1f, 0.5f),
            new Vector2(2.05f, 0.5f),
            2f,
            Red,
            hardness: 1f,
            wrap: true
        );
        for (int x = 0; x < 16; x++)
            Assert.Equal(255, TextureImages.At(full, x, 8).R);
        Assert.Equal((0, 16), (dirty.X, dirty.Width));

        using PixelBuffer down = TextureImages.Solid(16, 16, 0, 0, 0);
        UvPainting.Stroke(down, new Vector2(0.5f, -1.4f), new Vector2(0.5f, 0.1f), 2f, Red, hardness: 1f, wrap: true);
        for (int y = 0; y < 16; y++)
            Assert.Equal(255, TextureImages.At(down, 8, y).R);
    }

    [Fact]
    public void A_wrapped_stroke_that_crosses_itself_is_painted_once()
    {
        using PixelBuffer texture = TextureImages.Solid(16, 16, 0, 0, 0);

        UvPainting.Stroke(
            texture,
            new Vector2(0f, 0.5f),
            new Vector2(3f, 0.5f),
            2f,
            Red,
            hardness: 1f,
            opacity: 0.5f,
            wrap: true
        );

        for (int x = 0; x < 16; x++)
            Assert.InRange(TextureImages.At(texture, x, 8).R, 127, 128);
    }

    // Two thousand million pixels lie under the brush; one period of the texture is what there is to paint.
    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void A_wrapped_brush_far_larger_than_the_texture_costs_no_more_than_the_texture(float hardness)
    {
        using PixelBuffer texture = TextureImages.Solid(256, 256, 0, 0, 0);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        RectI dirty = UvPainting.Dab(texture, new Vector2(0.5f, 0.5f), 50_000f, Red, hardness, wrap: true);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"one dab took {watch.Elapsed}");
        Assert.Equal(new RectI(0, 0, 256, 256), dirty);
        for (int i = 0; i < 256; i++)
            Assert.Equal((255, 0, 0, 255), TextureImages.At(texture, i, i));
    }

    // The reference is the same mark on a texture that holds every period at once, where nothing wraps: each pixel
    // takes the strongest of its copies.
    [Theory]
    [InlineData(0.5f, 0.5f, 0.5f, 0.5f, 5f, 0f)]
    [InlineData(0.125f, 0.75f, 0.125f, 0.75f, 13f, 0.5f)]
    [InlineData(0.25f, 0.5f, 0.25f, 0.5f, 40f, 0f)]
    [InlineData(-0.5f, 0.25f, 1.75f, 0.875f, 3f, 0.25f)]
    [InlineData(1.5f, -1f, 0.25f, 1.5f, 9f, 0f)]
    [InlineData(-0.75f, 0.5f, 1.5f, 0.5f, 21f, 0.5f)]
    [InlineData(0.5f, -1.25f, 0.5f, 1f, 30f, 0f)]
    public void A_wrapped_stroke_takes_the_strongest_of_a_pixels_copies(
        float fromU,
        float fromV,
        float toU,
        float toV,
        float radius,
        float hardness
    )
    {
        const int width = 16,
            height = 8,
            periods = 16;
        var from = new Vector2(fromU, fromV);
        var to = new Vector2(toU, toV);
        using PixelBuffer wrapped = TextureImages.Solid(width, height, 0, 0, 0);
        UvPainting.Stroke(wrapped, from, to, radius, Red, hardness, wrap: true);
        using PixelBuffer whole = TextureImages.Solid(width * periods, height * periods, 0, 0, 0);
        var shift = new Vector2(periods / 2);
        UvPainting.Stroke(whole, (from + shift) / periods, (to + shift) / periods, radius, Red, hardness);

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int strongest = 0;
            for (int j = 0; j < periods; j++)
            for (int i = 0; i < periods; i++)
                strongest = Math.Max(strongest, TextureImages.At(whole, x + (i * width), y + (j * height)).R);
            Assert.Equal(strongest, TextureImages.At(wrapped, x, y).R);
        }
    }
}
