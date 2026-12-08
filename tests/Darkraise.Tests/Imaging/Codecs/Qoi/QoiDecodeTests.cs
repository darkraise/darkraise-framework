using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Qoi;

// QOI decoding on hand-built files. Expected pixels are worked out by hand from the format's rules: the pixel before
// the first is (0, 0, 0, 255) and the 64-entry index starts zeroed; every chunk stores its pixel at index
// (red x 3 + green x 5 + blue x 7 + alpha x 11) mod 64; differences wrap around at 8 bits.
public sealed class QoiDecodeTests
{
    private const string Truncated = "qoi.truncated";

    private static readonly QoiCodec Codec = new();

    private static (ImageInfo Info, MemoryPixelSink Sink) Decode(
        byte[] file,
        DecodeLimits? limits = null,
        CancellationToken ct = default
    )
    {
        var sink = new MemoryPixelSink();
        var request = new DecodeRequest { Limits = limits ?? DecodeLimits.Default };
        ImageInfo info = Codec.Decode(ByteSource.FromMemory(file), request, sink, ct);
        return (info, sink);
    }

    private static ImageInfo Identify(byte[] file) => Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, default);

    private static (string, int, int, PixelFormat, int, int?) Shape(ImageInfo info) =>
        (info.FormatId, info.Width, info.Height, info.PixelFormat, info.BitsPerSample, info.FrameCount);

    // The file decodes whole, without a warning, and Identify describes it as the decode does.
    private static void Decodes(byte[] file, PixelFormat format, int width, int height, byte[] pixels)
    {
        var (info, sink) = Decode(file);
        ImageInfo identified = Identify(file);

        Assert.Equal(format, sink.Header!.Format);
        Assert.Equal((width, height), (sink.Size.Width, sink.Size.Height));
        Assert.Equal(pixels, sink.Pixels);
        Assert.Equal(height, sink.RowsWritten);
        Assert.Empty(info.Warnings);
        Assert.Empty(identified.Warnings);
        Assert.Equal(("qoi", width, height, format, 8, (int?)1), Shape(info));
        Assert.Equal(Shape(info), Shape(identified));
    }

    private static void Refused<TException>(byte[] file)
        where TException : Exception
    {
        Assert.Throws<TException>(() => Identify(file));
        var sink = new MemoryPixelSink();
        Assert.Throws<TException>(() => Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, default));
        Assert.Null(sink.Header);
    }

    private static List<long> Positions(string id, byte[] file, int cancelAtCall = 0)
    {
        var seen = new List<long>();
        using var cts = new CancellationTokenSource();
        CodecCheckpoints.Hook = (checkpoint, position) =>
        {
            if (checkpoint != id)
                return;
            seen.Add(position);
            if (seen.Count == cancelAtCall)
                cts.Cancel();
        };
        try
        {
            if (cancelAtCall == 0)
                Decode(file, ct: cts.Token);
            else
                Assert.Throws<OperationCanceledException>(() => Decode(file, ct: cts.Token));
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
        return seen;
    }

    // One five-byte chunk a pixel, each a different colour: pixel k is (k, k / 256, k / 65,536, 255).
    private static byte[] Colours(int pixels)
    {
        var chunks = new byte[pixels * 5];
        for (int k = 0; k < pixels; k++)
        {
            chunks[k * 5] = 0xFF;
            chunks[(k * 5) + 1] = (byte)k;
            chunks[(k * 5) + 2] = (byte)(k >> 8);
            chunks[(k * 5) + 3] = (byte)(k >> 16);
            chunks[(k * 5) + 4] = 255;
        }
        return chunks;
    }

    private static byte[] ColourPixels(int pixels)
    {
        byte[] chunks = Colours(pixels);
        var expected = new byte[pixels * 4];
        for (int k = 0; k < pixels; k++)
            chunks.AsSpan((k * 5) + 1, 4).CopyTo(expected.AsSpan(k * 4));
        return expected;
    }

    // The chunks, in order: a colour, which lands at index 21; a colour with alpha, at index 34; a difference of
    // (+1, 0, -1); a luma difference of green +5 with red -1 and blue +2 against it; a run of two; index 21; index 34.
    // The file without its end marker ends on chunks, which are read all the same (list Q (c)).
    [Fact]
    public void Every_chunk_type_decodes()
    {
        byte[] chunks = [0xFE, 0x10, 0x20, 0x30, 0xFF, 0x01, 0x02, 0x03, 0x80, 0x79, 0xA5, 0x7A, 0xC1, 0x15, 0x22];
        byte[] pixels =
        [
            .. new byte[] { 16, 32, 48, 255 },
            .. new byte[] { 1, 2, 3, 128 },
            .. new byte[] { 2, 2, 2, 128 },
            .. new byte[] { 6, 7, 9, 128 },
            .. new byte[] { 6, 7, 9, 128 },
            .. new byte[] { 6, 7, 9, 128 },
            .. new byte[] { 16, 32, 48, 255 },
            .. new byte[] { 1, 2, 3, 128 },
        ];

        Decodes(QoiFiles.File(8, 1, 4, chunks), PixelFormat.Rgba8, 8, 1, pixels);
        Decodes(QoiFiles.Open(8, 1, 4, chunks), PixelFormat.Rgba8, 8, 1, pixels);
    }

    // List Q (b): the alpha a chunk sets is part of the state, so the pixel lands at index 34, the hash with alpha
    // 128, where the second chunk finds it. With alpha left at 255 it would lie at index 23 and index 34 be empty.
    [Fact]
    public void Three_channels_deliver_Rgb8_and_still_track_alpha()
    {
        byte[] file = QoiFiles.File(2, 1, 3, 0xFF, 0x01, 0x02, 0x03, 0x80, 0x22);

        Decodes(file, PixelFormat.Rgb8, 2, 1, [1, 2, 3, 1, 2, 3]);
    }

    // List Q (a): a run of one and a difference of nothing repeat the pixel before the first, (0, 0, 0, 255); index
    // 0 of the zeroed index is (0, 0, 0, 0).
    [Theory]
    [InlineData(0xC0, 255)]
    [InlineData(0x6A, 255)]
    [InlineData(0x00, 0)]
    public void The_state_starts_as_qoi_h_starts_it(int chunk, int alpha)
    {
        Decodes(QoiFiles.File(1, 1, 4, (byte)chunk), PixelFormat.Rgba8, 1, 1, [0, 0, 0, (byte)alpha]);
    }

    // (0, 0, 0, 255) hashes to 53, and a run stores its pixel as every chunk does.
    [Fact]
    public void A_run_stores_its_pixel_in_the_index()
    {
        Decodes(QoiFiles.File(2, 1, 4, 0xC0, 0x35), PixelFormat.Rgba8, 2, 1, [0, 0, 0, 255, 0, 0, 0, 255]);
    }

    // From (0, 0, 0, 255): -2 a channel; +1 a channel, twice, the second past 255; green -32 with red and blue 8
    // below it; green +31 with red and blue 7 above it, twice, the second past 255.
    [Fact]
    public void Differences_wrap_around()
    {
        byte[] file = QoiFiles.File(6, 1, 4, 0x40, 0x7F, 0x7F, 0x80, 0x00, 0xBF, 0xFF, 0xBF, 0xFF);
        byte[] pixels =
        [
            .. new byte[] { 254, 254, 254, 255 },
            .. new byte[] { 255, 255, 255, 255 },
            .. new byte[] { 0, 0, 0, 255 },
            .. new byte[] { 216, 224, 216, 255 },
            .. new byte[] { 254, 255, 254, 255 },
            .. new byte[] { 36, 30, 36, 255 },
        ];

        Decodes(file, PixelFormat.Rgba8, 6, 1, pixels);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Both_colourspaces_decode_alike(int colourspace)
    {
        byte[] file = [.. QoiFiles.Header(1, 1, 3, colourspace), .. QoiFiles.Rgb(7, 8, 9), .. QoiFiles.End];

        Decodes(file, PixelFormat.Rgb8, 1, 1, [7, 8, 9]);
    }

    // What follows the last pixel is not read: here a colour chunk cut after its first operand.
    [Fact]
    public void Data_after_the_last_pixel_is_ignored()
    {
        Decodes(QoiFiles.Open(1, 1, 4, [.. QoiFiles.Rgb(1, 2, 3), 0xFF, 0x01]), PixelFormat.Rgba8, 1, 1, [1, 2, 3, 255]);
    }

    // The colour and five runs of 62 hold 311 pixels: the fifth run crosses the first band's end at row 256 and is
    // cut off at the image's last pixel.
    [Fact]
    public void A_run_crosses_a_band_and_stops_at_the_last_pixel()
    {
        byte[] chunks = [.. QoiFiles.Rgb(9, 8, 7), .. Enumerable.Repeat(QoiFiles.Run(62), 5).SelectMany(run => run)];
        byte[] pixels = [.. Enumerable.Repeat(new byte[] { 9, 8, 7, 255 }, 300).SelectMany(pixel => pixel)];

        Decodes(QoiFiles.File(1, 300, 4, chunks), PixelFormat.Rgba8, 1, 300, pixels);
    }

    // 100,000 bytes of five-byte chunks: the chunk at byte 65,535 of the stream lies across the end of the first
    // 65,536 bytes read.
    [Fact]
    public void A_chunk_may_lie_across_two_reads()
    {
        Decodes(QoiFiles.File(20_000, 1, 4, Colours(20_000)), PixelFormat.Rgba8, 20_000, 1, ColourPixels(20_000));
    }

    [Fact]
    public void A_file_decodes_band_by_band()
    {
        var (info, sink) = Decode(QoiFiles.File(2, 600, 4, Colours(1200)));

        Assert.Empty(info.Warnings);
        Assert.Equal(ColourPixels(1200), sink.Pixels);
        Assert.Equal(600, sink.RowsWritten);
        Assert.Equal(256, sink.LargestWrite);
    }

    [Theory]
    [InlineData("channels-5")]
    [InlineData("channels-2")]
    [InlineData("colourspace-2")]
    [InlineData("zero-width")]
    [InlineData("zero-height")]
    [InlineData("thirteen-bytes")]
    [InlineData("empty")]
    [InlineData("magic")]
    public void Bad_headers_are_malformed(string name)
    {
        byte[] body = [.. QoiFiles.Rgb(1, 2, 3), .. QoiFiles.End];
        byte[] file = name switch
        {
            "channels-5" => [.. QoiFiles.Header(1, 1, 5), .. body],
            "channels-2" => [.. QoiFiles.Header(1, 1, 2), .. body],
            "colourspace-2" => [.. QoiFiles.Header(1, 1, 4, 2), .. body],
            "zero-width" => [.. QoiFiles.Header(0, 1), .. body],
            "zero-height" => [.. QoiFiles.Header(1, 0), .. body],
            "thirteen-bytes" => QoiFiles.Header(1, 1)[..13],
            "empty" => [],
            "magic" => [.. QoiFiles.Header(1, 1, magic: "qoig"), .. body],
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        Refused<MalformedFileException>(file);
    }

    [Fact]
    public void Sniff_reads_the_magic()
    {
        Assert.Equal(4, Codec.SniffLength);
        Assert.True(Codec.Sniff("qoif"u8));
        Assert.True(Codec.Sniff(QoiFiles.Header(1, 1)));
        Assert.False(Codec.Sniff("qoig"u8));
        Assert.False(Codec.Sniff("qoi"u8));
        Assert.False(Codec.Sniff([]));
    }

    // A pixel whose chunk the file does not hold whole is zero, and so is every pixel after it; qoi.h repeats the
    // last pixel there instead. The warning names the file's end, where the chunks stop, and only a decode finds it.
    [Theory]
    [InlineData("after-two-chunks")]
    [InlineData("inside-a-colour")]
    [InlineData("inside-a-luma")]
    [InlineData("three-channels")]
    [InlineData("header-only")]
    [InlineData("bands-after-the-end")]
    public void A_cut_stream_keeps_its_pixels(string name)
    {
        byte[] two = [.. QoiFiles.Rgb(1, 2, 3), .. QoiFiles.Rgb(4, 5, 6)];
        (byte[] file, PixelFormat format, byte[] pixels) = name switch
        {
            "after-two-chunks" => (
                QoiFiles.Open(4, 1, 4, two),
                PixelFormat.Rgba8,
                [1, 2, 3, 255, 4, 5, 6, 255, 0, 0, 0, 0, 0, 0, 0, 0]
            ),
            // The second colour holds two of its three operands.
            "inside-a-colour" => (
                QoiFiles.Open(4, 1, 4, two)[..20],
                PixelFormat.Rgba8,
                [1, 2, 3, 255, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]
            ),
            "inside-a-luma" => (
                QoiFiles.Open(2, 1, 4, [.. QoiFiles.Rgb(1, 2, 3), 0xA5]),
                PixelFormat.Rgba8,
                [1, 2, 3, 255, 0, 0, 0, 0]
            ),
            "three-channels" => (QoiFiles.Open(4, 1, 3, two), PixelFormat.Rgb8, [1, 2, 3, 4, 5, 6, 0, 0, 0, 0, 0, 0]),
            "header-only" => (QoiFiles.Open(2, 2, 4), PixelFormat.Rgba8, new byte[16]),
            // A colour and four runs of 62 hold 249 of 600 pixels: the first band's last 7 and two whole bands are owed.
            "bands-after-the-end" => (
                QoiFiles.Open(
                    1,
                    600,
                    4,
                    [.. QoiFiles.Rgb(7, 7, 7), .. Enumerable.Repeat(QoiFiles.Run(62), 4).SelectMany(run => run)]
                ),
                PixelFormat.Rgba8,
                (byte[])[.. Enumerable.Repeat(new byte[] { 7, 7, 7, 255 }, 249).SelectMany(pixel => pixel), .. new byte[351 * 4]]
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        var (info, sink) = Decode(file);
        ImageInfo identified = Identify(file);

        Assert.Equal(format, sink.Header!.Format);
        Assert.Equal(pixels, sink.Pixels);
        Assert.Equal(sink.Size.Height, sink.RowsWritten);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.EndsWith($"at byte {file.Length}", warning.Message, StringComparison.Ordinal);
        Assert.Equal(Shape(info), Shape(identified));
        Assert.Empty(identified.Warnings);
    }

    // The chunks of a file that ends with its marker stop at the marker: the pixels still owed are zero, and the
    // warning names the marker's first byte. Read as chunks the marker would be index 0 seven times and index 1
    // once; in the second file index 0 holds (64, 0, 0, 0), which would fill the row without a warning.
    [Theory]
    [InlineData("empty-index")]
    [InlineData("index-0-holds-a-colour")]
    [InlineData("no-chunk")]
    public void An_end_marker_before_the_last_pixel_ends_the_data(string name)
    {
        (byte[] file, byte[] pixels) = name switch
        {
            "empty-index" => (QoiFiles.File(12, 1, 4, QoiFiles.Rgb(1, 2, 3)), (byte[])[1, 2, 3, 255, .. new byte[44]]),
            "index-0-holds-a-colour" => (QoiFiles.File(3, 1, 4, QoiFiles.Rgba(64, 0, 0, 0)), [64, 0, 0, 0, .. new byte[8]]),
            "no-chunk" => (QoiFiles.File(2, 1, 3), new byte[6]),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };

        var (info, sink) = Decode(file);

        Assert.Equal(pixels, sink.Pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.EndsWith($"at byte {file.Length - 8}", warning.Message, StringComparison.Ordinal);
        Assert.Empty(Identify(file).Warnings);
    }

    // The decoder reads 64 KiB of chunks at a time. A marker that starts 5, 6 or 7 bytes before the first read ends
    // is longer than any chunk, so it is found only when the rest of it is read first. Index 0 holds (2, 1, 0, 255):
    // read as chunks, the marker would paint that colour seven times.
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void An_end_marker_across_two_reads_ends_the_data(int bytesBeforeTheReadEnds)
    {
        const int Window = 65_536;
        int painted = Window - bytesBeforeTheReadEnds - 3;
        byte[] chunks = [.. QoiFiles.Rgb(2, 1, 0), .. Enumerable.Repeat(QoiFiles.Run(1)[0], painted - 1)];
        byte[] file = QoiFiles.File(2, Window / 2, 4, chunks);
        byte[] pixels =
        [
            .. Enumerable.Repeat(new byte[] { 2, 1, 0, 255 }, painted).SelectMany(pixel => pixel),
            .. new byte[(Window - painted) * 4],
        ];

        var (info, sink) = Decode(file);

        Assert.Equal(pixels, sink.Pixels);
        DecodeWarning warning = Assert.Single(info.Warnings);
        Assert.Equal(Truncated, warning.Code);
        Assert.EndsWith($"at byte {file.Length - 8}", warning.Message, StringComparison.Ordinal);
    }

    // Only a file's last eight bytes are its marker. Before a colour the same bytes are chunks: index 0 seven times
    // and index 1, all empty, then the colour over the transparent pixel they left.
    [Fact]
    public void Marker_bytes_before_the_end_of_the_file_are_chunks()
    {
        byte[] file = QoiFiles.Open(9, 1, 4, [.. QoiFiles.End, .. QoiFiles.Rgb(5, 6, 7)]);

        Decodes(file, PixelFormat.Rgba8, 9, 1, [.. new byte[32], 5, 6, 7, 0]);
    }

    // A size the limits refuse is refused from the header alone. The largest buffer either call may take is the
    // 65,536 bytes the chunks are read through.
    [Theory]
    [InlineData(65_535u, 65_535u, 4, -1, true)]
    [InlineData(0x8000_0000u, 1u, 4, -1, true)]
    [InlineData(1u, 0xFFFF_FFFFu, 3, -1, true)]
    [InlineData(100u, 100u, 4, 39_999, false)]
    [InlineData(100u, 100u, 3, 29_999, false)]
    public void Limits_are_checked_before_allocation(
        uint width,
        uint height,
        int channels,
        long maxDecompressedBytes,
        bool identifyRefuses
    )
    {
        byte[] file = [.. QoiFiles.Header(width, height, channels), .. QoiFiles.End];
        DecodeLimits limits =
            maxDecompressedBytes < 0
                ? DecodeLimits.Default
                : DecodeLimits.Default with
                {
                    MaxDecompressedBytes = maxDecompressedBytes,
                };
        var sink = new MemoryPixelSink();
        int largest = 0;
        CodecBuffers.AcquiredForTests = length => largest = Math.Max(largest, length);
        try
        {
            if (identifyRefuses)
                Assert.Throws<ImageLimitExceededException>(() => Codec.Identify(ByteSource.FromMemory(file), limits, default));
            else
                Assert.Equal(100, Codec.Identify(ByteSource.FromMemory(file), limits, default).Width);
            Assert.Throws<ImageLimitExceededException>(() =>
                Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest { Limits = limits }, sink, default)
            );
        }
        finally
        {
            CodecBuffers.AcquiredForTests = null;
        }

        Assert.Null(sink.Header);
        Assert.True(largest <= 65_536, $"A buffer of {largest} bytes was acquired.");
    }

    // The charge is the bytes delivered: three or four a pixel.
    [Theory]
    [InlineData(3, 30_000)]
    [InlineData(4, 40_000)]
    public void Delivered_bytes_are_charged_by_the_channel_count(int channels, long delivered)
    {
        byte[] file = QoiFiles.Open(100, 100, channels);

        Assert.Equal(100, Decode(file, DecodeLimits.Default with { MaxDecompressedBytes = delivered }).Sink.RowsWritten);
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(file, DecodeLimits.Default with { MaxDecompressedBytes = delivered - 1 })
        );
    }

    // Five-byte chunks: the first chunk end 1,048,576 bytes or more into the stream is at 1,048,580, and the next
    // one that far past it at 2,097,160, whatever band it falls in (a band of 1,024 x 256 pixels is 1,310,720 bytes).
    // The file cancelled at its second such check has a third band, whose check ends the decode.
    [Fact]
    public void Cancellation_is_checked_per_band_and_per_megabyte()
    {
        byte[] tall = QoiFiles.File(
            1,
            600,
            4,
            [.. QoiFiles.Rgb(1, 2, 3), .. Enumerable.Repeat(QoiFiles.Run(62), 10).SelectMany(run => run)]
        );
        byte[] wide = QoiFiles.File(1024, 512, 4, Colours(1024 * 512));
        byte[] taller = QoiFiles.File(1024, 768, 4, Colours(1024 * 768));

        Assert.Equal([0, 256, 512], Positions(CodecCheckpoints.QoiBand, tall));
        Assert.Empty(Positions(CodecCheckpoints.QoiRun, tall));
        Assert.Equal(2, Positions(CodecCheckpoints.QoiBand, tall, cancelAtCall: 2).Count);
        Assert.Equal([0, 256], Positions(CodecCheckpoints.QoiBand, wide));
        Assert.Equal([1_048_580, 2_097_160], Positions(CodecCheckpoints.QoiRun, wide));
        Assert.Equal([1_048_580, 2_097_160, 3_145_740], Positions(CodecCheckpoints.QoiRun, taller));
        Assert.Equal(2, Positions(CodecCheckpoints.QoiRun, taller, cancelAtCall: 2).Count);
    }

    // Spec section 3: Identify reads the 14-byte header and nothing else.
    [Fact]
    public void Identify_reads_fourteen_bytes()
    {
        byte[] file = QoiFiles.File(100, 100, 4, Colours(10_000));
        using var source = new RecordingByteSource(ByteSource.FromMemory(file));

        ImageInfo info = Codec.Identify(source, DecodeLimits.Default, default);

        Assert.Equal((100, 100), (info.Width, info.Height));
        Assert.NotEmpty(source.Reads);
        Assert.All(source.Reads, read => Assert.True(read.Offset + read.Count <= 14, $"read at {read.Offset}"));
    }

    [Fact]
    public void The_codec_describes_itself()
    {
        Assert.Equal("qoi", Codec.Format.Id);
        Assert.Equal([".qoi"], Codec.Format.Extensions);
        Assert.Equal(["image/qoi"], Codec.Format.MimeTypes);
        Assert.True(Codec.Capabilities.HasFlag(CodecCapabilities.Decode));
        Assert.False(Codec.Capabilities.HasFlag(CodecCapabilities.MultiFrameDecode));
        Assert.Equal(MetadataSupport.None, Codec.MetadataSupport);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Codec.Decode(
                ByteSource.FromMemory(Array.Empty<byte>()),
                new DecodeRequest { Frame = 1 },
                new MemoryPixelSink(),
                default
            )
        );
    }
}
