using Darkraise.Imaging.Formats.Gif;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats.Gif;

public sealed class GifQuantizerTests
{
    private static byte[] Bgra(int w, int h, Func<int, int, (byte B, byte G, byte R, byte A)> pixel)
    {
        var bytes = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var (b, g, r, a) = pixel(x, y);
                int o = ((y * w) + x) * 4;
                bytes[o] = b;
                bytes[o + 1] = g;
                bytes[o + 2] = r;
                bytes[o + 3] = a;
            }
        }
        return bytes;
    }

    private static (byte B, byte G, byte R, byte A) Colour(int k, byte alpha = 255) =>
        ((byte)k, (byte)(k * 2), (byte)(255 - k), alpha);

    [Fact]
    public void AtMost255Colours_AreKeptExactly_AndTransparentPixelsGetTheTransparentIndex()
    {
        // 100 colours, one fully transparent pixel and one at alpha 127 (below the threshold).
        var size = new SizeI(10, 11);
        byte[] source = Bgra(
            10,
            11,
            (x, y) =>
            {
                int i = (y * 10) + x;
                return i switch
                {
                    < 100 => Colour(i),
                    100 => Colour(1, 0),
                    101 => Colour(2, 127),
                    _ => Colour(i - 102),
                };
            }
        );

        var q = GifQuantizer.Quantize(source, size, dither: false);

        Assert.Equal(101, q.PaletteRgb.Length / 3);
        Assert.Equal(100, q.TransparentIndex);
        for (int i = 0; i < 110; i++)
        {
            int o = i * 4;
            int index = q.Indices[i];
            if (source[o + 3] >= 128)
            {
                Assert.Equal(source[o + 2], q.PaletteRgb[(index * 3) + 0]);
                Assert.Equal(source[o + 1], q.PaletteRgb[(index * 3) + 1]);
                Assert.Equal(source[o], q.PaletteRgb[(index * 3) + 2]);
            }
            else
            {
                Assert.Equal(q.TransparentIndex, index);
            }
        }
    }

    [Fact]
    public void NoTransparentPixel_MeansNoTransparentIndex()
    {
        byte[] source = Bgra(4, 4, (x, y) => Colour((y * 4) + x));

        var q = GifQuantizer.Quantize(source, new SizeI(4, 4), dither: false);

        Assert.Equal(-1, q.TransparentIndex);
        Assert.Equal(16, q.PaletteRgb.Length / 3);
    }

    [Fact]
    public void AnImageWithNoOpaquePixel_HasOneTransparentEntry()
    {
        byte[] source = Bgra(3, 2, (_, _) => Colour(7, 0));

        var q = GifQuantizer.Quantize(source, new SizeI(3, 2), dither: false);

        Assert.Equal(1, q.PaletteRgb.Length / 3);
        Assert.Equal(0, q.TransparentIndex);
        Assert.All(q.Indices, i => Assert.Equal(0, i));
    }

    [Fact]
    public void TheAlphaThreshold_Is128()
    {
        byte[] source = Bgra(
            2,
            1,
            (x, _) => x == 0 ? ((byte)40, (byte)50, (byte)60, (byte)127) : ((byte)40, (byte)50, (byte)60, (byte)128)
        );

        var q = GifQuantizer.Quantize(source, new SizeI(2, 1), dither: false);

        Assert.True(q.TransparentIndex >= 0);
        Assert.Equal(q.TransparentIndex, q.Indices[0]);
        Assert.NotEqual(q.TransparentIndex, q.Indices[1]);
        int index = q.Indices[1];
        Assert.Equal(new byte[] { 60, 50, 40 }, q.PaletteRgb[(index * 3)..((index * 3) + 3)]);
    }

    [Fact]
    public void MoreThan255Colours_ReduceToAtMost255_WithASmallMeanError()
    {
        // A 10 x 10 x 10 colour grid: 1,000 distinct colours.
        byte[] source = Bgra(
            40,
            25,
            (x, y) =>
            {
                int i = (y * 40) + x;
                return ((byte)((i % 10) * 28), (byte)((i / 10 % 10) * 28), (byte)((i / 100) * 28), 255);
            }
        );

        var q = GifQuantizer.Quantize(source, new SizeI(40, 25), dither: false);

        Assert.True(q.PaletteRgb.Length / 3 <= 255);
        Assert.Equal(-1, q.TransparentIndex);
        double error = 0;
        for (int i = 0; i < 1000; i++)
        {
            int index = q.Indices[i];
            error += Math.Abs(q.PaletteRgb[index * 3] - source[(i * 4) + 2]);
            error += Math.Abs(q.PaletteRgb[(index * 3) + 1] - source[(i * 4) + 1]);
            error += Math.Abs(q.PaletteRgb[(index * 3) + 2] - source[i * 4]);
        }
        Assert.True(error / 3000 < 30, $"mean error {error / 3000:0.0} per channel");
    }

    [Fact]
    public void Dither_ChangesTheIndicesOfAManyColourImage_DeterministicallyAndKeepsTransparency()
    {
        byte[] source = Bgra(
            64,
            64,
            (x, y) =>
                x == 0 && y == 0
                    ? ((byte)0, (byte)0, (byte)0, (byte)0)
                    : ((byte)(x * 4), (byte)(y * 4), (byte)((x + y) * 2), (byte)255)
        );
        var size = new SizeI(64, 64);

        var plain = GifQuantizer.Quantize(source, size, dither: false);
        var dithered = GifQuantizer.Quantize(source, size, dither: true);
        var again = GifQuantizer.Quantize(source, size, dither: true);

        Assert.NotEqual(plain.Indices, dithered.Indices);
        Assert.Equal(dithered.Indices, again.Indices);
        Assert.Equal(dithered.PaletteRgb, again.PaletteRgb);
        Assert.True(dithered.TransparentIndex >= 0);
        Assert.Equal(dithered.TransparentIndex, dithered.Indices[0]);
        Assert.True(dithered.PaletteRgb.Length / 3 <= 256);
        Assert.All(dithered.Indices, i => Assert.True(i < dithered.PaletteRgb.Length / 3));
    }

    [Fact]
    public void Dither_OnAnExactPalette_ChangesNothing()
    {
        byte[] source = Bgra(10, 10, (x, y) => Colour((y * 10) + x));
        var size = new SizeI(10, 10);

        var plain = GifQuantizer.Quantize(source, size, dither: false);
        var dithered = GifQuantizer.Quantize(source, size, dither: true);

        Assert.Equal(plain.Indices, dithered.Indices);
        Assert.Equal(plain.PaletteRgb, dithered.PaletteRgb);
    }
}
