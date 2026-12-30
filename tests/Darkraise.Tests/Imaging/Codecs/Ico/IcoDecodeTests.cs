using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs.Ico;

// Decoding the images of icon and cursor files: the alpha a bitmap entry takes from its AND mask or its stored
// alpha, PNG entries, the frames best first at their own sizes, regions, the recovery rule and the byte limit.
// List I is the record in tools/conformance/simple_lists.json. Pixels are B, G, R, A.
public sealed class IcoDecodeTests
{
    private const string Truncated = "ico.truncated";
    private const int HeaderBytes = IcoFiles.BitmapHeaderBytes;

    private static readonly IcoCodec Ico = new();
    private static readonly CurCodec Cur = new();

    // In directory order; the frames come in the reverse order, the PNG entry first.
    private static readonly IcoFiles.Image[] SetImages =
    [
        IcoFiles.Bitmap(16, 16, 32),
        IcoFiles.Bitmap(32, 32, 32),
        IcoFiles.Bitmap(48, 48, 8),
        IcoFiles.Png(256, 256),
    ];

    private static readonly byte[] Set = IcoFiles.Icon(SetImages);

    private sealed class Frames : IFrameSink
    {
        public List<MemoryPixelSink> Sinks { get; } = [];

        public List<int> Indices { get; } = [];

        public List<TimeSpan> Delays { get; } = [];

