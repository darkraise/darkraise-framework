using System.Text.Json.Nodes;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.Imaging.Tests.Codecs.Jbig2;
using Darkraise.IO;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Serving;

// The meter and AllocationHook are process-wide, so the tests that read them run with nothing else.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ServingMemoryGroup
{
    public const string Name = "ServingMemory";
}

[Collection(ServingMemoryGroup.Name)]
[Trait("Category", "ServingMemory")]
public sealed class ServeBudgetTests
{
    private const long Budget = 268_435_456;

    [Fact]
    public void Reservation_counts_every_term()
    {
        ImageInfo info = new()
        {
            FormatId = "jpeg",
            Width = 4000,
            Height = 3000,
            PixelFormat = PixelFormat.Rgb8,
            BitsPerSample = 8,
            Exif = new byte[1000],
            Xmp = new byte[500],
        };
        ServeOutput small = WebP(256) with { Metadata = MetadataScope.All };
        var request = new ServeRequest { Outputs = [small, WebP(1024)] };
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        ServePlan plan = ServePlanner.Plan(info, request, codecs);

        BudgetReservation reservation = ServeBudget.Reserve(plan, info, 3_000_000, request);

        long expected = 0;
        for (int index = 0; index < 2; index++)
        {
            ServeOutput output = request.Outputs[index];
            SizeI target = plan.Outputs[index].TargetSize;
            long pixels = (long)target.Width * target.Height;
            long kept = index == 0 ? 1500 : 0;
            long cap = (long)Math.Ceiling(2.0 * pixels) + ServeBudget.EncodedOverheadBytes + kept;
            Assert.Equal(cap, reservation.EncodedCap(index));
            long outputBytes =
                (pixels * 3) // the target buffer, Rgb8, allocated exactly
                + RentedLength.Of(pixels * 4) // the conversion copy to WebP's Rgba8 or Bgra8, pooled
                + ResamplingSink.MemoryBound(
                    new SizeI(4000, 3000),
                    target,
                    PixelFormat.Rgb8,
                    new ResampleOptions { SourceRegion = new RectI(0, 0, 4000, 3000) }
                )
                + ColorConvertingSink.MemoryBound(PixelFormat.Rgb8, target.Width)
                + (long)Math.Ceiling(74.25 * pixels) // WebP lossy at quality 75: working bytes
                + RoundUpToChunk(cap) // the encoded output's stream
                + kept; // one copy of each kept metadata block
            Assert.Equal(outputBytes, reservation.PerOutput[index]);
            expected += outputBytes;
        }

        expected +=
            (2 * 1500) // the blocks Identify and Decode each return
            + 3_000_000 // the source, once
            + 65_536
            + (64L * 4000 * 3) // JPEG's allowance: fixed bytes and 64 decoded rows
            + ServeBudget.ServingFixedBytes;
        Assert.Equal(expected, reservation.Total);
        Assert.Equal(Budget - expected, reservation.DecoderShare);
    }

    [Fact]
    public void Refuses_before_decoding()
    {
        var codec = new FakeCodec(4096, 4096);
        using IByteSource source = FakeCodec.Source();
        var request = new ServeRequest { Outputs = [WebP(4096)], MemoryBudget = 1_048_576 };

        var error = Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(source, request, codec.Registry()));

