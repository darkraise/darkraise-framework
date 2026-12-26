using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

/// <summary>What the matcher rules positions out with: block averages, the two ways to compare, and the bound they prove.</summary>
public class TemplateLayerTests
{
    static ulong[] Sums(ImageData image, int level)
    {
        var sums = PixelBlocks.Sums(image);
        for (var l = 1; l <= level; l++)
            PixelBlocks.SumUp(sums, image.Width, l);
        return sums;
    }

    static long Error(ImageData haystack, ImageData template, int x, int y)
    {
        long error = 0;
        for (var i = 0; i < template.Pixels.Length; i++)
        {
            var (t, h) = (template.Pixels[i], haystack[x + i % template.Width, y + i / template.Width]);
            if ((t >> 24) == 0)
                continue;
            for (var shift = 0; shift <= 16; shift += 8)
                error += Math.Abs((int)((h >> shift) & 0xFF) - (int)((t >> shift) & 0xFF));
        }
        return error;
    }

    // A window's capture can hold any alpha, and none of it may count.
    static ImageData WithRandomAlpha(ImageData image, Random random)
    {
        var pixels = Array.ConvertAll(image.Pixels, p => (p & 0x00FFFFFF) | ((uint)random.Next(3) * 127 << 24));
        return new ImageData(pixels, image.Width, image.Height);
    }