        public int StopAt { get; init; } = -1;

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            if (index == StopAt)
                return null;
            Indices.Add(index);
            Delays.Add(delay);
            Sinks.Add(new MemoryPixelSink());
            return Sinks[^1];
        }
    }

    private sealed class CancellingSink(CancellationTokenSource cancellation) : IPixelSink
    {
        public int RowsWritten { get; private set; }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            RowsWritten += rowCount;
            cancellation.Cancel();
        }
    }

    [Fact]
    public void A_region_of_a_frame_wider_than_frame_0_decodes_through_the_registry()
    {
        // Frame 0 is the 32x32 image: it has more pixels than the 48x16 one.
        byte[] icon = IcoFiles.Icon(
            IcoFiles.Bitmap(32, 32, 32, (x, y) => 0xFF000000u | (uint)((x * 7) + y)),
            IcoFiles.Bitmap(48, 16, 32, (x, y) => 0xFF000000u | (uint)((x << 8) + y))
        );
        using IByteSource source = ByteSource.FromMemory(icon);
        var registry = CodecRegistry.CreateDefault();
        var inside = new RectI(8, 4, 40, 8);

        using var region = registry.DecodeRegion(source, 1, inside, cancellationToken: default);

        byte[] expected = Crop(Decode(icon, frame: 1).Sink, inside);
        var actual = new byte[expected.Length];
        for (int y = 0; y < inside.Height; y++)
            region.GetRow(0, y)[..(inside.Width * 4)].CopyTo(actual.AsSpan(y * inside.Width * 4));
        Assert.Equal(expected, actual);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            registry.DecodeRegion(source, 1, new RectI(0, 0, 8, 20), cancellationToken: default)
        );
    }

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(
        byte[] file,
        int frame = 0,
        RectI? region = null,
        DecodeLimits? limits = null,
        IImageCodec? codec = null
    )
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var sink = new MemoryPixelSink();
        var request = new DecodeRequest
        {
            Frame = frame,
            Region = region,
            Limits = limits ?? DecodeLimits.Default,
        };
        return ((codec ?? Ico).Decode(source, request, sink, default), sink);
    }

    private static ImageInfo DecodeFrames(
        byte[] file,
        Frames frames,
        int frame = 0,
        RectI? region = null,
        DecodeLimits? limits = null,
        IImageCodec? codec = null
    )
    {
        using IByteSource source = ByteSource.FromMemory(file);
        var request = new DecodeRequest
        {
            Frame = frame,
            Region = region,
            Limits = limits ?? DecodeLimits.Default,
        };
        return (codec ?? Ico).DecodeFrames(source, request, frames, default);
    }

    private static byte[] Crop(MemoryPixelSink full, RectI region)
    {
        var pixels = new byte[region.Width * region.Height * 4];
        int stride = full.Size.Width * 4;
        for (int y = 0; y < region.Height; y++)
            full.Pixels.AsSpan(((region.Y + y) * stride) + (region.X * 4), region.Width * 4)
                .CopyTo(pixels.AsSpan(y * region.Width * 4));
        return pixels;
    }

    private static byte[] Row(MemoryPixelSink sink, int y) => Crop(sink, new RectI(0, y, sink.Size.Width, 1));

    // The 24-bit value BmpFixture stores for a pixel, as the B, G, R, A the decoder delivers for it.
    private static byte[] Bgr(uint value, byte alpha) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), alpha];

    private static uint Colour(int x, int y) => (uint)(0x102030 + (x * 0x030507) + (y * 0x110D0B));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(24)]
    public void The_mask_gives_alpha_below_32_bits(int bits)
    {
        // Every pixel is red: palette entry 1, the 5-5-5 word whose red field is full, or the 24-bit value. The
        // stored mask rows are 10 then 01, bottom row first.
        uint red = bits switch
        {
            <= 8 => 1,
            16 => 0x7C00,
            _ => 0xFF0000,
        };
        IcoFiles.Image image = IcoFiles.Bitmap(2, 2, bits, (_, _) => red, (x, y) => x != y);
        if (bits <= 8)
            new byte[] { 0x00, 0x00, 0xFF, 0x00 }.CopyTo(image.Payload, HeaderBytes + 4);

        (ImageInfo info, MemoryPixelSink sink) = Decode(IcoFiles.Icon(image));

        Assert.Empty(info.Warnings);
        Assert.Equal(new SizeI(2, 2), sink.Size);
        Assert.Equal(PixelFormat.Bgra8, sink.Header!.Format);
        // A masked pixel keeps its colour, as the reference's pixels do.
        Assert.Equal([0x00, 0x00, 0xFF, 0xFF, 0x00, 0x00, 0xFF, 0x00], Row(sink, 0));
        Assert.Equal([0x00, 0x00, 0xFF, 0x00, 0x00, 0x00, 0xFF, 0xFF], Row(sink, 1));
    }

    [Fact]
    public void Stored_alpha_wins_at_32_bits_unless_it_is_all_zero()
    {
        // Stored alphas 80 and 00 under mask bits 1 and 1: the mask is not read.
        byte[] stored = IcoFiles.Icon(IcoFiles.Bitmap(2, 1, 32, (x, _) => x == 0 ? 0x80112233 : 0x00445566, (_, _) => true));
        (ImageInfo info, MemoryPixelSink sink) = Decode(stored);
        Assert.Empty(info.Warnings);
        Assert.Equal([0x33, 0x22, 0x11, 0x80, 0x66, 0x55, 0x44, 0x00], sink.Pixels);

        // Every stored alpha is 0: mask bits 0 and 1 give 255 and 0.
        byte[] masked = IcoFiles.Icon(IcoFiles.Bitmap(2, 1, 32, (x, _) => x == 0 ? 0x00112233u : 0x00445566, (x, _) => x == 1));
        (info, sink) = Decode(masked);
        Assert.Empty(info.Warnings);
        Assert.Equal([0x33, 0x22, 0x11, 0xFF, 0x66, 0x55, 0x44, 0x00], sink.Pixels);
    }

    [Fact]
    public void A_missing_mask_is_opaque()
    {
        // Four colour rows of 12 bytes, and none of the mask, which would hide every pixel.
        IcoFiles.Image image = IcoFiles.Bitmap(4, 4, 24, (x, y) => Colour(x, y), (_, _) => true).CutTo(HeaderBytes + (4 * 12));

        (ImageInfo info, MemoryPixelSink sink) = Decode(IcoFiles.Icon(image));

        Assert.Equal(Truncated, Assert.Single(info.Warnings).Code);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
            Assert.Equal(Bgr(Colour(x, y), 255), sink.Pixel8At(x, y));
    }

    [Fact]
    public void A_short_mask_is_opaque_where_it_is_missing()
    {
        // 9x6 at 8 bits: the colour rows and the mask rows of image rows 5 and 4, in that order. Every mask bit held
        // is set, so those two rows are transparent and the four above them, whose mask rows are missing, opaque.
        byte[] payload = IcoFiles.BitmapPayload(9, 6, 8, (x, y) => (uint)((x + (3 * y)) % 200), (_, _) => true);
        int held = HeaderBytes + (256 * 4) + (6 * 12) + (2 * 4);
        byte[] file = IcoFiles.Icon(new IcoFiles.Image(payload, 9, 6, 1, 8).CutTo(held));

        (ImageInfo info, MemoryPixelSink sink) = Decode(file);

        Assert.Equal(Truncated, Assert.Single(info.Warnings).Code);
        for (int y = 0; y < 6; y++)
        for (int x = 0; x < 9; x++)
        {
            // BmpFixture's palette: entry i is B 29i + 3, G 53i + 7, R 97i + 1.
            int index = (x + (3 * y)) % 200;
            byte[] expected =
            [
                (byte)((index * 29) + 3),
                (byte)((index * 53) + 7),
                (byte)((index * 97) + 1),
                (byte)(y < 4 ? 255 : 0),
            ];
            Assert.Equal(expected, sink.Pixel8At(x, y));
        }
    }

    [Fact]
    public void A_mask_row_cut_inside_its_bytes_is_opaque_from_there()
    {
        // 12x1 at 24 bits: 36 colour bytes and the first of the mask row's two bytes, FF. Pixels 0 to 7 have their
        // mask bit, pixels 8 to 11 do not.
        IcoFiles.Image image = IcoFiles.Bitmap(12, 1, 24, (x, _) => Colour(x, 0), (_, _) => true).CutTo(HeaderBytes + 36 + 1);

        (ImageInfo info, MemoryPixelSink sink) = Decode(IcoFiles.Icon(image));

        Assert.Equal(Truncated, Assert.Single(info.Warnings).Code);
        for (int x = 0; x < 12; x++)
            Assert.Equal(Bgr(Colour(x, 0), (byte)(x < 8 ? 0 : 255)), sink.Pixel8At(x, 0));
    }

    [Fact]
    public void A_cut_entry_keeps_its_rows()
    {
        // Two stored rows, which are image rows 3 and 2; the mask would hide them and is not there.
        IcoFiles.Image image = IcoFiles.Bitmap(4, 4, 24, (x, y) => Colour(x, y), (_, _) => true).CutTo(HeaderBytes + (2 * 12));
        byte[] file = IcoFiles.Icon(image);

        (ImageInfo info, MemoryPixelSink sink) = Decode(file);

        Assert.Equal(1, info.FrameCount);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.Contains("entry 0", warning.Message, StringComparison.Ordinal);
        Assert.Contains($"at byte {file.Length}", warning.Message, StringComparison.Ordinal);
        for (int y = 0; y < 4; y++)
        for (int x = 0; x < 4; x++)
            Assert.Equal(y < 2 ? [0, 0, 0, 0] : Bgr(Colour(x, y), 255), sink.Pixel8At(x, y));
    }

    [Fact]
    public void A_cut_row_keeps_its_whole_pixels()
    {
        // 4x2 at 24 bits: the bottom row, then seven bytes of the top row, which hold its first two pixels whole.
        IcoFiles.Image image = IcoFiles.Bitmap(4, 2, 24, (x, y) => Colour(x, y), (_, _) => true).CutTo(HeaderBytes + 12 + 7);

        (ImageInfo info, MemoryPixelSink sink) = Decode(IcoFiles.Icon(image));

        Assert.Equal(Truncated, Assert.Single(info.Warnings).Code);
        for (int x = 0; x < 4; x++)
        {
            Assert.Equal(x < 2 ? Bgr(Colour(x, 0), 255) : [0, 0, 0, 0], sink.Pixel8At(x, 0));
            Assert.Equal(Bgr(Colour(x, 1), 255), sink.Pixel8At(x, 1));
        }
    }

    [Fact]
    public void A_cut_32_bit_entry_reads_only_the_alpha_it_holds()
    {
        // 2x2 at 32 bits with every stored alpha 0, cut after the bottom row: the mask decides, it is missing, so
        // the bottom row is opaque; the top row is after the damage.
        IcoFiles.Image zero = IcoFiles.Bitmap(2, 2, 32, (x, y) => Colour(x, y), (_, _) => true).CutTo(HeaderBytes + 8);
        (ImageInfo info, MemoryPixelSink sink) = Decode(IcoFiles.Icon(zero));
        Assert.Equal(Truncated, Assert.Single(info.Warnings).Code);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0], Row(sink, 0));
        Assert.Equal([.. Bgr(Colour(0, 1), 255), .. Bgr(Colour(1, 1), 255)], Row(sink, 1));

        // The same cut with a stored alpha in the row held: the stored alphas stand.
        IcoFiles.Image stored = IcoFiles
            .Bitmap(2, 2, 32, (x, y) => Colour(x, y) | (x == 0 ? 0x40000000u : 0), (_, _) => false)
            .CutTo(HeaderBytes + 8);
        (_, sink) = Decode(IcoFiles.Icon(stored));
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0], Row(sink, 0));
        Assert.Equal([.. Bgr(Colour(0, 1), 0x40), .. Bgr(Colour(1, 1), 0)], Row(sink, 1));
    }

    [Fact]
    public void A_palette_index_past_the_colour_count_is_opaque_black()
    {
        // 2x1 at 8 bits with a palette of two colours and the indices 1 and 5.
        byte[] header = IcoFiles.BitmapHeader(2, 2, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(32), 2);
        byte[] payload = [.. header, 1, 2, 3, 0, 4, 5, 6, 0, 1, 5, 0, 0, 0, 0, 0, 0];

        (ImageInfo info, MemoryPixelSink sink) = Decode(IcoFiles.Icon(new IcoFiles.Image(payload, 2, 1, 1, 8)));

        Assert.Empty(info.Warnings);
        Assert.Equal([4, 5, 6, 255, 0, 0, 0, 255], sink.Pixels);
    }

    [Fact]
    public void Png_entries_decode_through_PngCodec()
    {
        // IcoFiles.Png stores each value as R, G, B, A.
        static uint Rgba(int x, int y) => (uint)(0x80402010 + (x * 0x11070503) + (y * 0x0D0B0907));
        byte[] file = IcoFiles.Icon(IcoFiles.Png(3, 2, Rgba));

        (ImageInfo info, MemoryPixelSink sink) = Decode(file);

        Assert.Empty(info.Warnings);
        Assert.Equal(new SizeI(3, 2), sink.Size);
        Assert.Equal(PixelFormat.Bgra8, sink.Header!.Format);
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 3; x++)
        {
            uint value = Rgba(x, y);
            Assert.Equal([(byte)(value >> 16), (byte)(value >> 8), (byte)value, (byte)(value >> 24)], sink.Pixel8At(x, y));
        }
    }

    [Fact]
    public void Frames_come_best_first_at_their_own_sizes()
    {
        var frames = new Frames();
        ImageInfo info = DecodeFrames(Set, frames);

        Assert.Equal(4, info.FrameCount);
        Assert.Null(info.Animation);
        Assert.Equal((256, 256), (info.Width, info.Height));
        Assert.Equal([0, 1, 2, 3], frames.Indices);
        Assert.All(frames.Delays, delay => Assert.Equal(TimeSpan.Zero, delay));
        Assert.Equal([256, 48, 32, 16], frames.Sinks.Select(sink => sink.Size.Width));
        Assert.Equal([256, 48, 32, 16], frames.Sinks.Select(sink => sink.Size.Height));
        for (int k = 0; k < 4; k++)
        {
            // Frame k is directory entry 3 - k, and holds what that image decodes to alone.
            MemoryPixelSink alone = Decode(IcoFiles.Icon(SetImages[3 - k])).Sink;
            Assert.Equal(frames.Sinks[k].Size.Height, frames.Sinks[k].RowsWritten);
            Assert.Equal(alone.Pixels, frames.Sinks[k].Pixels);
        }

        (ImageInfo one, MemoryPixelSink third) = Decode(Set, frame: 2);
        Assert.Equal(new SizeI(32, 32), third.Size);
        Assert.Equal(frames.Sinks[2].Pixels, third.Pixels);
        // Every decode reports what Identify does: frame 0's size.
        Assert.Equal((256, 256, 4), (one.Width, one.Height, one.FrameCount));

        // Of two images of one size, the deeper one comes first.
        IcoFiles.Image shallow = IcoFiles.Bitmap(32, 32, 8);
        IcoFiles.Image deep = IcoFiles.Bitmap(32, 32, 32);
        byte[] pair = IcoFiles.Icon(shallow, deep);
        Assert.Equal(Decode(IcoFiles.Icon(deep)).Sink.Pixels, Decode(pair, frame: 0).Sink.Pixels);
        Assert.Equal(Decode(IcoFiles.Icon(shallow)).Sink.Pixels, Decode(pair, frame: 1).Sink.Pixels);
    }

    [Fact]
    public void DecodeFrames_starts_at_the_requested_frame_and_stops_when_the_sink_declines()
    {
        var fromTwo = new Frames();
        DecodeFrames(Set, fromTwo, frame: 2);
        Assert.Equal([2, 3], fromTwo.Indices);
        Assert.Equal([32, 16], fromTwo.Sinks.Select(sink => sink.Size.Width));

        var declined = new Frames { StopAt = 1 };
        ImageInfo info = DecodeFrames(Set, declined);
        Assert.Equal([0], declined.Indices);
        Assert.Equal(4, info.FrameCount);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void A_frame_the_icon_does_not_have_is_an_argument_error(int frame)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Decode(Set, frame));
        var frames = new Frames();
        Assert.Throws<ArgumentOutOfRangeException>(() => DecodeFrames(Set, frames, frame));
        Assert.Empty(frames.Indices);
    }

    [Fact]
    public void A_region_is_in_the_frames_coordinates()
    {
        MemoryPixelSink small = Decode(Set, frame: 3).Sink;
        var inside = new RectI(4, 4, 8, 8);

        MemoryPixelSink region = Decode(Set, frame: 3, inside).Sink;

        Assert.Equal(new SizeI(16, 16), region.Header!.Size);
        Assert.Equal(inside, region.Header.Extent);
        Assert.Equal(Crop(small, inside), region.Pixels);

        // A region that reaches past the frame is cut to it.
        MemoryPixelSink corner = Decode(Set, frame: 3, new RectI(12, 10, 8, 8)).Sink;
        Assert.Equal(new RectI(12, 10, 4, 6), corner.Header!.Extent);
        Assert.Equal(Crop(small, new RectI(12, 10, 4, 6)), corner.Pixels);

        // (20, 20) is inside frame 0 and outside the frame decoded.
        Assert.Throws<ArgumentOutOfRangeException>(() => Decode(Set, frame: 3, new RectI(20, 20, 4, 4)));

        var far = new RectI(100, 100, 50, 50);
        var frames = new Frames();
        Assert.Throws<ArgumentOutOfRangeException>(() => DecodeFrames(Set, frames, region: far));
        Assert.Equal([0], frames.Indices);
        Assert.Equal(far, frames.Sinks[0].Header!.Extent);
        Assert.Equal(Crop(Decode(Set).Sink, far), frames.Sinks[0].Pixels);
    }

    [Fact]
    public void A_corrupt_png_entry_fails_its_own_frame()
    {
        // The IHDR chunk reads; a byte of the IDAT chunk's data is changed.
        byte[] png = IcoFiles.Png(16, 16).Payload;
        png[png.AsSpan().IndexOf("IDAT"u8) + 8] ^= 0x5A;
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(32, 32, 32), new IcoFiles.Image(png, 16, 16, 1, 32));
        Exception? alone = Record.Exception(() =>
        {
            using IByteSource source = ByteSource.FromMemory(png);
            new PngCodec().Decode(source, new DecodeRequest(), new MemoryPixelSink(), default);
        });
        Assert.NotNull(alone);

        MemoryPixelSink first = Decode(file, frame: 0).Sink;
        Assert.Equal(32, first.RowsWritten);

        var frames = new Frames();
        Exception? thrown = Record.Exception(() => DecodeFrames(file, frames));

        Assert.NotNull(thrown);
        Assert.Equal(alone.GetType(), thrown.GetType());
        Assert.Equal(alone.Message, thrown.Message);
        Assert.Equal([0, 1], frames.Indices);
        Assert.Equal(first.Pixels, frames.Sinks[0].Pixels);
        Assert.Equal(alone.GetType(), Record.Exception(() => Decode(file, frame: 1))?.GetType());
    }

    // The icon carries no metadata, so a profile inside an entry's PNG is neither inflated nor held to a limit.
    [Fact]
    public void Metadata_of_a_png_entry_is_not_read()
    {
        byte[] png = PngWithProfile(5000);
        DecodeLimits limits = DecodeLimits.Default with { MaxMetadataBytes = 1000 };
        using IByteSource alone = ByteSource.FromMemory(png);
        Assert.Throws<ImageLimitExceededException>(() =>
            new PngCodec().Decode(alone, new DecodeRequest { Limits = limits }, new MemoryPixelSink(), default)
        );

        byte[] file = IcoFiles.Icon(new IcoFiles.Image(png, 4, 4, 1, 32));

        Assert.Equal(4, Decode(file, frame: 0, limits: limits).Sink.RowsWritten);
    }

    // A 4x4 PNG whose profile of random bytes makes it a little larger than profileBytes.
    private static byte[] PngWithProfile(int profileBytes)
    {
        using var pixels = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(4, 4, PixelFormat.Rgba8);
        byte[] profile = new byte[profileBytes];
        new Random(1).NextBytes(profile);
        using var stream = new MemoryStream();
        new PngCodec().Encode(
            [new EncodeFrame(pixels)],
            stream,
            new PngEncoderOptions { Metadata = new ImageMetadata(profile, null, null) },
            default
        );
        return stream.ToArray();
    }

    [Fact]
    public void Delivered_bytes_are_charged_across_frames()
    {
        // Frame 0 delivers 262,144 bytes, and PngCodec charges the 256 filter bytes of its rows too; the 48x48
        // frame's 9,216 bytes then pass the limit.
        DecodeLimits limits = DecodeLimits.Default with
        {
            MaxDecompressedBytes = (256 * 256 * 4) + 256 + 100,
        };

        Assert.Equal(256, Decode(Set, frame: 0, limits: limits).Sink.RowsWritten);
        // One frame alone is charged alone.
        Assert.Equal(16, Decode(Set, frame: 3, limits: limits).Sink.RowsWritten);

        var frames = new Frames();
        Assert.Throws<ImageLimitExceededException>(() => DecodeFrames(Set, frames, limits: limits));
        Assert.Equal([0], frames.Indices);
        Assert.Equal(256, frames.Sinks[0].RowsWritten);
    }

    [Fact]
    public void A_frame_over_the_byte_limit_is_refused_before_its_sink_begins()
    {
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(8, 8, 24));
        DecodeLimits limits = DecodeLimits.Default with { MaxDecompressedBytes = (8 * 8 * 4) - 1 };
        using IByteSource source = ByteSource.FromMemory(file);
        var sink = new MemoryPixelSink();

        Assert.Throws<ImageLimitExceededException>(() =>
            Ico.Decode(source, new DecodeRequest { Limits = limits }, sink, default)
        );

        Assert.Null(sink.Header);
    }

    [Fact]
    public void Rows_are_delivered_in_bands_and_the_token_is_checked_between_them()
    {
        // 600 rows of 8 pixels at 1 bit.
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(8, 600, 1));

        MemoryPixelSink whole = Decode(file).Sink;
        Assert.Equal(600, whole.RowsWritten);
        Assert.Equal(256, whole.LargestWrite);

        using var cancellation = new CancellationTokenSource();
        var sink = new CancellingSink(cancellation);
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.Throws<OperationCanceledException>(() => Ico.Decode(source, new DecodeRequest(), sink, cancellation.Token));
        Assert.Equal(256, sink.RowsWritten);
    }

    [Fact]
    public void A_decode_reads_nothing_outside_the_frames_entry()
    {
        // Frame 3 is the first entry, a bitmap: the directory walk reads the head of every entry, the decode only
        // this entry's bytes.
        // The recorders are not disposed: disposing one disposes the source they share.
        using IByteSource memory = ByteSource.FromMemory(Set);
        var identified = new RecordingByteSource(memory);
        Ico.Identify(identified, DecodeLimits.Default, default);
        var decoded = new RecordingByteSource(memory);
        Ico.Decode(decoded, new DecodeRequest { Frame = 3 }, new MemoryPixelSink(), default);

        long start = IcoFiles.HeaderBytes + (4 * IcoFiles.EntryBytes);
        long end = start + SetImages[0].Payload.Length;
        var extra = decoded.Reads.Except(identified.Reads).ToList();
        Assert.NotEmpty(extra);
        Assert.All(extra, read => Assert.True(read.Offset >= start && read.Offset + read.Count <= end, $"read {read}"));
    }

    [Fact]
    public void Identify_and_Decode_agree_on_a_damaged_icon()
    {
        // A cut bitmap entry and an entry that is dropped.
        byte[] file = IcoFiles.Icon(
            new IcoFiles.Image([.. Enumerable.Range(1, 96).Select(value => (byte)value)], 4, 4, 1, 8),
            IcoFiles.Bitmap(4, 4, 24).CutTo(HeaderBytes + 30)
        );
        using IByteSource source = ByteSource.FromMemory(file);
        ImageInfo identified = Ico.Identify(source, DecodeLimits.Default, default);

        ImageInfo decoded = Decode(file).Info;
        ImageInfo all = DecodeFrames(file, new Frames());

        Assert.Equal(2, identified.Warnings.Count);
        foreach (ImageInfo info in new[] { decoded, all })
        {
            Assert.Equal(identified.Warnings, info.Warnings);
            Assert.Equal(
                (identified.Width, identified.Height, identified.FrameCount, identified.PixelFormat, identified.BitsPerSample),
                (info.Width, info.Height, info.FrameCount, info.PixelFormat, info.BitsPerSample)
            );
        }
    }

    [Fact]
    public void Cursors_decode_like_icons()
    {
        byte[] cursor = IcoFiles.Cursor([.. SetImages.Select((image, index) => image.At(index, 2 * index))]);
        var icons = new Frames();
        DecodeFrames(Set, icons);

        var cursors = new Frames();
        ImageInfo info = DecodeFrames(cursor, cursors, codec: Cur);

        Assert.Equal("cur", info.FormatId);
        Assert.Equal(4, info.FrameCount);
        Assert.Equal(icons.Indices, cursors.Indices);
        for (int k = 0; k < 4; k++)
        {
            Assert.Equal(icons.Sinks[k].Size, cursors.Sinks[k].Size);
            Assert.Equal(icons.Sinks[k].Pixels, cursors.Sinks[k].Pixels);
        }
        Assert.Equal(icons.Sinks[1].Pixels, Decode(cursor, frame: 1, codec: Cur).Sink.Pixels);
    }

    [Fact]
    public void The_codecs_decode_every_frame()
    {
        const CodecCapabilities EveryFrame = CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;
        Assert.Equal(EveryFrame, Ico.Capabilities & EveryFrame);
        Assert.Equal(EveryFrame, Cur.Capabilities & EveryFrame);
    }
}
