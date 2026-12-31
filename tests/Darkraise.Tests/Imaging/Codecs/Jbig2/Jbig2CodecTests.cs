using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// What the codec adds to the document: the format, frames, regions, gray rows, and the order in which a sink is asked.
public sealed class Jbig2CodecTests
{
    private static readonly Jbig2Codec Codec = new();

    // Two pages of 40 by 30 and 23 by 51 pixels.
    private static byte[] TwoPages => Case("pages-interleaved.jb2");

    [Fact]
    public void The_format_is_known_by_its_signature()
    {
        Assert.Equal(("jbig2", "JBIG2"), (Codec.Format.Id, Codec.Format.DisplayName));
        Assert.Equal(["image/jbig2"], Codec.Format.MimeTypes);
        Assert.Equal([".jb2", ".jbig2"], Codec.Format.Extensions);
        Assert.Equal(CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode, Codec.Capabilities);
        Assert.Equal("jbig2", CodecRegistry.CreateDefault().Detect(ByteSource.FromMemory(TwoPages), ".png")?.Id);
        Assert.True(Codec.Sniff([0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.False(Codec.Sniff([0x97, 0x4A, 0x42, 0x32, 0x0D, 0x0A, 0x1A]));
    }

    [Fact]
    public void Identify_describes_the_first_page_and_counts_them_all()
    {
        ImageInfo info = Codec.Identify(ByteSource.FromMemory(TwoPages), DecodeLimits.Default, CancellationToken.None);

        Assert.Equal(("jbig2", 40, 30, 2), (info.FormatId, info.Width, info.Height, info.FrameCount));
        Assert.Equal((PixelFormat.Gray8, 1, 1), (info.PixelFormat, info.BitsPerSample, info.Orientation));
    }

    [Fact]
    public void A_frame_is_a_page_of_its_own_size()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(TwoPages);

        using PixelBuffer second = registry.DecodeToBuffer(source, 1);

        Assert.Equal((23, 51, PixelFormat.Gray8), (second.Width, second.Height, second.Format));
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.DecodeToBuffer(source, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(source, new DecodeRequest { Frame = 2 }, new Recorder(), CancellationToken.None)
        );
    }

    [Fact]
    public void Frames_are_decoded_from_the_page_asked_for()
    {
        using IByteSource source = ByteSource.FromMemory(TwoPages);
        var sink = new Recorder();

        ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest { Frame = 1 }, sink, CancellationToken.None);

        Assert.Equal(["frame 1", "23x51 [0,0 23x51]", "51 rows"], sink.Calls);
        Assert.Equal((40, 30, 2), (info.Width, info.Height, info.FrameCount));
    }

    [Fact]
    public void Black_is_0_and_white_255()
    {
        // MMR: a line of 3 white, 5 black pixels, coded horizontally (001 1000 0011).
        byte[] file = File(PageInformation(0, 1, 9, 2), Generic(1, 1, Region(8, 1, 1, 1, Or), [0b0011_0000, 0b0110_0000]));

        using PixelBuffer page = CodecRegistry.CreateDefault().DecodeToBuffer(ByteSource.FromMemory(file));

        Assert.Equal<byte>([255, 255, 255, 255, 255, 255, 255, 255, 255], page.GetRow(0, 0)[..9].ToArray());
        Assert.Equal<byte>([255, 255, 255, 255, 0, 0, 0, 0, 0], page.GetRow(0, 1)[..9].ToArray());
    }

    // The packed bits are 1101 0010 0101 1110.
    [Theory]
    [InlineData(0, 16, "0000FF00FFFF00FFFF00FF00000000FF")]
    [InlineData(0, 3, "0000FF")]
    [InlineData(3, 9, "00FFFF00FFFF00FF00")]
    [InlineData(8, 8, "FF00FF00000000FF")]
    [InlineData(13, 3, "0000FF")]
    [InlineData(15, 1, "FF")]
    public void A_row_is_expanded_from_any_column(int x, int count, string expected)
    {
        byte[] gray = [.. new byte[count], 0x5A];

        Jbig2Rows.Expand([0b1101_0010, 0b0101_1110], x, gray.AsSpan(0, count));

        Assert.Equal(expected + "5A", Convert.ToHexString(gray));
    }

    // The page is delivered in several bands, and the region begins and ends inside a byte and inside a band.
    [Fact]
    public void A_region_is_the_same_part_of_the_whole_page()
    {
        CodecRegistry registry = CodecRegistry.CreateDefault();
        using IByteSource source = ByteSource.FromMemory(Case("jbig2enc-symbol-pages.jb2"));
        using PixelBuffer whole = registry.DecodeToBuffer(source, 1);
        var region = new RectI(101, 203, 1002, 311);

        using PixelBuffer part = registry.DecodeRegion(source, 1, region);

        Assert.Equal((1200, 560), (whole.Width, whole.Height));
        for (int y = 0; y < region.Height; y++)
        {
            Assert.True(
                whole.GetRow(0, region.Y + y).Slice(region.X, region.Width).SequenceEqual(part.GetRow(0, y)[..region.Width]),
                $"row {y} differs"
            );
        }
    }

    [Fact]
    public void A_region_outside_a_page_is_refused_after_the_pages_before_it()
    {
        using IByteSource source = ByteSource.FromMemory(TwoPages);
        var sink = new Recorder();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.DecodeFrames(source, new DecodeRequest { Region = new RectI(30, 5, 9, 9) }, sink, CancellationToken.None)
        );

        Assert.Equal(["frame 0", "40x30 [30,5 9x9]", "9 rows"], sink.Calls);
    }