    // The vector path is what a machine with SSE2 runs, the other what one without it does.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Difference_IsTheErrorOfTheOpaquePixels_AtAnyWidth(bool vectors)
    {
        var random = new Random(3);
        for (var width = 1; width <= 60; width++)
        {
            var haystack = WithRandomAlpha(TestImages.Noise(width + 5, 9, seed: width), random);
            var template = TestImages.RandomPicture(width, random.Next(1, 7), random);
            // Every other width without a hole, which is compared without a mask.
            if (width % 2 == 0)
                TestImages.RandomMask(template, random);
            var layer = new TemplateLayer(PixelBlocks.Sums(template), width, 0, 0, 0, vectors);
            Assert.Equal(template.Pixels.Count(p => (p >> 24) != 0), layer.Count);
            foreach (var (x, y) in new[] { (0, 0), (3, 1), (haystack.Width - width, haystack.Height - template.Height) })
            {
                var error = Error(haystack, template, x, y);
                var at = y * haystack.Width + x;
                Assert.Equal(error, layer.Difference(haystack.Pixels, at, haystack.Width, error, out _));
                Assert.Equal(-1, layer.Difference(haystack.Pixels, at, haystack.Width, error - 1, out _));
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Difference_StopsAfterTheRowThatPassesTheLimit_AndSkipsRowsWithNothingToCompare(bool vectors)
    {
        var haystack = TestImages.Solid(9, 6, 0xFF000000);
        // Rows 1 and 4 are transparent, and each of the others differs by 9 * 3.
        var template = TestImages.CutOut(9, 6, 0xFF010101, (_, y) => y % 3 != 1);
        var layer = new TemplateLayer(PixelBlocks.Sums(template), 9, 0, 0, 0, vectors);
        Assert.Equal(4 * 27, layer.Difference(haystack.Pixels, 0, 9, long.MaxValue, out var rows));
        Assert.Equal(4, rows);
        Assert.Equal(-1, layer.Difference(haystack.Pixels, 0, 9, 53, out rows));
        Assert.Equal(2, rows);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Averages_AreTheMeansOfTheWholeBlocks_RoundedToNearest(int level)
    {
        var side = 1 << level;
        var random = new Random(level);
        foreach (var image in new[] { TestImages.Noise(53, 38, seed: 5), TestImages.Solid(53, 38, 0xFFFFFFFF) })
        {
            var averages = PixelBlocks.Averages(WithRandomAlpha(image, random), level);
            var (width, height) = (53 / side, 38 / side);
            for (var i = 0; i < width * height; i++)
            {
                var block = image.SubImage(i % width * side, i / width * side, side, side);
                foreach (var shift in new[] { 0, 8, 16 })
                {
                    var mean = block.Pixels.Average(p => (p >> shift) & 0xFF);
                    Assert.Equal((uint)Math.Floor(mean + 0.5), (averages[i] >> shift) & 0xFF);
                }
                Assert.Equal(0u, averages[i] >> 24);
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheBound_IsNeverAboveTheError_FromAnyOffset(int level)
    {
        var side = 1 << level;
        var random = new Random(level);
        var proven = 0;
        for (var i = 0; i < 32; i++)
        {
            var (width, height) = (2 * side + random.Next(3 * side), 2 * side + random.Next(2 * side));
            var haystack = TestImages.RandomPicture(width + side, height + side, random);
            // Most often a copy with a few other pixels, where the bound comes closest to the error.
            var template = i % 4 == 0 ? TestImages.RandomPicture(width, height, random) : haystack.SubImage(1, 1, width, height);
            for (var changes = random.Next(20); changes > 0; changes--)
                template.Pixels[random.Next(template.Pixels.Length)] ^= 1u << random.Next(24);
            TestImages.RandomMask(template, random);
            var averages = PixelBlocks.Averages(haystack, level);
            var sums = Sums(template, level);
            // 16 positions a picture take in every offset from the grid twice, the largest blocks included.
            for (var position = 16 * i; position < 16 * (i + 1); position++)
            {
                var (y, x) = (position / side % side, position % side);
                var (offsetX, offsetY) = ((side - x) % side, (side - y) % side);
                var layer = new TemplateLayer(sums, width, level, offsetX, offsetY, vectors: true);
                var stride = haystack.Width / side;
                var at = (y + offsetY) / side * stride + (x + offsetX) / side;
                var difference = layer.Difference(averages, at, stride, long.MaxValue, out _);
                var error = Error(haystack, template, x, y);
                Assert.InRange(layer.Bound(difference), 0, error);
                Assert.True(difference <= layer.Allowance(error), $"{difference} is ruled out at an error of {error}");
                proven += layer.Bound(difference) > 0 ? 1 : 0;
            }
        }
        Assert.True(proven > 0, "no bound said anything");
    }

    // Columns of 120 and 121 average 120.5, which rounds up; one pixel a level darker and it rounds down. So the averages
    // differ by a whole level where the pixels differ by one: no smaller allowance for the rounding would do.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheBound_CanBeTheErrorItself(int level)
    {
        var side = 1 << level;
        var (haystack, template) = TightCase(3 * side, 2 * side, side);
        var layer = new TemplateLayer(Sums(template, level), template.Width, level, 0, 0, vectors: true);
        var difference = layer.Difference(PixelBlocks.Averages(haystack, level), 0, 3, long.MaxValue, out _);
        Assert.Equal(6, layer.Count);
        Assert.Equal(3 * 6, difference);
        Assert.Equal(3 * 6, Error(haystack, template, 0, 0));
        Assert.Equal(3 * 6, layer.Bound(difference));
        Assert.Equal(difference, layer.Allowance(3 * 6));
        Assert.True(layer.Allowance(3 * 6 - 1) < difference);
    }

    /// <summary>A picture, and a template of its size that is one level darker in one pixel of every block.</summary>
    internal static (ImageData Haystack, ImageData Template) TightCase(int width, int height, int side)
    {
        var haystack = new uint[width * height];
        var template = new uint[width * height];
        for (var i = 0; i < haystack.Length; i++)
        {
            var (x, y) = (i % width, i / width);
            var level = 120 + x % 2;
            haystack[i] = TestImages.Argb(255, level, level, level);
            var darker = level - (x % side == 1 && y % side == 0 ? 1 : 0);
            template[i] = TestImages.Argb(255, darker, darker, darker);
        }
        return (new ImageData(haystack, width, height), new ImageData(template, width, height));
    }

    [Fact]
    public void ABlockWithATransparentPixel_IsNotCompared()
    {
        var template = TestImages.Noise(12, 8, seed: 1);
        template.Pixels[5 * 12 + 6] = 0x00FFFFFF;
        // Six 4x4 blocks from the corner, one of them with the hole; two from (3, 3), where the hole is in the first.
        Assert.Equal(5, new TemplateLayer(Sums(template, 2), 12, 2, 0, 0, vectors: true).Count);
        Assert.Equal(1, new TemplateLayer(Sums(template, 2), 12, 2, 3, 3, vectors: true).Count);
        Assert.Equal(95, new TemplateLayer(Sums(template, 0), 12, 0, 0, 0, vectors: true).Count);
    }
}
