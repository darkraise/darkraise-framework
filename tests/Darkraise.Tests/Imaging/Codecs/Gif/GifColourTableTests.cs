using Darkraise.Imaging.Codecs.Gif;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifColourTableTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(256)]
    [InlineData(100_000)]
    public void Colours_keep_the_order_they_came_in_with_their_counts(int distinct)
    {
        var table = new GifColourTable(distinct);

        for (int round = 0; round < 2; round++)
        {
            for (int i = 0; i < distinct; i++)
                Assert.Equal(i, table.Add(Colour(i)));
        }

        Assert.Equal(distinct, table.Count);
        for (int i = 0; i < distinct; i++)
        {
            Assert.Equal(new GifColorCount(Colour(i), 2), table.Colours[i]);
            Assert.Equal(i, table.Find(Colour(i)));
        }
        Assert.Equal(-1, table.Find(Colour(distinct)));
    }

    [Fact]
    public void The_cache_answers_as_the_search_does_whatever_was_asked_before()
    {
        byte[] palette = [200, 10, 10, 0, 0, 0, 255, 255, 255, 1, 2, 3];
        // 256 slots for 4,096 colours: most of them displace another.
        var cache = new GifNearestCache(palette, 4, pixels: 1);
        var random = new Random(3);
        int[] asked = [0, .. Enumerable.Range(0, 4096).Select(_ => random.Next(1 << 24)), 0, 0xFF_FF_FF];

        foreach (int rgb in asked.Concat(asked))
            Assert.Equal(GifQuantizer.Nearest(palette, 4, rgb), cache.Of(rgb));
    }

    // An odd multiplier modulo 2^24, so distinct numbers are distinct colours.
    private static uint Colour(int i) => 0xFF00_0000 | ((uint)i * 0x9E_3779 & 0xFF_FF_FF);
}
