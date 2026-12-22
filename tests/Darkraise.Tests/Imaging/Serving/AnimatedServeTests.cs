using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Serving;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Memory;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Serving;

public sealed partial class AnimatedServeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CodecRegistry Codecs = CodecRegistry.CreateDefault();
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromMilliseconds(120),
        TimeSpan.FromMilliseconds(50),
        TimeSpan.FromMilliseconds(300),
    ];

    public static TheoryData<string, string, string> Pairs
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (string source in new[] { "gif", "png", "webp" })
            {
                foreach (string output in new[] { "webp", "png", "gif", "avif" })
                {
                    foreach (string variant in new[] { "defaults", "options", "loop5" })
                        data.Add(source, output, variant);
                }
            }
            return data;
        }
    }

    [Fact]
    public void Global_gif_reservation_counts_every_frame_copy()
    {
        const int frames = 5;
        byte[] file = Animation("gif", 64, 48, [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(40), frames)], 0);
        ImageInfo info = Identify(file);
        ServeOutput local = Output("gif", 64, Stream.Null) with { Animate = true, Encoder = new GifEncoderOptions() };
        ServeOutput global = local with { Encoder = new GifEncoderOptions { Palette = GifPaletteMode.Global } };
        long Reserved(ServeOutput output)
        {
            var request = new ServeRequest { Outputs = [output] };
            return ServeBudget.Reserve(ServePlanner.Plan(info, request, Codecs), info, file.Length, request).PerOutput[0];
        }

        long pixels = 64L * 48;
        // Local pushes one frame at a time; Global buffers every frame in Rgba8 and the encoder copies each into a
        // pooled uint array, plus one for the previous frame.
        long expected = (pixels * 4 * (frames - 1)) + ((frames + 1) * RentedLength.Of(pixels) * sizeof(uint));
        Assert.Equal(expected, Reserved(global) - Reserved(local));

        using var destination = new MemoryStream();
        ServeResult result = ImageServer.Serve(
            ByteSource.FromMemory(file),
            new ServeRequest { Outputs = [global with { Destination = destination }] },
            Codecs,
            Ct
        );
        Assert.Equal(frames, result.Outputs[0].FrameCount);
        Assert.Equal(frames, Identify(destination.ToArray()).FrameCount);
    }

    [Fact]
    public void Avif_delays_clamp_and_the_total_saturates()
    {
        TimeSpan fiftyDays = TimeSpan.FromDays(50);
        var frames = new List<EncodeFrame>();
        for (int index = 0; index < 3; index++)
            frames.Add(new EncodeFrame(Fill(16, 16, index), fiftyDays));
        byte[] file;
        try
        {
            file = Encode("avif", frames, new AvifEncoderOptions { Speed = 9, LoopCount = int.MaxValue });
        }
        finally
        {
            foreach (EncodeFrame frame in frames)
                frame.Buffer.Dispose();
        }

        (_, _, IReadOnlyList<TimeSpan> delays) = AvifTiming(file);
        Assert.All(delays, delay => Assert.Equal(TimeSpan.FromMilliseconds(uint.MaxValue), delay));
        int mvhd = file.AsSpan().IndexOf("mvhd"u8) - 4;
        Assert.Equal(ulong.MaxValue, BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(mvhd + 32)));
        Assert.Equal(TimeSpan.FromMilliseconds(uint.MaxValue), OutputEncoder.Delay("avif", fiftyDays));
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Keeps_delays_and_loops(string sourceFormat, string outputFormat, string variant)
    {
        byte[] file = Animation(sourceFormat, 24, 16, Delays, loopCount: 3);
        AnimationInfo sourceTiming = Identify(file).Animation!;
        var animated = new MemoryStream();
        var still = new MemoryStream();
        ServeOutput output = Output(outputFormat, 16, animated) with
        {
            Animate = true,
            Encoder = variant == "options" ? OptionsFor(outputFormat) : null,
            LoopCount = variant == "loop5" ? 5 : null,
        };
        var request = new ServeRequest { Outputs = [output, Output("png", 16, still)] };

        ServeResult result = ImageServer.Serve(ByteSource.FromMemory(file), request, Codecs, Ct);

        (int frames, int loops, IReadOnlyList<TimeSpan> delays) =
            outputFormat == "avif" ? AvifTiming(animated.ToArray()) : Timing(Identify(animated.ToArray()));
        Assert.Equal(3, frames);
        Assert.Equal(3, result.Outputs[0].FrameCount);
        Assert.Equal(0, result.Outputs[0].DroppedFrames);
        Assert.Equal(Identify(file).FrameCount - 1, result.Outputs[1].DroppedFrames);
        Assert.Equal(variant == "loop5" ? 5 : sourceTiming.LoopCount, loops);
        Assert.Equal(sourceTiming.FrameDelays.Select(delay => Precision(outputFormat, delay)), delays);

        var alone = new MemoryStream();
        ImageServer.Serve(ByteSource.FromMemory(file), new ServeRequest { Outputs = [Output("png", 16, alone)] }, Codecs, Ct);
        Assert.Equal(alone.ToArray(), still.ToArray());
    }

    [Fact]
    public void Max_output_frames()
    {
        TimeSpan[] delays = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(100), 10)];
        byte[] file = Animation("gif", 24, 16, delays, loopCount: 0);
        var output = new MemoryStream();
        var request = new ServeRequest { Outputs = [Output("webp", 24, output) with { Animate = true }], MaxOutputFrames = 2 };

        ServeResult result = ImageServer.Serve(ByteSource.FromMemory(file), request, Codecs, Ct);

        Assert.Equal(2, Identify(output.ToArray()).FrameCount);
        Assert.Equal(2, result.Outputs[0].FrameCount);
        Assert.Equal(8, result.Outputs[0].DroppedFrames);

        var uncounted = new UncountedGif();
        CodecRegistry codecs = CodecRegistry.CreateDefault().ToBuilder().Add(uncounted, CodecPriority.Default + 1).Build();
        var unknown = new MemoryStream();
        request = request with { Outputs = [Output("webp", 24, unknown) with { Animate = true }] };

        result = ImageServer.Serve(ByteSource.FromMemory(file), request, codecs, Ct);

        Assert.True(uncounted.Decodes > 0);
        Assert.Equal(2, Identify(unknown.ToArray()).FrameCount);
        Assert.Null(result.Outputs[0].DroppedFrames);
    }

    [Fact]
    public void One_kept_frame_is_a_still()
    {
        using PixelBuffer frame = Fill(24, 16, 0);
        byte[] oneFrame = PushedApng([new EncodeFrame(frame, TimeSpan.FromMilliseconds(80))]);
        Assert.NotNull(Identify(oneFrame).Animation);
        byte[] expected = Encode("webp", frame, new EncoderOptions());

        var fromApng = new MemoryStream();
        ServeResult apng = ImageServer.Serve(
            ByteSource.FromMemory(oneFrame),
            new ServeRequest { Outputs = [Output("webp", 24, fromApng) with { Animate = true }] },
            Codecs,
            Ct
        );

        byte[] gif = Animation("gif", 24, 16, Delays, loopCount: 0);
        using PixelBuffer gifFrame = DecodeFirst(gif);
        var fromGif = new MemoryStream();
        ServeResult limited = ImageServer.Serve(
            ByteSource.FromMemory(gif),
            new ServeRequest { Outputs = [Output("webp", 24, fromGif) with { Animate = true }], MaxOutputFrames = 1 },
            Codecs,
            Ct
        );

        Assert.Equal(expected, fromApng.ToArray());
        Assert.Equal(1, apng.Outputs[0].FrameCount);
        Assert.Equal(Encode("webp", gifFrame, new EncoderOptions()), fromGif.ToArray());
        Assert.Equal(1, limited.Outputs[0].FrameCount);
        Assert.Equal(2, limited.Outputs[0].DroppedFrames);
    }

    [Fact]
    public void Clamps_out_of_range_values()
    {
        TimeSpan[] delays = [TimeSpan.FromSeconds(700), TimeSpan.FromMilliseconds(100)];
        byte[] file = Animation("png", 24, 16, delays, loopCount: 70_000);
        Assert.Equal(70_000, Identify(file).Animation!.LoopCount);
        var webp = new MemoryStream();
        var gif = new MemoryStream();
        var request = new ServeRequest
        {
            Outputs = [Output("webp", 24, webp) with { Animate = true }, Output("gif", 24, gif) with { Animate = true }],
        };

        ImageServer.Serve(ByteSource.FromMemory(file), request, Codecs, Ct);

        Assert.Equal(65_535, Identify(webp.ToArray()).Animation!.LoopCount);
        Assert.Equal(TimeSpan.FromMilliseconds(655_350), Identify(gif.ToArray()).Animation!.FrameDelays[0]);
    }

    [Theory]
    [InlineData("webp")]
    [InlineData("avif")]
    public void Retained_bytes_hit_the_cap(string format)
    {
        TimeSpan[] delays = [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(100), 4)];
        byte[] file = Animation("png", 256, 256, delays, loopCount: 0, noise: true);
        ServeOutput output = Output(format, 256, new MemoryStream()) with
        {
            Animate = true,
            Encoder = format == "avif" ? new AvifEncoderOptions { Speed = 9 } : null,
        };
        var request = new ServeRequest { Outputs = [output] };

        ImageLimitExceededException error;
        int framesStarted = 0;
        using (ServingEncoderTable.OverrideForTest(format, new EncoderCost(12, 0.01)))
        using (ServingTestSeams.Observe(rows: (index, y, _) => framesStarted += index == 0 && y == 0 ? 1 : 0))
        {
            error = Assert.Throws<ImageLimitExceededException>(() =>
                ImageServer.Serve(ByteSource.FromMemory(file), request, Codecs, Ct)
            );
        }

        // Frame k is added as frame k + 1 begins and the last one at finish: a check made only at finish would let all
        // four frames reach the chain first.
        Assert.InRange(framesStarted, 1, 3);
        Assert.Contains("Output 0", error.Message, StringComparison.Ordinal);
        Match held = HeldBytes().Match(error.Message);
        Assert.True(held.Success, error.Message);
        Assert.True(long.Parse(held.Groups[1].Value, CultureInfo.InvariantCulture) > 0, error.Message);
    }

    [Trait("Category", "ServingMemory")]
    [Fact]
    public void Largest_case_fits_and_the_big_one_is_refused()
    {
        JsonNode largest = JsonNode.Parse(File.ReadAllText(VerificationAssets.Path("serving-memory.json")))!["largestAnimated"]!;
        string format = (string)largest["format"]!;
        int width = (int)largest["width"]!;
        int height = (int)largest["height"]!;
        int frames = (int)largest["frames"]!;
        int tier = (int)largest["tier"]!;
        const long Budget = 268_435_456;
        string directory = Path.Combine(Path.GetTempPath(), "darkraise-animated-serve-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            // (a) The GIF decoder's charge for k full-canvas frames, fitted from 2 and 4 frames, plus Serving's
            // reservation with the worst-case source of one byte per frame pixel, fits the budget at n and not at n + 1.
            long charged2 = Charged(directory, format, width, height, 2);
            long charged4 = Charged(directory, format, width, height, 4);
            long perFrame = (charged4 - charged2) / 2;
            long fixedCharge = charged2 - (2 * perFrame);
            ImageInfo two = Codecs.Identify(
                ByteSource.FromMemory(File.ReadAllBytes(Path.Combine(directory, $"charge-2.{format}"))),
                DecodeLimits.Default,
                null,
                Ct
            );
            var request = new ServeRequest { Outputs = [Output("webp", tier, Stream.Null) with { Animate = true }] };
            long Needed(int k)
            {
                ImageInfo info = two with { FrameCount = k };
                ServePlan plan = ServePlanner.Plan(info, request, Codecs);
                long reserved = ServeBudget
                    .Reserve(plan, info, (long)k * width * height, request with { MemoryBudget = long.MaxValue })
                    .Total;
                return reserved + fixedCharge + (k * perFrame);
            }
            int largestFitting = Enumerable.Range(1, 1000).Last(k => Needed(k) <= Budget);
            Assert.True(
                Needed(frames) <= Budget,
                $"{frames} frames need {Needed(frames)}; the largest that fits is {largestFitting} (charge {fixedCharge} + {perFrame} per frame)"
            );
            Assert.True(
                Needed(frames + 1) > Budget,
                $"{frames + 1} frames need {Needed(frames + 1)}; the largest that fits is {largestFitting}"
            );

            // (b) That case serves under the default budget.
            string path = Path.Combine(directory, "largest." + format);
            File.WriteAllBytes(
                path,
                Animation(format, width, height, [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(40), frames)], 0, solid: true)
            );
            string json = $$"""{"outputs": [{"format": "webp", "size": {{tier}}, "animate": true}]}""";

            MemoryProbeResult result = MemoryProbeRunner.Run("serve", "--source", path, "--request", json);

            Assert.Equal("ok", result.Outcome);
            Assert.True(result.Peak <= result.Budget, $"peak {result.Peak} above the budget {result.Budget}");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }

        // (c) A 300-frame animated WebP of full frames is refused.
        byte[] big = Animation("webp", 1024, 576, [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(40), 300)], 0, solid: true);
        var refused = new ServeRequest { Outputs = [Output("webp", 1024, Stream.Null) with { Animate = true }] };
        Assert.Throws<ImageLimitExceededException>(() => ImageServer.Serve(ByteSource.FromMemory(big), refused, Codecs, Ct));
    }

    // The smallest decompressed-bytes limit a decode of every frame of a generated full-canvas animation accepts.
    private static long Charged(string directory, string format, int width, int height, int frames)
    {
        string path = Path.Combine(directory, $"charge-{frames}.{format}");
        File.WriteAllBytes(
            path,
            Animation(format, width, height, [.. Enumerable.Repeat(TimeSpan.FromMilliseconds(40), frames)], 0, solid: true)
        );
        MemoryProbeResult result = MemoryProbeRunner.Run("decode", "--source", path, "--frames", "--stop-after", "1000000");
        Assert.Equal("ok", result.Outcome);
        Assert.Equal(frames, result.DetailNumber("framesDecoded"));
        return result.DetailNumber("charged");
    }

    [GeneratedRegex(@"\(\d+ written, (\d+) held by the encoder\)")]
    private static partial Regex HeldBytes();

    // A delay as the output's file stores it: WebP whole milliseconds, GIF centiseconds, PNG milliseconds up to 65,535.
    private static TimeSpan Precision(string format, TimeSpan delay) =>
        format switch
        {
            "gif" => TimeSpan.FromMilliseconds(delay.Ticks / (TimeSpan.TicksPerMillisecond * 10) * 10),
            "png" when delay.Ticks / TimeSpan.TicksPerMillisecond > ushort.MaxValue => TimeSpan.FromSeconds(
                delay.Ticks / TimeSpan.TicksPerSecond
            ),
            _ => TimeSpan.FromMilliseconds(delay.Ticks / TimeSpan.TicksPerMillisecond),
        };

    private static EncoderOptions OptionsFor(string format) =>
        format switch
        {
            "webp" => new WebPEncoderOptions { Lossless = true },
            "png" => new PngEncoderOptions(),
            "avif" => new AvifEncoderOptions { Speed = 9, Quality = 80 },
            _ => new GifEncoderOptions(),
        };

    private static (int, int, IReadOnlyList<TimeSpan>) Timing(ImageInfo info) =>
        (info.FrameCount ?? 1, info.Animation!.LoopCount, info.Animation.FrameDelays);

    // Read from the boxes rather than through the AVIF decoder: the sample count from stsz, the delays from stts at
    // mdhd's timescale, and the plays from mvhd's duration over the frames' (indefinite means forever).
    private static (int, int, IReadOnlyList<TimeSpan>) AvifTiming(byte[] file)
    {
        int Box(string type) => file.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(type)) - 4;
        uint U32(int at) => BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
        ulong U64(int at) => BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(at));
        int frames = (int)U32(Box("stsz") + 16);
        int mdhd = Box("mdhd");
        uint timescale = U32(mdhd + 28);
        ulong framesDuration = U64(mdhd + 32);
        ulong total = U64(Box("mvhd") + 32);
        var delays = new List<TimeSpan>();
        int stts = Box("stts");
        for (uint e = 0, count = U32(stts + 12); e < count; e++)
        {
            uint run = U32(stts + 16 + (int)(8 * e));
            long delta = U32(stts + 20 + (int)(8 * e));
            for (uint r = 0; r < run; r++)
                delays.Add(TimeSpan.FromTicks(delta * TimeSpan.TicksPerSecond / timescale));
        }
        return (frames, total == ulong.MaxValue ? 0 : (int)(total / framesDuration), delays);
    }

    private static ServeOutput Output(string format, int box, Stream destination) =>
        new()
        {
            Destination = destination,
            FormatId = format,
            Size = new SizeI(box, box),
        };

    private static byte[] Animation(
        string format,
        int width,
        int height,
        TimeSpan[] delays,
        int loopCount,
        bool noise = false,
        bool solid = false
    )
    {
        var frames = new List<EncodeFrame>();
        for (int index = 0; index < delays.Length; index++)
            frames.Add(new EncodeFrame(Fill(width, height, index, noise, solid), delays[index]));
        try
        {
            EncoderOptions options = format switch
            {
                "gif" => new GifEncoderOptions { LoopCount = loopCount },
                "png" => new PngEncoderOptions { LoopCount = loopCount },
                _ => new WebPEncoderOptions { LoopCount = loopCount, Lossless = true },
            };
            using var output = new MemoryStream();
            Codecs.Encode(format, frames, output, options, Ct);
            return output.ToArray();
        }
        finally
        {
            foreach (EncodeFrame frame in frames)
                frame.Buffer.Dispose();
        }
    }

    // Opaque frames that differ in every pixel from one frame to the next.
    private static PixelBuffer Fill(int width, int height, int frame, bool noise = false, bool solid = false)
    {
        var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        uint state = (uint)(frame + 1) * 2654435761u;
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < width; x++)
            {
                Span<byte> pixel = row.Slice(x * 4, 4);
                if (noise)
                {
                    state = (state * 1664525u) + 1013904223u;
                    pixel[0] = (byte)(state >> 24);
                    pixel[1] = (byte)(state >> 16);
                    pixel[2] = (byte)(state >> 8);
                }
                else if (solid)
                {
                    pixel[0] = (byte)(frame * 37);
                    pixel[1] = (byte)(frame * 91);
                    pixel[2] = (byte)(frame * 53);
                }
                else
                {
                    pixel[0] = (byte)((x * 255 / Math.Max(1, width - 1)) ^ (frame * 64));
                    pixel[1] = (byte)((y * 255 / Math.Max(1, height - 1)) + (frame * 40) + 20);
                    pixel[2] = (byte)((frame * 80) + 30);
                }
                pixel[3] = 255;
            }
        }
        return buffer;
    }

    private static byte[] PushedApng(IReadOnlyList<EncodeFrame> frames)
    {
        using var output = new MemoryStream();
        using (IPushEncodeSession session = ((IPushEncodingCodec)new PngCodec()).BeginPush(output, new PngEncoderOptions(), Ct))
        {
            foreach (EncodeFrame frame in frames)
                session.Add(frame);
            session.Finish();
        }
        return output.ToArray();
    }

    private static byte[] Encode(string format, IReadOnlyList<EncodeFrame> frames, EncoderOptions options)
    {
        using var output = new MemoryStream();
        Codecs.Encode(format, frames, output, options, Ct);
        return output.ToArray();
    }

    private static byte[] Encode(string format, PixelBuffer image, EncoderOptions options)
    {
        using var output = new MemoryStream();
        Codecs.Encode(format, [new EncodeFrame(image)], output, options, Ct);
        return output.ToArray();
    }

    private static PixelBuffer DecodeFirst(byte[] file)
    {
        using var sink = new BufferSink();
        Codecs.Decode(ByteSource.FromMemory(file), new DecodeRequest(), sink, null, Ct);
        return sink.TakeBuffer();
    }

    private static ImageInfo Identify(byte[] file) =>
        Codecs.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, null, Ct);

    // GIF as a codec that cannot tell its frame count without a full scan.
    private sealed class UncountedGif : IImageCodec
    {
        private readonly GifCodec _gif = new();

        public int Decodes { get; private set; }

        public ImageFormatInfo Format { get; } = new("gif-uncounted", "Uncounted GIF", ["image/x-uncounted"], [".ugif"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => _gif.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _gif.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _gif.Identify(source, limits, cancellationToken) with
            {
                FrameCount = null,
            };

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => _gif.Decode(source, request, sink, cancellationToken) with { FrameCount = null };

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            Decodes++;
            return _gif.DecodeFrames(source, request, sink, cancellationToken) with { FrameCount = null };
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }
}
