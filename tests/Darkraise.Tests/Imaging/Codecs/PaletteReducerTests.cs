using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class PaletteReducerTests
{
    private static PaletteResult Reduce(
        uint[] rgb,
        int width,
        int height,
        int maxColors,
        PaletteQuantizer quantizer = PaletteQuantizer.MedianCut,
        PaletteDither dither = PaletteDither.None
    ) => PaletteReducer.Reduce(rgb, width, height, maxColors, quantizer, dither, CancellationToken.None);

    // 256 grays and one red: one colour more than the largest palette.
    private static uint[] RampAndRed() => [.. Enumerable.Range(0, 256).Select(v => (uint)((v << 16) | (v << 8) | v)), 0xFF0000];

    // Seeded noise over a coarse grid of colours, with every seventh pixel black.
    private static uint[] Noise(int width, int height)
    {
        var random = new Random(20261207);
        var pixels = new uint[width * height];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = i % 7 == 3 ? 0u : (uint)random.Next(0x1000000) & 0xF8F8F8;
        return pixels;
    }

    // The distinct colours of an image in order of first appearance, with their pixel counts.
    private static GifColorCount[] Histogram(uint[] rgb)
    {
        var order = new List<uint>();
        var counts = new Dictionary<uint, long>();
        foreach (uint pixel in rgb)
        {
            if (!counts.TryGetValue(pixel, out long count))
                order.Add(pixel);
            counts[pixel] = count + 1;
        }
        return [.. order.Select(colour => new GifColorCount(colour, counts[colour]))];
    }

    private static GifReduction Quantize(uint[] rgb, int entries, PaletteQuantizer quantizer) =>
        quantizer == PaletteQuantizer.Wu
            ? GifWuQuantizer.Reduce(Histogram(rgb), entries)
            : GifQuantizer.Reduce(Histogram(rgb), entries);

    [Fact]
    public void Colours_that_fit_keep_first_appearance_order()
    {
        PaletteResult result = Reduce([0x0000FF, 0x00FF00, 0x0000FF, 0xFF0000], 4, 1, 256);

        Assert.True(result.Exact);
        Assert.Equal(3, result.Count);
        Assert.Equal(new byte[] { 0x00, 0x00, 0xFF, 0x00, 0xFF, 0x00, 0xFF, 0x00, 0x00 }, result.Palette[..9]);
        Assert.Equal(new byte[] { 0, 1, 0, 2 }, result.Indices);
    }

    [Theory]
    [InlineData(256)]
    [InlineData(16)]
    [InlineData(2)]
    public void No_slot_is_reserved(int colours)
    {
        uint[] rgb = [.. Enumerable.Range(0, colours).Select(k => (uint)((k << 16) | ((255 - k) << 8) | k))];

        PaletteResult result = Reduce(rgb, colours, 1, colours);

        Assert.True(result.Exact);
        Assert.Equal(colours, result.Count);
        Assert.Equal(Enumerable.Range(0, colours).Select(k => (byte)k), result.Indices);
    }

    [Theory]
    [InlineData(PaletteQuantizer.MedianCut, PaletteDither.None)]
    [InlineData(PaletteQuantizer.MedianCut, PaletteDither.FloydSteinberg)]
    [InlineData(PaletteQuantizer.MedianCut, PaletteDither.Ordered)]
    [InlineData(PaletteQuantizer.Wu, PaletteDither.None)]
    [InlineData(PaletteQuantizer.Wu, PaletteDither.FloydSteinberg)]
    [InlineData(PaletteQuantizer.Wu, PaletteDither.Ordered)]
    public void More_colours_than_slots_reduce(PaletteQuantizer quantizer, PaletteDither dither)
    {
        uint[] rgb = RampAndRed();

        PaletteResult result = Reduce(rgb, rgb.Length, 1, 256, quantizer, dither);

        Assert.False(result.Exact);
        Assert.InRange(result.Count, 2, 256);
        Assert.Equal(rgb.Length, result.Indices.Length);
        Assert.All(result.Indices, index => Assert.True(index < result.Count));
        if (dither == PaletteDither.None)
        {
            Assert.Equal(
                rgb.Select(pixel => (byte)GifQuantizer.Nearest(result.Palette, result.Count, (int)pixel)),
                result.Indices
            );
        }
    }

    [Theory]
    [InlineData(PaletteQuantizer.MedianCut)]
    [InlineData(PaletteQuantizer.Wu)]
    public void The_palette_is_the_GIF_quantizers(PaletteQuantizer quantizer)
    {
        uint[] rgb = Noise(33, 65);
        GifReduction expected = Quantize(rgb, 16, quantizer);

        PaletteResult result = Reduce(rgb, 33, 65, 16, quantizer);

        Assert.False(result.Exact);
        Assert.Equal(expected.Count, result.Count);
        Assert.Equal(
            expected.Palette.AsSpan(0, expected.Count * 3).ToArray(),
            result.Palette.AsSpan(0, result.Count * 3).ToArray()
        );
    }

    // Black is a colour here, not the GIF mappers' transparent pixel: every pixel is drawn.
    [Theory]
    [InlineData(PaletteQuantizer.MedianCut, PaletteDither.FloydSteinberg)]
    [InlineData(PaletteQuantizer.MedianCut, PaletteDither.Ordered)]
    [InlineData(PaletteQuantizer.Wu, PaletteDither.FloydSteinberg)]
    [InlineData(PaletteQuantizer.Wu, PaletteDither.Ordered)]
    public void Dithered_indices_are_the_GIF_mappers_with_every_pixel_drawn(PaletteQuantizer quantizer, PaletteDither dither)
    {
        const int width = 33;
        const int height = 65;
        uint[] rgb = Noise(width, height);
        GifReduction reduction = Quantize(rgb, 16, quantizer);
        var draw = new bool[rgb.Length];
        Array.Fill(draw, true);
        byte[] Mapped(uint[] pixels)
        {
            var indices = new byte[pixels.Length];
            if (dither == PaletteDither.FloydSteinberg)
                GifQuantizer.Diffuse(pixels, width, height, draw, reduction.Palette, reduction.Count, 0, indices, default);
            else
                GifOrderedDither.Map(pixels, width, height, draw, reduction.Palette, reduction.Count, 0, 0, 0, indices, default);
            return indices;
        }
        byte[] expected = Mapped([.. rgb.Select(pixel => pixel | 0xFF000000)]);
        // The mappers take a zero pixel for a transparent one: on this image that gives other indices.
        Assert.NotEqual(Mapped(rgb), expected);

        PaletteResult result = Reduce(rgb, width, height, 16, quantizer, dither);

        Assert.Equal(expected, result.Indices);
    }

    [Theory]
    [InlineData("colours-0")]
    [InlineData("colours-1")]
    [InlineData("colours-257")]
    [InlineData("span-short")]
    [InlineData("span-long")]
    [InlineData("cancelled-fitting")]
    [InlineData("cancelled-reducing")]
    public void Bad_arguments_throw(string name)
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        uint[] four = [0, 1, 2, 3];
        uint[] ramp = RampAndRed();
        switch (name)
        {
            case "colours-0":
                Assert.Throws<ArgumentOutOfRangeException>(() => Reduce(four, 2, 2, 0));
                break;
            case "colours-1":
                Assert.Throws<ArgumentOutOfRangeException>(() => Reduce(four, 2, 2, 1));
                break;
            case "colours-257":
                Assert.Throws<ArgumentOutOfRangeException>(() => Reduce(four, 2, 2, 257));
                break;
            case "span-short":
                Assert.Throws<ArgumentException>(() => Reduce(four, 3, 2, 256));
                break;
            case "span-long":
                Assert.Throws<ArgumentException>(() => Reduce(four, 2, 1, 256));
                break;
            case "cancelled-fitting":
                Assert.ThrowsAny<OperationCanceledException>(() => Cancelled(four, 2, 2, 256, cancelled.Token));
                break;
            case "cancelled-reducing":
                Assert.ThrowsAny<OperationCanceledException>(() => Cancelled(ramp, ramp.Length, 1, 256, cancelled.Token));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    private static PaletteResult Cancelled(uint[] rgb, int width, int height, int maxColors, CancellationToken token) =>
        PaletteReducer.Reduce(rgb, width, height, maxColors, PaletteQuantizer.MedianCut, PaletteDither.None, token);
}
