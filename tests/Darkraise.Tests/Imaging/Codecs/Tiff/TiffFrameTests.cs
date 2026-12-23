using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// D2's pages as frames: DecodeFrames delivers each page as Decode delivers it alone, at its own size, format,
// orientation and ICC profile and with a zero delay, and charges the pages it delivers together (D14).
public sealed class TiffFrameTests
{
    private static readonly TiffCodec Codec = new();

    private static readonly byte[] Gray8 = [.. Enumerable.Range(0, 12).Select(i => (byte)(i * 20))];

    private static readonly byte[] Gray16 = [.. Enumerable.Range(0, 10).SelectMany(i => (byte[])[(byte)(i * 7), (byte)i])];

    private static readonly byte[] Rgb8 = [1, 2, 3, 4, 5, 6];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Every_page_is_delivered_at_its_own_size_and_format_as_Decode_delivers_it()
    {
        using IByteSource source = ByteSource.FromMemory(ThreePages());
        var frames = new Frames();

        ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest(), frames, Ct);

        Assert.Equal([0, 1, 2], frames.Asked);
        Assert.All(frames.Delays, delay => Assert.Equal(TimeSpan.Zero, delay));
        Assert.Equal([new SizeI(4, 3), new SizeI(5, 2), new SizeI(2, 1)], frames.Sinks.Select(s => s.Size));
        Assert.Equal([PixelFormat.Gray8, PixelFormat.Gray16, PixelFormat.Rgb8], frames.Sinks.Select(s => s.Header!.Format));
        Assert.Equal([Gray8, Gray16, Rgb8], frames.Sinks.Select(s => s.Pixels));
        Assert.Equal((4, 3, 3), (info.Width, info.Height, info.FrameCount));
        Assert.Null(info.Animation);
        for (int n = 0; n < 3; n++)
        {
            var single = new MemoryPixelSink();
            ImageInfo described = Codec.Decode(source, new DecodeRequest { Frame = n }, single, Ct);
            Assert.Equal((4, 3, 3), (described.Width, described.Height, described.FrameCount));
            Assert.Equal(frames.Sinks[n].Header, single.Header);
            Assert.Equal(frames.Sinks[n].Pixels, single.Pixels);
        }
    }

    [Fact]
    public void DecodeFrames_starts_at_the_requested_page_and_a_declined_page_ends_it()
    {
        using IByteSource source = ByteSource.FromMemory(ThreePages());
        var frames = new Frames { DeclineAt = 2 };

        Codec.DecodeFrames(source, new DecodeRequest { Frame = 1 }, frames, Ct);

        Assert.Equal([1, 2], frames.Asked);
        Assert.Equal(Gray16, Assert.Single(frames.Sinks).Pixels);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest { Frame = 3 }, new Frames(), Ct)
        );
    }

    [Fact]
    public void The_pages_delivered_are_charged_together_against_MaxDecompressedBytes()
    {
        // Each page decompresses to what it delivers, and 16 bytes locate its one strip: 28, 36 and 22 bytes.
        using IByteSource source = ByteSource.FromMemory(ThreePages());
        Codec.DecodeFrames(
            source,
            new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = 86 } },
            new Frames(),
            Ct
        );

        var frames = new Frames();
        var limits = new DecodeLimits { MaxDecompressedBytes = 85 };
        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest { Limits = limits }, frames, Ct)
        );

        Assert.Contains("TIFF page 2", refused.Message, StringComparison.Ordinal);
        Assert.Contains("after 64 bytes of the pages before it", refused.Message, StringComparison.Ordinal);
        Assert.Equal([0, 1], frames.Asked);
        Codec.Decode(source, new DecodeRequest { Frame = 2, Limits = limits }, new MemoryPixelSink(), Ct);
    }

    [Fact]
    public void A_refused_later_page_fails_DecodeFrames_after_the_pages_before_it()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 3)).Strip(Gray8);
        tiff.Add(tiff.Page(2, 2)).Remove(259).Short(259, 6);
        using IByteSource source = ByteSource.FromMemory(tiff.Build());
        var frames = new Frames();

        var refused = Assert.Throws<UnsupportedFormatException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest(), frames, Ct)
        );

        Assert.Contains("TIFF page 1: Compression 6", refused.Message, StringComparison.Ordinal);
        Assert.Equal(Gray8, Assert.Single(frames.Sinks).Pixels);
        Assert.Equal(2, Codec.Identify(source, DecodeLimits.Default, Ct).FrameCount);
    }

    [Fact]
    public void Each_page_header_carries_its_own_profile_and_orientation()
    {
        byte[] profile = [.. Enumerable.Range(0, 300).Select(i => (byte)i)];
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 3));
        tiff.Add(tiff.Page(2, 2)).Short(274, 6).Bytes(34675, 7, profile);
        using IByteSource source = ByteSource.FromMemory(tiff.Build());
        var frames = new Frames();

        ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest(), frames, Ct);

        Assert.Equal((null, 1), (frames.Sinks[0].Header!.IccProfile, frames.Sinks[0].Header!.Orientation));
        Assert.Equal(profile, frames.Sinks[1].Header!.IccProfile);
        Assert.Equal(6, frames.Sinks[1].Header!.Orientation);
        Assert.Equal((null, 1), (info.IccProfile, info.Orientation));
    }

    [Fact]
    public void Later_pages_profiles_count_against_MaxInputBytes_with_the_strips()
    {
        // Reads in order: page 0's strip (4 bytes), then for pages 1 and 2 a 4,000-byte profile and a strip.
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(2, 2));
        tiff.Add(tiff.Page(2, 2)).Bytes(34675, 7, new byte[4000]);
        tiff.Add(tiff.Page(2, 2)).Bytes(34675, 7, new byte[4000]);
        using IByteSource source = ByteSource.FromMemory(tiff.Build());
        var frames = new Frames();
        Codec.DecodeFrames(source, new DecodeRequest { Limits = new DecodeLimits { MaxInputBytes = 8_012 } }, frames, Ct);
        Assert.Equal(3, frames.Sinks.Count);

        frames = new Frames();
        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest { Limits = new DecodeLimits { MaxInputBytes = 8_007 } }, frames, Ct)
        );

        Assert.Contains("ICC profile", refused.Message, StringComparison.Ordinal);
        Assert.Contains("MaxInputBytes", refused.Message, StringComparison.Ordinal);
        Assert.Equal([0, 1], frames.Asked);
    }

    [Fact]
    public void A_colour_map_later_pages_share_counts_against_MaxInputBytes_each_time_it_is_read()
    {
        // Page 0's 393,216-byte map is read with its description, uncharged; each later page reads it again, and with
        // the 2-byte strips the third read passes 1,000,000 bytes.
        using IByteSource source = ByteSource.FromMemory(SharedColorMap(pages: 4));
        var frames = new Frames();
        Codec.DecodeFrames(source, new DecodeRequest(), frames, Ct);
        Assert.Equal(4, frames.Sinks.Count);

        frames = new Frames();
        var refused = Assert.Throws<ImageLimitExceededException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest { Limits = new DecodeLimits { MaxInputBytes = 1_000_000 } }, frames, Ct)
        );

        Assert.Contains("TIFF page 3, ColorMap", refused.Message, StringComparison.Ordinal);
        Assert.Contains("MaxInputBytes", refused.Message, StringComparison.Ordinal);
        Assert.Equal([0, 1, 2], frames.Asked);
    }

    [Fact]
    public void Cancellation_is_checked_before_each_later_page_is_read()
    {
        using IByteSource source = ByteSource.FromMemory(ThreePages());
        var directories = new List<long>();
        TiffCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == TiffCheckpoint.Directory)
                directories.Add(value);
        };
        try
        {
            Codec.DecodeFrames(source, new DecodeRequest(), new Frames(), Ct);
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        // The walk's three directories, then the two later pages as they are read for decoding.
        Assert.Equal([0L, 1L, 2L, 1L, 2L], directories);

        // Cancelled at page 1's only band: page 2 is not begun.
        using var cancellation = new CancellationTokenSource();
        int bands = 0;
        TiffCheckpoints.Hook = (checkpoint, _) =>
        {
            if (checkpoint == TiffCheckpoint.Band && ++bands == 2)
                cancellation.Cancel();
        };
        var frames = new Frames();
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Codec.DecodeFrames(source, new DecodeRequest(), frames, cancellation.Token)
            );
        }
        finally
        {
            TiffCheckpoints.Hook = null;
        }

        Assert.Equal([0, 1], frames.Asked);
    }

    // pages 1x1 palette pages of 16 bits; each after the first names the first one's ColorMap.
    private static byte[] SharedColorMap(int pages)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory first = tiff.Add(tiff.Page(1, 1, bitsPerSample: 16, photometric: 3).Short(320, new int[3 << 16]));
        byte[] alone = tiff.Build();
        uint map = BinaryPrimitives.ReadUInt32LittleEndian(alone.AsSpan(first.Offset + 2 + ((first.Entries.Count - 1) * 12) + 8));
        for (int i = 1; i < pages; i++)
            tiff.Add(tiff.Page(1, 1, bitsPerSample: 16, photometric: 3).Raw(320, 3, 3 << 16, map));
        return tiff.Build();
    }

    // Three pages of one strip each: 4x3 gray, 5x2 16-bit gray and 2x1 RGB.
    internal static byte[] ThreePages()
    {
        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(4, 3)).Strip(Gray8);
        tiff.Add(tiff.Page(5, 2, bitsPerSample: 16)).Strip(Gray16);
        tiff.Add(tiff.Page(2, 1, samples: 3, photometric: 2)).Strip(Rgb8);
        return tiff.Build();
    }

    internal sealed class Frames : IFrameSink
    {
        public List<MemoryPixelSink> Sinks { get; } = [];

        public List<int> Asked { get; } = [];

        public List<TimeSpan> Delays { get; } = [];

        public int DeclineAt { get; init; } = -1;

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Asked.Add(index);
            if (index == DeclineAt)
                return null;
            Delays.Add(delay);
            Sinks.Add(new MemoryPixelSink());
            return Sinks[^1];
        }
    }
}
