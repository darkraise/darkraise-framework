using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Heic.Encoding;
using Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Heic.Encoding.Files;

public sealed class HeicStillEncoderTests
{
    // The planes of one source, depth and layout serve several cases.
    public static TheoryData<string> Planes()
    {
        var ids = new TheoryData<string>();
        foreach (HeicEncodeCase row in HeicEncodeCorpus.Cases.Where(c => c.Source != "smooth").DistinctBy(c => c.Planes))
            ids.Add(row.Id);
        return ids;
    }

    // A 4:0:0 case of a colour source has its luma.
    [Theory]
    [MemberData(nameof(Planes))]
    public void The_planes_of_a_frame_are_the_references(string id)
    {
        HeicEncodeCase row = HeicEncodeCorpus.Case(id);
        using PixelBuffer source = HeicStills.Source(row.Source);

        HeicPlanes planes = HeicStillEncoder.ToPlanes(source, row.Depth, CancellationToken.None);

        HevcEncoderInput expected = HeicEncodeCorpus.Input(row);
        Assert.Equal((expected.Width, expected.Height), (planes.Width, planes.Height));
        Assert.Equal(expected.Y, planes.Y);
        if (row.HasChroma)
        {
            Assert.Equal(expected.Cb, planes.Cb);
            Assert.Equal(expected.Cr, planes.Cr);
        }

        Assert.Equal(source.Format.ColorModel != ColorModel.Gray, planes.Cb is not null && planes.Cr is not null);
        Assert.Equal(row.Source == "alpha", planes.Alpha is not null);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void The_alpha_plane_of_a_frame_is_the_reference(int depth)
    {
        (int width, int height, ushort[] expected) = HeicEncodeCorpus.Alpha(depth);
        using PixelBuffer source = HeicStills.Source("alpha");

        HeicPlanes planes = HeicStillEncoder.ToPlanes(source, depth, CancellationToken.None);

        Assert.Equal((width, height), (planes.Width, planes.Height));
        Assert.Equal(expected, planes.Alpha);
    }

    [Fact]
    public void An_odd_alpha_plane_repeats_its_last_column_and_row()
    {
        using PixelBuffer source = PixelBuffer.Allocate(3, 1, PixelFormat.GrayAlpha8);
        ReadOnlySpan<byte> samples = [10, 1, 20, 2, 30, 3];
        samples.CopyTo(source.GetRow(0, 0));

        HeicPlanes planes = HeicStillEncoder.ToPlanes(source, 8, CancellationToken.None);

        Assert.Equal([10, 20, 30, 30, 10, 20, 30, 30], planes.Y.Select(s => (int)s));
        Assert.Equal([1, 2, 3, 3, 1, 2, 3, 3], planes.Alpha!.Select(s => (int)s));
        Assert.Null(planes.Cb);
        Assert.Null(planes.Cr);
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(99, 0)]
    [InlineData(51, 24)]
    [InlineData(50, 25)]
    [InlineData(1, 49)]
    [InlineData(0, 50)]
    public void Two_steps_of_quality_are_one_of_the_quantiser(int quality, int qp) =>
        Assert.Equal(qp, HeicStillEncoder.Qp(quality));

    // Level 6.2 holds 35,651,584 samples and sides of 16,888, both counted after rounding the sides up to eight.
    [Theory]
    [InlineData(1, 1, 2, 2)]
    [InlineData(2, 2, 2, 2)]
    [InlineData(16887, 2, 16888, 2)]
    [InlineData(16889, 2, 3392, 64)]
    [InlineData(16888, 2104, 16888, 2104)] // 35,532,352 samples
    [InlineData(16888, 2110, 3392, 2112)] // rounded to 2112, 35,667,456 samples
    [InlineData(2110, 16888, 2112, 3392)]
    [InlineData(5952, 5984, 5952, 5984)] // 35,616,768
    [InlineData(5968, 5976, 3008, 3008)] // 35,664,768
    [InlineData(16890, 2, 3392, 64)]
    [InlineData(16896, 2, 3392, 64)]
    [InlineData(16898, 66, 3392, 128)]
    [InlineData(20480, 4096, 4096, 4096)]
    [InlineData(20482, 4098, 3456, 2112)]
    [InlineData(1048576, 2, 4096, 64)]
    [InlineData(2, 1048576, 64, 4096)]
    public void A_picture_is_cut_where_no_level_holds_it(int width, int height, int tileWidth, int tileHeight) =>
        Assert.Equal(new SizeI(tileWidth, tileHeight), HeicStillEncoder.TileSize(width, height, "frames"));

    // The refusal names the caller's own size, not the even one the planes have.
    [Theory]
    [InlineData(1048577, 1, "too few for 1048577 samples")] // 257 tiles of 4,096
    [InlineData(1, 1048577, "too few for 1048577 samples")]
    [InlineData(46339, 46341, "of a 46339x46341 picture")] // 46,340 x 46,342 is 2,147,488,280 samples
    public void A_picture_no_grid_or_array_holds_is_refused(int width, int height, string reason)
    {
        var refusal = Assert.Throws<ArgumentException>("frames", () => HeicStillEncoder.TileSize(width, height, "frames"));
        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_size_requests_no_memory()
    {
        using PixelBuffer source = PixelBuffer.Allocate(1048577, 1, PixelFormat.Gray8);
        using var output = new MemoryStream();
        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            var refusal = Assert.Throws<ArgumentException>(
                "frames",
                () => Encode(output, source, new HeicEncoderOptions(), CancellationToken.None)
            );
            Assert.Contains("too few for 1048577 samples", refusal.Message, StringComparison.Ordinal);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Empty(requests);
        Assert.Equal(0, output.Length);
    }

    // The defaults follow the frame's depth; Quality serves alpha too unless AlphaQuality is set.
    [Theory]
    [InlineData("alpha", null, null, false, 8, 25, 25)]
    [InlineData("alpha", 10, 99, true, 10, 25, 0)]
    [InlineData("rgb16", null, null, false, 10, 25, null)]
    [InlineData("rgb16", 8, 80, true, 8, 25, null)]
    [InlineData("gray16", null, null, false, 10, 25, null)]
    public void The_options_set_the_pictures(
        string name,
        int? bitDepth,
        int? alphaQuality,
        bool fast,
        int depth,
        int qp,
        int? alphaQp
    )
    {
        using PixelBuffer source = HeicStills.Source(name);
        var options = new HeicEncoderOptions
        {
            BitDepth = bitDepth,
            AlphaQuality = alphaQuality,
            Fast = fast,
        };
        var pictures = new List<(HevcEncoderSettings Settings, bool HasChroma)>();

        HeicStills.Encode(source, options, p => pictures.Add((p.Settings, p.HasChroma)));

        HevcSearchEffort effort = fast ? HevcSearchEffort.Fast : HevcSearchEffort.Slow;
        List<(HevcEncoderSettings, bool)> expected = [(new HevcEncoderSettings(depth, qp, effort), name != "gray16")];
        if (alphaQp is { } value)
            expected.Add((new HevcEncoderSettings(depth, value, effort), false));
        Assert.Equal(expected, pictures);
    }

    // 80x56 with alpha is two pictures of two CTUs.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_token_cancelled_at_a_CTU_leaves_the_stream_empty(int check)
    {
        using PixelBuffer source = HeicStills.Source("alpha");
        using var output = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        int checks = 0;
        HeicCheckpoints.Hook = (_, _) =>
        {
            if (++checks == check)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Encode(output, source, new HeicEncoderOptions { Fast = true }, cancellation.Token)
            );
        }
        finally
        {
            HeicCheckpoints.Hook = null;
        }

        Assert.Equal(check, checks);
        Assert.Equal(0, output.Length);
    }

    // The file is large enough that its own buffer grows after the last picture is coded.
    [Fact]
    public void A_token_cancelled_at_any_request_for_memory_leaves_the_stream_empty()
    {
        using PixelBuffer source = HeicStills.Source("alpha");
        using var output = new MemoryStream();
        var options = new HeicEncoderOptions { Fast = true, Quality = 90 };
        int requests = Requests(source, options, output, int.MaxValue, out Exception? none);
        Assert.Null(none);
        Assert.InRange(requests, 1, 100);
        Assert.InRange(output.Length, 2049, int.MaxValue);
        output.SetLength(0);

        for (int request = 1; request <= requests; request++)
        {
            Requests(source, options, output, request, out Exception? error);
            Assert.IsAssignableFrom<OperationCanceledException>(error);
            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void A_token_cancelled_before_the_call_stops_it()
    {
        using PixelBuffer source = HeicStills.Source("tiny");
        using var output = new MemoryStream();
        int requests = 0;
        AllocationHook.Requested = _ => requests++;
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Encode(output, source, new HeicEncoderOptions(), new CancellationToken(canceled: true))
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal((0, 0), (requests, output.Length));
    }

    [Fact]
    public void A_failing_stream_lets_its_exception_out()
    {
        using PixelBuffer source = HeicStills.Source("tiny");
        using var output = new FullStream();

        var error = Assert.Throws<IOException>(() => Encode(output, source, new HeicEncoderOptions(), CancellationToken.None));

        Assert.Equal("The disk is full.", error.Message);
    }

    // Nothing can follow the header the second block ends with.
    [Theory]
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 })]
    [InlineData(new byte[] { 0, 0, (byte)'M', (byte)'M', 0, (byte)'*' })]
    public void A_block_that_is_no_EXIF_is_refused_before_any_work(byte[] exif)
    {
        using PixelBuffer source = HeicStills.Source("tiny");
        using var output = new MemoryStream();
        var options = new HeicEncoderOptions { Metadata = new ImageMetadata(Exif: exif) };
        int checks = 0;
        HeicCheckpoints.Hook = (_, _) => checks++;
        int requests;
        Exception? error;
        try
        {
            requests = Requests(source, options, output, int.MaxValue, out error);
        }
        finally
        {
            HeicCheckpoints.Hook = null;
        }

        Assert.IsType<ArgumentException>(error);
        Assert.Equal((0, 0, 0), (requests, checks, output.Length));
    }

