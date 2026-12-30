using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D2a and D6: a region is in the coordinates of the page decoded. CodecRegistry.DecodeRegion checks frame 0's region
// against frame 0's size and leaves a later page's to the codec, whose refusal reaches the caller as itself; the
// codec's DecodeFrames crops every page to the region and fails on a page the region misses.
public sealed class TiffRegionTests
{
    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_region_of_a_larger_later_page_decodes_through_the_registry()
    {
        using IByteSource source = ByteSource.FromMemory(Pages((2, 2), (6, 5)));

        using PixelBuffer region = Registry.DecodeRegion(source, 1, new RectI(3, 2, 3, 3), cancellationToken: Ct);

        Assert.Equal((3, 3), (region.Width, region.Height));
        for (int y = 0; y < 3; y++)
            Assert.Equal(Row(6, 2 + y)[3..6], region.GetRow(0, y)[..3].ToArray());
    }

    [Theory]
    [InlineData(1, 1, 2, 2)]
    [InlineData(3, 3, 1, 1)]
    public void A_region_outside_a_later_page_is_refused_as_out_of_range(int x, int y, int width, int height)
    {
        using IByteSource source = ByteSource.FromMemory(Pages((6, 5), (2, 2)));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Registry.DecodeRegion(source, 1, new RectI(x, y, width, height), cancellationToken: Ct)
        );
    }

    [Fact]
    public void Frame_zero_regions_are_checked_against_its_size_by_the_registry()
    {
        using IByteSource source = ByteSource.FromMemory(Pages((6, 5), (8, 8)));

        var refused = Assert.Throws<ArgumentOutOfRangeException>(() =>
            Registry.DecodeRegion(source, 0, new RectI(0, 0, 7, 1), cancellationToken: Ct)
        );

        Assert.Equal("region", refused.ParamName);
    }

    [Fact]
    public void DecodeFrames_crops_each_page_to_the_region_and_fails_on_a_page_it_misses()
    {
        using IByteSource source = ByteSource.FromMemory(Pages((4, 3), (5, 2), (2, 1)));
        var frames = new TiffFrameTests.Frames();

        new TiffCodec().DecodeFrames(source, new DecodeRequest { Region = new RectI(1, 0, 3, 2) }, frames, Ct);

        Assert.Equal(
            [new RectI(1, 0, 3, 2), new RectI(1, 0, 3, 2), new RectI(1, 0, 1, 1)],
            frames.Sinks.Select(s => s.Header!.Extent)
        );
        Assert.Equal([.. Row(4, 0)[1..4], .. Row(4, 1)[1..4]], frames.Sinks[0].Pixels);
        Assert.Equal([.. Row(5, 0)[1..4], .. Row(5, 1)[1..4]], frames.Sinks[1].Pixels);
        Assert.Equal(Row(2, 0)[1..2], frames.Sinks[2].Pixels);

        frames = new TiffFrameTests.Frames();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TiffCodec().DecodeFrames(source, new DecodeRequest { Region = new RectI(3, 1, 2, 2) }, frames, Ct)
        );
        Assert.Equal([new RectI(3, 1, 1, 2), new RectI(3, 1, 2, 1)], frames.Sinks.Select(s => s.Header!.Extent));
    }

    // Gray pages of the sizes given, each pixel (x, y) of a page width w holding x + 10 y + 100 w.
    private static byte[] Pages(params (int Width, int Height)[] sizes)
    {
        var tiff = new TiffTestFile();
        foreach ((int width, int height) in sizes)
            tiff.Add(tiff.Page(width, height)).Strip([.. Enumerable.Range(0, height).SelectMany(y => Row(width, y))]);
        return tiff.Build();
    }

    private static byte[] Row(int width, int y) =>
        [.. Enumerable.Range(0, width).Select(x => (byte)(x + (10 * y) + (100 * width)))];
}