        Assert.Contains("memory budget of 1048576 bytes", error.Message, StringComparison.Ordinal);
        Assert.Matches(@"Serving needs \d+ bytes before decoding", error.Message);
        Assert.Equal(1, codec.Identifies);
        Assert.Equal(0, codec.Decodes);
    }

    [Fact]
    public void A_gif_of_2048_pixels_a_side_fits_the_default_budget()
    {
        ImageInfo info = new()
        {
            FormatId = "jpeg",
            Width = 4000,
            Height = 4000,
            PixelFormat = PixelFormat.Rgb8,
            BitsPerSample = 8,
        };
        var gif = new ServeOutput
        {
            Destination = Stream.Null,
            FormatId = "gif",
            Size = new SizeI(2048, 2048),
        };
        var request = new ServeRequest { Outputs = [gif] };
        ServePlan plan = ServePlanner.Plan(info, request, CodecRegistry.CreateDefault());

        BudgetReservation reservation = ServeBudget.Reserve(plan, info, 3_000_000, request);

        Assert.Equal(256L * 1024 * 1024, request.MemoryBudget);
        Assert.True(reservation.DecoderShare > 0);
    }

    // The fake above counts calls; this counts the bytes the framework's own codecs read before the refusal.
    [Theory]
    [InlineData("png")]
    [InlineData("jpeg")]
    [InlineData("webp")]
    [InlineData("tiff")]
    public void A_refusal_reads_no_pixel_data(string formatId)
    {
        CodecRegistry codecs = CodecRegistry.CreateDefault();
        using var picture = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(
            1024,
            1024,
            formatId == "webp" ? PixelFormat.Rgba8 : PixelFormat.Rgb8
        );
        new Random(5).NextBytes(picture.GetPlane(0).Span);
        using var file = new MemoryStream();
        codecs.Find(formatId, CodecCapabilities.Encode)!.Encode([new EncodeFrame(picture)], file, new EncoderOptions(), default);
        using var source = new RecordingByteSource(ByteSource.FromMemory(file.ToArray()));
        var request = new ServeRequest { Outputs = [WebP(1024)], MemoryBudget = 1_048_576 };

        Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(source, request, codecs));

        long read = source.Reads.Sum(r => (long)r.Count);
        Assert.True(read < file.Length / 4, $"{read} bytes were asked for of the file's {file.Length}");
    }

    [Theory]
    [InlineData(2_000_000_000, 2_000_000_000, ResampleFilter.Nearest)]
    [InlineData(1, 59_000_000, ResampleFilter.Lanczos3)]
    public void Huge_targets_are_refused_before_any_weight_table(int width, int height, ResampleFilter filter)
    {
        ImageInfo info = new()
        {
            FormatId = "jpeg",
            Width = 4000,
            Height = 3000,
            PixelFormat = PixelFormat.Rgb8,
            BitsPerSample = 8,
        };
        var exact = new ServeOutput
        {
            Destination = Stream.Null,
            FormatId = "png",
            Size = new SizeI(width, height),
            Mode = ResizeMode.Exact,
            Filter = filter,
        };
        var request = new ServeRequest { Outputs = [exact] };
        ServePlan plan = ServePlanner.Plan(info, request, CodecRegistry.CreateDefault());
        long before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<ImageLimitExceededException>(() => ServeBudget.Reserve(plan, info, 1000, request));

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 16 * 1024 * 1024, "the refusal allocated a table");
    }

    [Fact]
    public void Decoder_refusal_names_the_share()
    {
        var codec = new FakeCodec(1000, 800) { Need = long.MaxValue };
        CodecRegistry codecs = codec.Registry();
        using IByteSource source = FakeCodec.Source();
        var request = new ServeRequest { Outputs = [WebP(256)], MemoryBudget = 64L * 1024 * 1024 };

        var error = Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(source, request, codecs));

        ImageInfo info = codec.Info();
        BudgetReservation reservation = ServeBudget.Reserve(
            ServePlanner.Plan(info, request, codecs),
            info,
            source.Length,
            request
        );
        long share = reservation.DecoderShare / ServingDecoderTable.For("fake").Divisor;
        Assert.Equal(share, codec.SeenDecompressedBytes);
        Assert.Contains($"share of {share} bytes", error.Message, StringComparison.Ordinal);
        Assert.Contains($"memory budget is {request.MemoryBudget} bytes", error.Message, StringComparison.Ordinal);
        Assert.Contains($"reserved {reservation.Total}", error.Message, StringComparison.Ordinal);
    }

    // An A4 page of 600 dpi under a region whose first adaptive pixel is moved: 179 million units of decoding, one a
    // pixel of the page and four of the region, and 8.7 MB of memory for the two bitmaps.
    [Fact]
    public void A_decoder_that_counts_its_work_gets_its_share_in_units()
    {
        const uint width = 4960;
        const uint height = 7016;
        using IByteSource source = ByteSource.FromMemory(
            Jbig2TestStream.File(
                Jbig2TestStream.PageInformation(0, 1, width, height),
                Jbig2TestStream.Segment(
                    1,
                    38,
                    1,
                    [],
                    Jbig2TestStream.Region(width, height, 0, 0, Jbig2TestStream.Or),
                    [0, 3, 0xFF, 0xFD, 0xFF, 2, 0xFE, 0xFD, 0xFE],
                    [0]
                )
            )
        );
        var output = new ServeOutput
        {
            Destination = Stream.Null,
            FormatId = "png",
            Size = new SizeI(100, 100),
        };
        CodecRegistry codecs = CodecRegistry.CreateDefault();

        ServedImage served = Assert.Single(Serve(32).Outputs);
        var error = Assert.Throws<ImageLimitExceededException>(() => Serve(16));

        Assert.Equal(new SizeI(71, 100), served.Size);
        ImageInfo info = codecs.Identify(source);
        ServeRequest request = Request(16);
        BudgetReservation reservation = ServeBudget.Reserve(
            ServePlanner.Plan(info, request, codecs),
            info,
            source.Length,
            request
        );
        Assert.Contains(
            $"share of {reservation.DecoderShare} bytes ({8 * reservation.DecoderShare} units of decoding): the memory budget",
            error.Message,
            StringComparison.Ordinal
        );

        ServeRequest Request(long mebibytes) => new() { Outputs = [output], MemoryBudget = mebibytes * 1024 * 1024 };
        ServeResult Serve(long mebibytes) => ImageServer.Serve(source, Request(mebibytes), codecs);
    }

    // A host's codec counts bytes, as DecodeLimits says, whatever the framework's own codec of its format counts.
    [Fact]
    public void A_hosts_codec_of_a_format_that_counts_its_work_gets_its_share_in_bytes()
    {
        var codec = new FakeCodec(1000, 800) { Id = "jbig2", Need = long.MaxValue };
        CodecRegistry codecs = codec.Registry();
        using IByteSource source = FakeCodec.Source();
        var request = new ServeRequest { Outputs = [WebP(256)], MemoryBudget = 64L * 1024 * 1024 };

        var error = Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(source, request, codecs));

        ImageInfo info = codec.Info();
        long share = ServeBudget.Reserve(ServePlanner.Plan(info, request, codecs), info, source.Length, request).DecoderShare;
        Assert.Equal(share, codec.SeenDecompressedBytes);
        Assert.Contains($"share of {share} bytes: the memory budget", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refusal_under_the_callers_own_limit_keeps_its_message()
    {
        var codec = new FakeCodec(1000, 800) { Need = long.MaxValue };
        using IByteSource source = FakeCodec.Source();
        var request = new ServeRequest
        {
            Outputs = [WebP(256)],
            Limits = DecodeLimits.Default with { MaxDecompressedBytes = 1024 },
        };

        var error = Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(source, request, codec.Registry()));

        Assert.Equal(FakeCodec.Refusal(1024), error.Message);
        Assert.Equal(1024, codec.SeenDecompressedBytes);
    }

    [Fact]
    public void A_refusal_of_another_cap_keeps_its_message_under_the_lowered_limit()
    {
        var codec = new FakeCodec(1000, 800) { Need = long.MaxValue, RefuseOtherCap = true };
        using IByteSource source = FakeCodec.Source();
        var request = new ServeRequest { Outputs = [WebP(256)], MemoryBudget = 64L * 1024 * 1024 };

        var error = Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(source, request, codec.Registry()));

        Assert.Equal(FakeCodec.FramesMessage, error.Message);
    }

    [Fact]
    public void Identify_runs_under_the_lowered_metadata_limit()
    {
        var codec = new FakeCodec(100, 100);
        using IByteSource source = FakeCodec.Source();
        var request = new ServeRequest { Outputs = [WebP(64)], MemoryBudget = 8L * 1024 * 1024 };

        _ = Record.Exception(() => ImageServer.Serve(source, request, codec.Registry()));

        Assert.Equal(Math.Min(DecodeLimits.Default.MaxMetadataBytes, request.MemoryBudget), codec.SeenMetadataBytes);
    }

    [Fact]
    public void Decoder_table_matches_measurements()
    {
        JsonObject decoders = JsonNode.Parse(File.ReadAllText(VerificationAssets.Path("serving-memory.json")))![
            "decoders"
        ]!.AsObject();
        long fixedMax = 0;
        int rowMax = 0;
        int divisorMax = 0;
        foreach ((string id, JsonNode? row) in decoders)
        {
            var measured = new DecoderAllowance(
                row!["fixedBytes"]!.GetValue<long>(),
                row["rowMultiple"]!.GetValue<int>(),
                row["divisor"]!.GetValue<int>(),
                row["unitsPerByte"]?.GetValue<int>() ?? 1
            );
            Assert.Equal(measured, ServingDecoderTable.For(id));
            fixedMax = Math.Max(fixedMax, measured.FixedBytes);
            rowMax = Math.Max(rowMax, measured.RowMultiple);
            divisorMax = Math.Max(divisorMax, measured.Divisor);
        }

        Assert.Equal(decoders.Select(pair => pair.Key).Order(), ServingDecoderTable.FormatIds.Order());
        Assert.Equal(new DecoderAllowance(fixedMax, rowMax, divisorMax), ServingDecoderTable.For("host-format"));
    }

    [Fact]
    public void Unknown_encoder_is_sixteen_bytes_per_pixel()
    {
        Assert.Equal(new EncoderCost(16, 16), ServingEncoderTable.For("host-format", new EncoderOptions()));
    }

    // Alpha is a second picture of the colour's size, so whichever quality is higher sets the row.
    [Theory]
    [InlineData(40, null, 17.5, 1.5)]
    [InlineData(40, 60, 19, 3)]
    [InlineData(40, 100, 19.25, 3.5)]
    [InlineData(100, 40, 19.25, 3.5)]
    public void The_better_quality_of_a_heic_sets_its_cost(int quality, int? alphaQuality, double working, double encoded) =>
        Assert.Equal(
            new EncoderCost(working, encoded),
            ServingEncoderTable.For("heic", new HeicEncoderOptions { Quality = quality, AlphaQuality = alphaQuality })
        );

    public static TheoryData<string, EncoderOptions, long> CodedPixels() =>
        new()
        {
            { "heic", new EncoderOptions(), 24 * 8 },
            { "avif", new EncoderOptions(), 24 * 8 },
            { "jpeg", new EncoderOptions(), 32 * 16 },
            {
                "jpeg",
                new JpegEncoderOptions { Subsampling = ChromaSubsampling.Y422 },
                32 * 16
            },
            {
                "jpeg",
                new JpegEncoderOptions { Subsampling = ChromaSubsampling.Y444 },
                24 * 8
            },
            { "webp", new EncoderOptions(), 17 * 3 },
            { "host-format", new EncoderOptions(), 17 * 3 },
        };

    [Theory]
    [MemberData(nameof(CodedPixels))]
    public void An_encoder_is_reserved_the_blocks_it_codes(string format, EncoderOptions options, long expected) =>
        Assert.Equal(expected, ServingEncoderTable.CodedPixels(format, options, new SizeI(17, 3)));

    [Theory]
    [InlineData(3000, 2000, 1024, 683, ResampleFilter.Lanczos3, false)]
    [InlineData(300, 200, 1000, 667, ResampleFilter.Lanczos3, false)]
    [InlineData(3000, 2000, 1024, 683, ResampleFilter.Nearest, false)]
    [InlineData(3000, 2000, 640, 640, ResampleFilter.Lanczos3, true)]
    public void Resampling_bound_covers_its_rentals(
        int width,
        int height,
        int targetWidth,
        int targetHeight,
        ResampleFilter filter,
        bool cover
    )
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        Assert.SkipWhen(
            MeasuredPlatform.IsDebugBuild,
            "Sink bounds are measured in Release: run tools/test.sh --project core -c Release ServeBudgetTests"
        );
        var source = new SizeI(width, height);
        var target = new SizeI(targetWidth, targetHeight);
        RectI region = cover ? ServePlanner.CoverRegion(source, target) : new RectI(0, 0, width, height);
        var options = new ResampleOptions { Filter = filter, SourceRegion = region };
        PixelFormat format = PixelFormat.Rgba8;
        byte[] row = new byte[width * 4];
        var header = new ImageHeader(source, format, 1, null, new RectI(0, 0, width, height));
        long bound = ResamplingSink.MemoryBound(source, target, format, options);

        AssertCovers(
            bound,
            meter =>
            {
                using var sink = new ResamplingSink(new Discard(), target, options);
                meter.Reset();
                sink.Begin(header);
                for (int y = 0; y < height; y++)
                    sink.WriteRows(0, y, 1, row, row.Length);
                return Math.Max(meter.Peak, meter.Current());
            }
        );
    }

    [Fact]
    public void Colour_bound_covers_its_rentals()
    {
        MeasuredPlatform.SkipUnlessLinuxX64();
        Assert.SkipWhen(
            MeasuredPlatform.IsDebugBuild,
            "Sink bounds are measured in Release: run tools/test.sh --project core -c Release ServeBudgetTests"
        );
        const int width = 1024;
        const int height = 300;
        byte[] cmyk = IccProfileBuilder.CmykTable(withB2A: true).Build();
        byte[] rows = new byte[width * 4 * height];
        new Random(5).NextBytes(rows);
        var header = new ImageHeader(new SizeI(width, height), PixelFormat.Cmyk8, 1, cmyk, new RectI(0, 0, width, height));
        long bound = ColorConvertingSink.MemoryBound(PixelFormat.Cmyk8, width);

        AssertCovers(
            bound,
            meter =>
            {
                var sink = new ColorConvertingSink(new Discard(), ColorProfile.SRgb);
                meter.Reset();
                sink.Begin(header);
                sink.WriteRows(0, 0, height, rows, width * 4);
                long peak = Math.Max(meter.Peak, meter.Current());
                GC.KeepAlive(sink);
                return peak;
            }
        );
    }

    // The heap is the test host's too: what the host keeps during a measure, up to about 110 KiB, adds to the peak and
    // never takes from it: the median of five judges the bound, with that much slack.
    private static void AssertCovers(long bound, Func<LiveBytesMeter, long> measure)
    {
        const long hostSlack = 128 * 1024;
        long[] peaks = new long[5];
        for (int attempt = 0; attempt < peaks.Length; attempt++)
        {
            // A tick of bound / 32 samples while the sink's buffers are live; the suite's 256 MiB budget ticked every
            // 8 MiB, coarser than the buffers checked, so whether a sample landed depended on timing.
            using var meter = new LiveBytesMeter(Math.Max(32L * 4096, bound));
            long peak = measure(meter);
            Assert.Null(meter.UnknownPoolOn(Environment.CurrentManagedThreadId));
            Assert.True(peak > 0, "the meter saw nothing");
            peaks[attempt] = peak;
        }

        Array.Sort(peaks);
        long median = peaks[peaks.Length / 2];
        Assert.True(bound + hostSlack >= median, $"bound {bound} is below the median of five measures, {median}");
    }

    private static long RoundUpToChunk(long bytes) =>
        (bytes + CappedBufferStream.ChunkBytes - 1) / CappedBufferStream.ChunkBytes * CappedBufferStream.ChunkBytes;

    private static ServeOutput WebP(int box) =>
        new()
        {
            Destination = Stream.Null,
            FormatId = "webp",
            Size = new SizeI(box, box),
        };

    private sealed class Discard : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }

    private sealed class FakeCodec(int width, int height) : IImageCodec
    {
        public static string Refusal(long limit) => $"The fake decoder needs more bytes; the limit is {limit}.";

        public const string FramesMessage = "The fake file has more frames than the limit of 10000.";
        private static readonly byte[] Header = "FAKE"u8.ToArray();

        public string Id { get; init; } = "fake";
        public long Need { get; init; }
        public bool RefuseOtherCap { get; init; }
        public int Identifies { get; private set; }
        public int Decodes { get; private set; }
        public long SeenDecompressedBytes { get; private set; }
        public long SeenMetadataBytes { get; private set; }

        public ImageFormatInfo Format => new(Id, "Fake", ["image/x-fake"], [".fake"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => Header.Length;

        public static IByteSource Source()
        {
            byte[] file = new byte[64];
            Header.CopyTo(file, 0);
            return ByteSource.FromMemory(file);
        }

        public CodecRegistry Registry() => CodecRegistry.CreateDefault().ToBuilder().Add(this, CodecPriority.Default + 1).Build();

        public bool Sniff(ReadOnlySpan<byte> header) => header.StartsWith(Header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
        {
            Identifies++;
            SeenMetadataBytes = limits.MaxMetadataBytes;
            return Info();
        }

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            Decodes++;
            SeenDecompressedBytes = request.Limits.MaxDecompressedBytes;
            if (RefuseOtherCap)
                throw new ImageLimitExceededException(FramesMessage);
            if (request.Limits.MaxDecompressedBytes < Need)
            {
                // As the engine's codecs word it: the need, then the limit it was checked against.
                throw new ImageLimitExceededException(Refusal(request.Limits.MaxDecompressedBytes));
            }
            return Info();
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public ImageInfo Info() =>
            new()
            {
                FormatId = Id,
                Width = width,
                Height = height,
                PixelFormat = PixelFormat.Rgba8,
                BitsPerSample = 8,
            };
    }
}