    // The planes of 64x64 samples are the picture's source and its reconstruction before and after deblocking.
    [Fact]
    public void A_grid_is_coded_in_the_memory_of_one_tile()
    {
        using PixelBuffer source = HeicStills.Source("photo");
        HeicPlanes planes = HeicStillEncoder.ToPlanes(source, 8, CancellationToken.None);
        int tilePlanes = 0;
        AllocationHook.Requested = bytes => tilePlanes += bytes == 64 * 64 * sizeof(ushort) ? 1 : 0;
        HeifCodedImage image;
        try
        {
            image = HeicStillEncoder.EncodeImage(
                planes,
                new SizeI(source.Width, source.Height),
                new SizeI(64, 64),
                new HevcEncoderSettings(8, 25, HevcSearchEffort.Fast),
                null,
                CancellationToken.None
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.Equal((12, 3), (image.Tiles.Count, tilePlanes));
    }

    [Fact]
    public void Eight_threads_encoding_at_once_write_what_one_does()
    {
        (string Name, HeicEncoderOptions Options)[] jobs =
        [
            ("alpha", new HeicEncoderOptions()),
            ("odd", new HeicEncoderOptions { BitDepth = 10, Fast = true }),
            ("gray16", new HeicEncoderOptions { Quality = 80 }),
        ];
        byte[][] expected = [.. jobs.Select(Encoded)];
        var results = new byte[8][][];
        using var start = new Barrier(results.Length);
        Thread[] workers =
        [
            .. Enumerable
                .Range(0, results.Length)
                .Select(t => new Thread(() =>
                {
                    start.SignalAndWait();
                    results[t] = [.. Enumerable.Range(0, jobs.Length).Select(i => Encoded(jobs[(i + t) % jobs.Length]))];
                })),
        ];
        foreach (Thread worker in workers)
            worker.Start();
        foreach (Thread worker in workers)
            worker.Join();

        for (int t = 0; t < results.Length; t++)
            Assert.Equal(Enumerable.Range(0, jobs.Length).Select(i => expected[(i + t) % jobs.Length]), results[t]);

        static byte[] Encoded((string Name, HeicEncoderOptions Options) job)
        {
            using PixelBuffer source = HeicStills.Source(job.Name);
            return HeicStills.Encode(source, job.Options);
        }
    }

    // Encodes with a token that the given request for memory cancels, and counts the requests.
    private static int Requests(PixelBuffer source, HeicEncoderOptions options, Stream output, int cancelAt, out Exception? error)
    {
        using var cancellation = new CancellationTokenSource();
        int requests = 0;
        AllocationHook.Requested = _ =>
        {
            if (++requests == cancelAt)
                cancellation.Cancel();
        };
        try
        {
            error = Record.Exception(() => Encode(output, source, options, cancellation.Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        return requests;
    }

    private static void Encode(
        Stream output,
        PixelBuffer source,
        HeicEncoderOptions options,
        CancellationToken cancellationToken
    ) => HeicStillEncoder.Encode([new EncodeFrame(source)], output, options, cancellationToken);

    private sealed class FullStream : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => throw new IOException("The disk is full.");

        public override void Write(ReadOnlySpan<byte> buffer) => throw new IOException("The disk is full.");
    }
}