    [Fact]
    public void A_sink_that_declines_a_page_ends_the_decode()
    {
        using IByteSource source = ByteSource.FromMemory(TwoPages);
        var sink = new Recorder { Pages = 1 };

        ImageInfo info = Codec.DecodeFrames(source, new DecodeRequest(), sink, CancellationToken.None);

        Assert.Equal(["frame 0", "40x30 [0,0 40x30]", "30 rows", "frame 1"], sink.Calls);
        Assert.Equal(2, info.FrameCount);
    }

    // The second page's region ends inside its data, which only decoding shows.
    [Fact]
    public void A_damaged_page_delivers_nothing_and_the_one_before_it_everything()
    {
        byte[] file = File(
            PageInformation(0, 1, 8, 1),
            Generic(1, 1, Region(8, 1, 0, 0, Or), [0b0011_0000, 0b0110_0000]),
            PageInformation(2, 2, 8, 4),
            Generic(3, 2, Region(8, 4, 0, 0, Or), [0b0011_0000, 0b0110_0000])
        );
        var sink = new Recorder();

        Assert.Throws<MalformedFileException>(() =>
            Codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), sink, CancellationToken.None)
        );

        Assert.Equal(["frame 0", "8x1 [0,0 8x1]", "1 rows", "frame 1"], sink.Calls);
    }

    [Fact]
    public void Encoding_is_not_supported()
    {
        Assert.Empty(Codec.EncodeFormats);
        Assert.Throws<NotSupportedException>(() =>
            Codec.Encode([], new MemoryStream(), new EncoderOptions(), CancellationToken.None)
        );
    }

    private sealed class Recorder : IFrameSink, IPixelSink
    {
        public List<string> Calls { get; } = [];

        public int Pages { get; init; } = int.MaxValue;

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Calls.Add($"frame {index}");
            return index < Pages ? this : null;
        }

        public void Begin(ImageHeader header)
        {
            RectI extent = header.Extent;
            Calls.Add($"{header.Size.Width}x{header.Size.Height} [{extent.X},{extent.Y} {extent.Width}x{extent.Height}]");
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            Calls.Add($"{rowCount} rows");
    }
}
