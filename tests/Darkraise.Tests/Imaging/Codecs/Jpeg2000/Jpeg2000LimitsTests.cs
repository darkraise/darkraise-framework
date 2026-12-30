using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

// The limits and the cancellation of the codec as a caller meets them; the caps on single parts of a file have their
// tests beside those parts.
public class Jpeg2000LimitsTests
{
    private static readonly Jpeg2000Codec Codec = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // 61 x 47 = 2,867 pixels.
    [Theory]
    [InlineData(61, 47, 2867, true)]
    [InlineData(60, 47, 2867, false)]
    [InlineData(61, 46, 2867, false)]
    [InlineData(61, 47, 2866, false)]
    public void The_size_of_the_picture_is_held_to_the_limits(int width, int height, long pixels, bool passes)
    {
        var limits = new DecodeLimits
        {
            MaxWidth = width,
            MaxHeight = height,
            MaxPixels = pixels,
        };

        foreach (string id in new[] { "rgb-8", "jp2-rgb" })
            AssertBoth(id, limits, passes);
    }

    // Every component of the case is sampled 3x2, so its 120x80 steps of the reference grid are 40x40 pixels.
    [Fact]
    public void The_limits_count_pixels_and_not_the_steps_of_the_reference_grid()
    {
        var limits = new DecodeLimits
        {
            MaxWidth = 40,
            MaxHeight = 40,
            MaxPixels = 1600,
        };

        Assert.Equal((40, 40), (Identify("grid-3x2", limits).Width, Decode("grid-3x2", limits).Rows));
        Assert.Throws<ImageLimitExceededException>(() => Identify("grid-3x2", limits with { MaxWidth = 39 }));
        Assert.Throws<ImageLimitExceededException>(() => Identify("grid-3x2", limits with { MaxHeight = 39 }));
        Assert.Throws<ImageLimitExceededException>(() => Identify("grid-3x2", limits with { MaxPixels = 1599 }));
    }

    // The signature, the file type, the header and the codestream.
    [Theory]
    [InlineData(4, true)]
    [InlineData(3, false)]
    public void The_boxes_of_a_file_are_counted(int boxes, bool passes) =>
        AssertBoth("jp2-rgb", new DecodeLimits { MaxItems = boxes }, passes);

    [Fact]
    public void A_profile_counts_as_metadata()
    {
        int length = Identify("jp2-icc-rgb", DecodeLimits.Default).IccProfile!.Length;

        AssertBoth("jp2-icc-rgb", new DecodeLimits { MaxMetadataBytes = length + 64 }, passes: true);
        AssertBoth("jp2-icc-rgb", new DecodeLimits { MaxMetadataBytes = length - 1 }, passes: false);
    }

    // Three planes of 61 x 47 samples of 4 bytes are 34,404 bytes; the blocks, precincts and packets come on top.
    [Theory]
    [InlineData(34_403, false)]
    [InlineData(80_000, true)]
    public void What_a_decode_holds_is_counted_before_it_is_allocated(long bytes, bool passes)
    {
        var limits = new DecodeLimits { MaxDecompressedBytes = bytes };

        Assert.Equal(61, Identify("rgb-8", limits).Width);
        if (passes)
            Assert.Equal(47, Decode("rgb-8", limits).Rows);
        else
            Assert.Throws<ImageLimitExceededException>(() => Decode("rgb-8", limits));
    }

    // 65,535 layers in a file whose bytes end after a few packets.
    [Fact]
    public void Layers_that_are_only_declared_cost_nothing()
    {
        byte[] file = [.. CodestreamBytes.Case("rgb-8").File];
        int coding = file.AsSpan().IndexOf<byte>([0xFF, 0x52]);
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(coding + 6), 65_535);
        long packets = 0;
        Jpeg2000Checkpoints.Hook = (checkpoint, _) => packets += checkpoint == Jpeg2000Checkpoint.Packet ? 1 : 0;
        try
        {
            Jpeg2000CodecTests.Decode(file);
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }

        Assert.InRange(packets, 1, 8);
    }

    [Theory]
    [InlineData(nameof(Jpeg2000Checkpoint.Marker), 0)]
    [InlineData(nameof(Jpeg2000Checkpoint.Tile), 0)]
    [InlineData(nameof(Jpeg2000Checkpoint.Packet), 0)]
    [InlineData(nameof(Jpeg2000Checkpoint.Block), 0)]
    [InlineData(nameof(Jpeg2000Checkpoint.Wavelet), 0)]
    [InlineData(nameof(Jpeg2000Checkpoint.Rows), 0)]
    public void A_decode_is_cancelled_at_every_kind_of_checkpoint(string checkpoint, int rows)
    {
        using var cancellation = new CancellationTokenSource();
        var sink = new Jpeg2000CodecTests.Recorder();
        Jpeg2000Checkpoints.Hook = (reached, _) =>
        {
            if (reached.ToString() == checkpoint)
                cancellation.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                Codec.Decode(
                    ByteSource.FromMemory(CodestreamBytes.Case("rgb-8").File),
                    new DecodeRequest(),
                    sink,
                    cancellation.Token
                )
            );
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }

        Assert.Equal(rows, sink.Rows);
    }

    // 62x47 gray samples of five levels: the plane and the wavelet's scratch take 11,656 bytes each, six resolutions 384
    // each, their sixteen precincts 96 and blocks 64 each, and the order of the packets 8.
    [Fact]
    public void The_scratch_of_the_wavelet_is_counted()
    {
        const long Needed = (2 * 62 * 47 * 4) + (6 * 384) + (16 * (96 + 64)) + 8;

        Assert.Equal(47, Decode("gray-8", new DecodeLimits { MaxDecompressedBytes = Needed }).Rows);
        Assert.Throws<ImageLimitExceededException>(() =>
            Decode("gray-8", new DecodeLimits { MaxDecompressedBytes = Needed - 1 })
        );
    }

    // An untiled picture is decoded whole before its first row is delivered, in bands of 256 rows.
    [Fact]
    public void A_cancellation_between_two_bands_of_rows_ends_the_delivery()
    {
        using var picture = Jpeg2000EncodeTests.Picture(64, 2048, PixelFormat.Gray8);
        byte[] file = Jpeg2000EncodeTests.Encode(picture);
        using var cancellation = new CancellationTokenSource();
        var sink = new CancellingSink(cancellation);

        Assert.Throws<OperationCanceledException>(() =>
            Codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, cancellation.Token)
        );

        Assert.Equal((1, 256), (sink.Calls, sink.Rows));
    }

    private sealed class CancellingSink(CancellationTokenSource cancellation) : IPixelSink
    {
        internal int Calls { get; private set; }

        internal int Rows { get; private set; }

        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Calls++;
            Rows += rowCount;
            cancellation.Cancel();
        }
    }

    private static ImageInfo Identify(string id, DecodeLimits limits) =>
        Codec.Identify(ByteSource.FromMemory(CodestreamBytes.Case(id).File), limits, Ct);

    private static Jpeg2000CodecTests.Recorder Decode(string id, DecodeLimits limits) =>
        Jpeg2000CodecTests.Decode(CodestreamBytes.Case(id).File, new DecodeRequest { Limits = limits }).Sink;

    private static void AssertBoth(string id, DecodeLimits limits, bool passes)
    {
        if (passes)
        {
            Assert.Equal((61, 47), (Identify(id, limits).Width, Decode(id, limits).Rows));
            return;
        }
        Assert.Throws<ImageLimitExceededException>(() => Identify(id, limits));
        Assert.Throws<ImageLimitExceededException>(() => Decode(id, limits));
    }
}
