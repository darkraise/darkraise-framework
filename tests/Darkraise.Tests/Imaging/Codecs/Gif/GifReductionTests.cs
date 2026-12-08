using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifReductionTests
{
    public static TheoryData<PaletteQuantizer, int> KindsAndEntries()
    {
        var data = new TheoryData<PaletteQuantizer, int>();
        foreach (PaletteQuantizer kind in new[] { PaletteQuantizer.MedianCut, PaletteQuantizer.Wu })
        {
            foreach (int entries in new[] { 256, 16, 2, 1 })
                data.Add(kind, entries);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(KindsAndEntries))]
    public void Each_quantizer_meets_the_entry_count(PaletteQuantizer kind, int entries)
    {
        GifColorCount[] colours = Grid4096();

        GifReduction first = Reduce(kind, colours, entries);
        GifReduction second = Reduce(kind, colours, entries);

        Assert.Equal(entries, first.Count);
        Assert.Equal(first.Count * 3, first.Palette.Length);
        Assert.Equal(colours.Length, first.Assignment.Count);
        foreach (GifColorCount colour in colours)
            Assert.InRange(first.Assignment[colour.Rgb], 0, first.Count - 1);
        Assert.Equal(first.Count, second.Count);
        Assert.Equal(first.Palette, second.Palette);
        foreach (GifColorCount colour in colours)
            Assert.Equal(first.Assignment[colour.Rgb], second.Assignment[colour.Rgb]);
        if (entries == 1)
            Assert.Equal(WeightedMean(colours, rounded: kind == PaletteQuantizer.MedianCut), first.Palette);
    }

    [Theory]
    [InlineData(PaletteQuantizer.MedianCut)]
    [InlineData(PaletteQuantizer.Wu)]
    public void Fewer_colours_than_entries_are_kept(PaletteQuantizer kind)
    {
        // Two pairs share a 5-bit cell, which Wu's histogram alone would merge.
        uint[] rgb =
        [
            0xFF_00_00_00,
            0xFF_01_00_00,
            0xFF_FF_FF_FF,
            0xFF_FE_FF_FF,
            0xFF_80_40_20,
            0xFF_10_20_30,
            0xFF_C0_00_C0,
            0xFF_00_C0_00,
            0xFF_33_66_99,
            0xFF_99_66_33,
        ];
        GifColorCount[] colours = [.. rgb.Select((c, i) => new GifColorCount(c, i + 1))];

        GifReduction reduction = Reduce(kind, colours, 16);

        Assert.Equal(10, reduction.Count);
        Assert.Equal(30, reduction.Palette.Length);
        foreach (uint colour in rgb)
        {
            int entry = reduction.Assignment[colour];
            Assert.Equal((byte)(colour >> 16), reduction.Palette[entry * 3]);
            Assert.Equal((byte)(colour >> 8), reduction.Palette[(entry * 3) + 1]);
            Assert.Equal((byte)colour, reduction.Palette[(entry * 3) + 2]);
        }
    }

    [Fact]
    public void Median_cut_keeps_todays_box_order()
    {
        // The source of GifQuantizerTests.MoreThan255Colours_ReduceToAtMost255_WithASmallMeanError: 1,000 colours once
        // each. The hash is GifQuantizer.Quantize's palette on it, recorded before Reduce existed.
        var colours = new GifColorCount[1000];
        for (int i = 0; i < 1000; i++)
        {
            uint b = (uint)((i % 10) * 28),
                g = (uint)((i / 10 % 10) * 28),
                r = (uint)((i / 100) * 28);
            colours[i] = new GifColorCount(0xFF00_0000 | (r << 16) | (g << 8) | b, 1);
        }

        GifReduction reduction = GifQuantizer.Reduce(colours, 255);

        Assert.Equal(765, reduction.Palette.Length);
        Assert.Equal(
            "8E7765CADD2BD6D99C9C702FD4F396A1ADB18BCB1BBE5DD301A4C2E3567D015C",
            Convert.ToHexString(SHA256.HashData(reduction.Palette))
        );
    }

    [Theory]
    [InlineData(PaletteQuantizer.MedianCut)]
    [InlineData(PaletteQuantizer.Wu)]
    public void A_cancelled_reduction_throws(PaletteQuantizer kind)
    {
        GifColorCount[] colours = Grid4096();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            kind == PaletteQuantizer.Wu
                ? GifWuQuantizer.Reduce(colours, 16, cts.Token)
                : GifQuantizer.Reduce(colours, 16, cts.Token)
        );
    }

    internal static GifReduction Reduce(PaletteQuantizer kind, ReadOnlySpan<GifColorCount> colours, int entries) =>
        kind == PaletteQuantizer.Wu ? GifWuQuantizer.Reduce(colours, entries) : GifQuantizer.Reduce(colours, entries);

    // 16 levels per channel, each in its own 5-bit cell, with uneven counts.
    private static GifColorCount[] Grid4096()
    {
        var colours = new GifColorCount[4096];
        for (int i = 0; i < 4096; i++)
        {
            uint r = (uint)(i >> 8) * 17,
                g = (uint)((i >> 4) & 15) * 17,
                b = (uint)(i & 15) * 17;
            colours[i] = new GifColorCount(0xFF00_0000 | (r << 16) | (g << 8) | b, 1 + (i * 7 % 13));
        }
        return colours;
    }

    // Median cut rounds a box's mean; Wu's gem truncates it.
    private static byte[] WeightedMean(GifColorCount[] colours, bool rounded)
    {
        long r = 0,
            g = 0,
            b = 0,
            n = 0;
        foreach (GifColorCount c in colours)
        {
            r += ((c.Rgb >> 16) & 0xFF) * c.Count;
            g += ((c.Rgb >> 8) & 0xFF) * c.Count;
            b += (c.Rgb & 0xFF) * c.Count;
            n += c.Count;
        }
        long half = rounded ? n : 0;
        return [(byte)(((2 * r) + half) / (2 * n)), (byte)(((2 * g) + half) / (2 * n)), (byte)(((2 * b) + half) / (2 * n))];
    }
}
