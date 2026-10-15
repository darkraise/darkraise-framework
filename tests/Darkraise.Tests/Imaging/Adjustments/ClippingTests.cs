using Darkraise.Imaging.Adjustments;
using Xunit;

namespace Darkraise.Imaging.Tests.Adjustments;

public sealed class ClippingTests
{
    private static int[] Bins(params (int Bin, int Count)[] counts)
    {
        var bins = new int[256];
        foreach (var (bin, count) in counts)
            bins[bin] += count;
        return bins;
    }

    private static byte[] Row(params (byte B, byte G, byte R, byte A)[] pixels)
    {
        var bytes = new byte[pixels.Length * 4];
        for (int i = 0; i < pixels.Length; i++)
        {
            bytes[i * 4] = pixels[i].B;
            bytes[(i * 4) + 1] = pixels[i].G;
            bytes[(i * 4) + 2] = pixels[i].R;
            bytes[(i * 4) + 3] = pixels[i].A;
        }
        return bytes;
    }

    [Fact]
    public void TheDefaultLimitsAreTheStrictEnds()
    {
        Assert.Equal(new ClippingLimits(0, 255), ClippingLimits.Default);
    }

    [Fact]
    public void Stats_AtTheDefaultLimits_CountOnlyTheEndBinsOfEachChannel()
    {
        var r = Bins((0, 10), (1, 5), (128, 48), (254, 7), (255, 30));
        var g = Bins((0, 20), (128, 80));
        var b = Bins((100, 60), (255, 40));

        var stats = ClippingStats.From(r, g, b, 100, ClippingLimits.Default);

        Assert.Equal(0.10, stats.ShadowR, 9);
        Assert.Equal(0.30, stats.HighlightR, 9);
        Assert.Equal(0.20, stats.ShadowG, 9);
        Assert.Equal(0.00, stats.HighlightG, 9);
        Assert.Equal(0.00, stats.ShadowB, 9);
        Assert.Equal(0.40, stats.HighlightB, 9);
    }

    [Fact]
    public void Stats_WithWiderLimits_IncludeEveryBinAtAndBeyondThem()
    {
        var r = Bins((3, 10), (5, 10), (6, 10), (128, 40), (249, 10), (250, 10), (255, 10));
        var flat = Bins((128, 100));

        var stats = ClippingStats.From(r, flat, flat, 100, new ClippingLimits(5, 250));

        Assert.Equal(0.20, stats.ShadowR, 9);
        Assert.Equal(0.20, stats.HighlightR, 9);
        Assert.Equal(0.00, stats.ShadowG, 9);
        Assert.Equal(0.00, stats.HighlightB, 9);
    }

    [Fact]
    public void Stats_OfAnEmptyFrame_AreZero()
    {
        var empty = new int[256];

        Assert.Equal(default, ClippingStats.From(empty, empty, empty, 0, ClippingLimits.Default));
    }

    [Fact]
    public void Stats_RefuseAChannelWithoutTwoHundredFiftySixBins()
    {
        var bins = new int[256];

        Assert.Throws<ArgumentException>(() => ClippingStats.From(new int[255], bins, bins, 1, ClippingLimits.Default));
        Assert.Throws<ArgumentException>(() => ClippingStats.From(bins, bins, new int[257], 1, ClippingLimits.Default));
    }

    [Fact]
    public void Stats_RefuseANegativePixelCount()
    {
        var bins = new int[256];

        Assert.Throws<ArgumentOutOfRangeException>(() => ClippingStats.From(bins, bins, bins, -1, ClippingLimits.Default));
    }

    public static TheoryData<byte, byte, byte, byte> EndsPerChannel() =>
        new()
        {
            { 255, 128, 128, ClippingMask.HighR },
            { 128, 255, 128, ClippingMask.HighG },
            { 128, 128, 255, ClippingMask.HighB },
            { 0, 128, 128, ClippingMask.LowR },
            { 128, 0, 128, ClippingMask.LowG },
            { 128, 128, 0, ClippingMask.LowB },
            { 254, 1, 128, 0 },
            { 255, 255, 255, (byte)(ClippingMask.HighR | ClippingMask.HighG | ClippingMask.HighB) },
            { 0, 0, 0, (byte)(ClippingMask.LowR | ClippingMask.LowG | ClippingMask.LowB) },
            { 255, 0, 128, (byte)(ClippingMask.HighR | ClippingMask.LowG) },
        };

    [Theory]
    [MemberData(nameof(EndsPerChannel))]
    public void Mask_AtTheDefaultLimits_FlagsEachChannelAtBothEnds(byte r, byte g, byte b, byte expected)
    {
        var flags = new byte[1];

        ClippingMask.Compute(Row((b, g, r, 255)), 4, 1, 1, ClippingLimits.Default, flags);

        Assert.Equal(expected, flags[0]);
    }

    [Fact]
    public void Mask_WithCustomLimits_FlagsAtAndBeyondThem()
    {
        var pixels = Row((128, 128, 245, 255), (128, 128, 244, 255), (128, 128, 10, 255), (128, 128, 11, 255));
        var flags = new byte[4];

        ClippingMask.Compute(pixels, 16, 4, 1, new ClippingLimits(10, 245), flags);

        Assert.Equal([ClippingMask.HighR, (byte)0, ClippingMask.LowR, (byte)0], flags);
    }

    [Fact]
    public void Mask_LeavesTransparentPixelsUnflagged()
    {
        var flags = new byte[] { 99, 99 };

        ClippingMask.Compute(Row((0, 0, 0, 0), (255, 255, 255, 0)), 8, 2, 1, ClippingLimits.Default, flags);

        Assert.Equal([(byte)0, (byte)0], flags);
    }

    [Fact]
    public void Mask_ReadsRowsByStride_AndPacksTheFlagsTightly()
    {
        // Two pixels per row and a stride of three pixels: the padding pixel is opaque white, which would flag
        // all three highs if it were read.
        var pixels = new byte[3 * 4 * 2];
        Row((128, 128, 255, 255), (128, 128, 128, 255), (255, 255, 255, 255)).CopyTo(pixels, 0);
        Row((128, 128, 128, 255), (0, 128, 128, 255), (255, 255, 255, 255)).CopyTo(pixels, 12);
        var flags = new byte[4];

        ClippingMask.Compute(pixels, 12, 2, 2, ClippingLimits.Default, flags);

        Assert.Equal([ClippingMask.HighR, (byte)0, (byte)0, ClippingMask.LowB], flags);
    }

    [Fact]
    public void Mask_RefusesTooFewFlagBytes()
    {
        Assert.Throws<ArgumentException>(() =>
            ClippingMask.Compute(Row((1, 1, 1, 255), (1, 1, 1, 255)), 8, 2, 1, ClippingLimits.Default, new byte[1])
        );
    }

    [Fact]
    public void Mask_RefusesAStrideNarrowerThanARow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ClippingMask.Compute(Row((1, 1, 1, 255), (1, 1, 1, 255)), 4, 2, 1, ClippingLimits.Default, new byte[2])
        );
    }
}
