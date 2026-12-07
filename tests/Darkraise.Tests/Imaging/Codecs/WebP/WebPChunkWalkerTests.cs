using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class WebPChunkWalkerTests
{
    private static WebPFile Walk(byte[] file, DecodeLimits? limits = null, CancellationToken token = default)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return WebPChunkWalker.Walk(source, limits ?? DecodeLimits.Default, token);
    }

    private static ImageInfo Identify(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return new WebPCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
    }

    // Three frames on an 8x8 canvas: (0,0,4,4) VP8, (2,2,3,5) ALPH and VP8, (0,6,1,1) VP8L.
    private static WebPStreamBuilder ThreeFrames(int loopCount = 0) =>
        new WebPStreamBuilder()
            .Vp8X(8, 8, animation: true)
            .Anim(loopCount)
            .BeginAnmf(0, 0, 4, 4, 0, blend: true, dispose: false)
            .Vp8(4, 4)
            .EndAnmf()
            .BeginAnmf(2, 2, 3, 5, 1, blend: false, dispose: true)
            .Alph()
            .Vp8(3, 5)
            .EndAnmf()
            .BeginAnmf(0, 6, 1, 1, 16_777_215, blend: true, dispose: true)
            .Vp8L(1, 1)
            .EndAnmf();

    [Fact]
    public void Walk_records_frames()
    {
        WebPStreamBuilder builder = ThreeFrames();
        WebPFile file = Walk(builder.Build());

        Assert.True(file.IsAnimation);
        Assert.Equal((8, 8), (file.CanvasWidth, file.CanvasHeight));
        Assert.Empty(file.Warnings);
        var anmf = builder.Chunks.Where(c => c.FourCc == "ANMF").ToArray();
        WebPStreamBuilder.BuiltChunk alph = builder.Find("ALPH");
        WebPStreamBuilder.BuiltChunk vp8a = builder.Find("VP8 ");
        WebPStreamBuilder.BuiltChunk vp8b = builder.Find("VP8 ", 1);
        WebPStreamBuilder.BuiltChunk vp8l = builder.Find("VP8L");
        WebPFrameRecord[] expected =
        [
            new(anmf[0].Header, 0, 0, 4, 4, 0, true, false, -1, 0, vp8a.Data, (int)vp8a.Size, false, false),
            new(anmf[1].Header, 2, 2, 3, 5, 1, false, true, alph.Data, (int)alph.Size, vp8b.Data, (int)vp8b.Size, false, false),
            new(anmf[2].Header, 0, 6, 1, 1, 16_777_215, true, true, -1, 0, vp8l.Data, (int)vp8l.Size, true, false),
        ];
        Assert.Equal(expected, file.Frames);
        Assert.Equal(
            builder.Chunks.Select(c => (c.FourCc, c.Header, c.Size)),
            file.Chunks.Select(c => (c.FourCc, c.Offset, c.Size))
        );
    }

    // A still is one frame at the origin, its canvas from the bitstream header or from VP8X.
    [Theory]
    [InlineData("vp8l", 6, 5)]
    [InlineData("vp8", 40, 24)]
    [InlineData("vp8x-alph-vp8", 33, 17)]
    public void Still_frame_records(string name, int width, int height)
    {
        WebPStreamBuilder builder = name switch
        {
            "vp8l" => new WebPStreamBuilder().Vp8L(width, height),
            "vp8" => new WebPStreamBuilder().Vp8(width, height),
            _ => new WebPStreamBuilder().Vp8X(width, height, alpha: true).Alph(4).Vp8(width, height),
        };
        WebPFile file = Walk(builder.Build());

        bool lossless = name == "vp8l";
        WebPStreamBuilder.BuiltChunk image = builder.Find(lossless ? "VP8L" : "VP8 ");
        (long alphaOffset, int alphaSize) = name == "vp8x-alph-vp8" ? (builder.Find("ALPH").Data, 5) : (-1L, 0);
        Assert.False(file.IsAnimation);
        Assert.Equal((width, height), (file.CanvasWidth, file.CanvasHeight));
        Assert.Empty(file.Warnings);
        var expected = new WebPFrameRecord(
            -1,
            0,
            0,
            width,
            height,
            0,
            false,
            false,
            alphaOffset,
            alphaSize,
            image.Data,
            (int)image.Size,
            lossless,
            false
        );
        Assert.Equal(expected, Assert.Single(file.Frames));
    }

    // A third-party tool's shape: an unknown chunk between ANIM and the frames, an offset frame, a lossy frame with
    // alpha, and trailing metadata.
    [Fact]
    public void Animation_with_unknown_and_trailing_chunks()
    {
        byte[] bytes = new WebPStreamBuilder()
            .Vp8X(64, 48, animation: true, alpha: true)
            .Anim(3)
            .Unknown("XYZW", 3)
            .BeginAnmf(10, 4, 20, 10, 120, blend: true, dispose: true)
            .Vp8L(20, 10)
            .EndAnmf()
            .BeginAnmf(0, 0, 16, 8, 40, blend: false)
            .Alph(4)
            .Vp8(16, 8)
            .EndAnmf()
            .Unknown("EXIF", 2)
            .Build();

        WebPFile file = Walk(bytes);

        Assert.True(file.IsAnimation);
        Assert.Equal((64, 48, 3), (file.CanvasWidth, file.CanvasHeight, file.LoopCount));
        Assert.Empty(file.Warnings);
        (int, int, int, int, int, bool, bool, bool, bool)[] expected =
        [
            (10, 4, 20, 10, 120, true, true, true, false),
            (0, 0, 16, 8, 40, false, false, false, true),
        ];
        Assert.Equal(
            expected,
            file.Frames.Select(f =>
                (f.X, f.Y, f.Width, f.Height, f.DurationMs, f.Blend, f.DisposeToBackground, f.Lossless, f.AlphaOffset >= 0)
            )
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(65_535)]
    public void Identify_reports_animation_loop_and_still(int loopCount)
    {
        ImageInfo animation = Identify(ThreeFrames(loopCount).Build());
        Assert.Equal(3, animation.FrameCount);
        Assert.Equal(loopCount, animation.Animation!.LoopCount);
        Assert.Equal(
            new[] { TimeSpan.Zero, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(16_777_215) },
            animation.Animation.FrameDelays
        );

        byte[][] stills = [new WebPStreamBuilder().Vp8(6, 5).Build(), new WebPStreamBuilder().Vp8X(6, 5).Vp8L(6, 5).Build()];
        foreach (byte[] still in stills)
        {
            ImageInfo info = Identify(still);
            Assert.Equal((1, 6, 5), (info.FrameCount, info.Width, info.Height));
            Assert.Null(info.Animation);
            Assert.Equal(PixelFormat.Rgba8, info.PixelFormat);
            Assert.Equal(8, info.BitsPerSample);
        }

        byte[] oneFrame = new WebPStreamBuilder()
            .Vp8X(4, 4, animation: true)
            .Anim(2)
            .BeginAnmf(0, 0, 4, 4, 70)
            .Vp8(4, 4)
            .EndAnmf()
            .Build();
        ImageInfo single = Identify(oneFrame);
        Assert.Equal(1, single.FrameCount);
        Assert.Equal(2, single.Animation!.LoopCount);
        Assert.Equal(new[] { TimeSpan.FromMilliseconds(70) }, single.Animation.FrameDelays);
    }

    // Row (l): every probe of the record, rebuilt at the generator's cut point (webp_generate.py, row (l)). Stills take
    // libwebp's outcome from the record; libwebp refuses every cut animation, so theirs are spec §3's counts.
    private static readonly Dictionary<string, int> AnimationFrames = new()
    {
        ["r17-l-anim-frame0-data"] = 1,
        ["r17-l-anim-between"] = 1,
        ["r17-l-anim-anmf-header"] = 1,
        ["r17-l-anim-frame1-data"] = 1,
        ["r17-l-anim-frame2-data"] = 2,
    };

    private static JsonElement RowL()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "tools", "conformance", "webp_ruling17.json")))
            dir = Path.GetDirectoryName(dir);
        string path = Path.Combine(
            dir ?? throw new DirectoryNotFoundException("no tools/conformance above the tests"),
            "tools",
            "conformance",
            "webp_ruling17.json"
        );
        using JsonDocument record = JsonDocument.Parse(File.ReadAllText(path));
        return record.RootElement.GetProperty("l").Clone();
    }

    public static TheoryData<string> TruncationCases() =>
        [.. RowL().GetProperty("probes").EnumerateArray().Select(p => p.GetString()!)];

    // The input each probe cuts, and the chunk the input ends inside with its header's offset.
    private static (byte[] File, string FourCc, long Offset) Truncation(string probe)
    {
        WebPStreamBuilder meta = new WebPStreamBuilder()
            .Vp8X(16, 16, alpha: true)
            .Unknown("ICCP", 40)
            .Alph(20)
            .Vp8(16, 16, dataBytes: 64);
        WebPStreamBuilder lossless = new WebPStreamBuilder().Vp8L(16, 16, dataBytes: 64);
        WebPStreamBuilder anim = new WebPStreamBuilder().Vp8X(8, 8, animation: true).Anim(0);
        for (int k = 0; k < 3; k++)
            anim.BeginAnmf(0, 0, 4, 4, 40).Vp8(4, 4, dataBytes: 32).EndAnmf();
        WebPStreamBuilder.BuiltChunk alph = meta.Find("ALPH");
        WebPStreamBuilder.BuiltChunk vp8 = meta.Find("VP8 ");
        WebPStreamBuilder.BuiltChunk vp8l = lossless.Find("VP8L");
        long[] anmf = [.. anim.Chunks.Where(c => c.FourCc == "ANMF").Select(c => c.Header)];
        return probe.Replace("r17-l-", "", StringComparison.Ordinal) switch
        {
            "still-riff-header" => (meta.Build(7), "RIFF", 0),
            "still-vp8x" => (meta.Build(20), "VP8X", 12),
            "still-meta" => (meta.Build(30 + 20), "ICCP", 30),
            "still-alph" => (meta.Build(alph.Data + alph.Size / 2), "ALPH", alph.Header),
            "still-vp8-header" => (meta.Build(vp8.Data + 6), "VP8 ", vp8.Header),
            "still-vp8-quarter" => (meta.Build(vp8.Data + vp8.Size / 4), "VP8 ", vp8.Header),
            "still-vp8-half" => (meta.Build(vp8.Data + vp8.Size / 2), "VP8 ", vp8.Header),
            "still-vp8-last" => (meta.Build()[..^1], "VP8 ", vp8.Header),
            "still-vp8l-quarter" => (lossless.Build(vp8l.Data + vp8l.Size / 4), "VP8L", vp8l.Header),
            "still-vp8l-half" => (lossless.Build(vp8l.Data + vp8l.Size / 2), "VP8L", vp8l.Header),
            "still-vp8l-last" => (lossless.Build(vp8l.Data + vp8l.Size - 1), "VP8L", vp8l.Header),
            "anim-frame0-data" => (anim.Build(anmf[0] + 8 + 16 + 20), "VP8 ", anim.Find("VP8 ", 0).Header),
            "anim-between" => (anim.Build(anmf[1]), "RIFF", 0),
            "anim-anmf-header" => (anim.Build(anmf[1] + 8 + 6), "ANMF", anmf[1]),
            "anim-frame1-data" => (anim.Build(anmf[1] + 8 + 16 + 20), "VP8 ", anim.Find("VP8 ", 1).Header),
            "anim-frame2-data" => (anim.Build(anmf[2] + 8 + 16 + 20), "VP8 ", anim.Find("VP8 ", 2).Header),
            _ => throw new ArgumentOutOfRangeException(nameof(probe), probe, "a row (l) probe this test does not rebuild"),
        };
    }

    [Theory]
    [MemberData(nameof(TruncationCases))]
    public void Truncation_points(string probe)
    {
        JsonElement outcome = RowL().GetProperty("outcomes").GetProperty(probe);
        (byte[] file, string fourCc, long offset) = Truncation(probe);
        bool animation = probe.StartsWith("r17-l-anim", StringComparison.Ordinal);
        if (!animation && outcome.GetProperty("exit").GetInt32() == 2)
        {
            Assert.Throws<MalformedFileException>(() => Walk(file));
            return;
        }

        int frames = animation ? AnimationFrames[probe] : outcome.GetProperty("frames").GetInt32();
        WebPFile walked = Walk(file);
        Assert.Equal(frames, walked.Frames.Count);
        Assert.Equal(!animation || probe.EndsWith("frame0-data", StringComparison.Ordinal), walked.Frames[^1].CutOff);
        DecodeWarning warning = Assert.Single(walked.Warnings);
        Assert.Equal("webp.truncated", warning.Code);
        Assert.Equal($"the input ends at byte {file.Length} inside {fourCc} at byte {offset}", warning.Message);
        ImageInfo info = Identify(file);
        Assert.Equal(frames, info.FrameCount);
        Assert.Equal(walked.Warnings, info.Warnings);
        Assert.Equal(animation, info.Animation is not null);
    }

    // Cuts the record has no probe for: after a still's image, a RIFF size past a complete file, and a later frame cut
    // after its bitstream, which does not exist either (§3).
    [Theory]
    [InlineData("still-meta-after", 1, "EXIF")]
    [InlineData("riff-larger", 1, "RIFF")]
    [InlineData("frame2-after-bitstream", 2, "UNKN")]
    public void Truncation_beyond_the_record(string name, int frames, string fourCc)
    {
        WebPStreamBuilder still = new WebPStreamBuilder().Vp8X(16, 16).Vp8(16, 16, dataBytes: 64).Unknown("EXIF", 40);
        WebPStreamBuilder anim = new WebPStreamBuilder().Vp8X(8, 8, animation: true).Anim(0);
        for (int k = 0; k < 3; k++)
            anim.BeginAnmf(0, 0, 4, 4, 40).Vp8(4, 4).Unknown("UNKN", 20).EndAnmf();
        (byte[] file, long offset) = name switch
        {
            "still-meta-after" => (still.Build(still.Find("EXIF").Data + 3), still.Find("EXIF").Header),
            "riff-larger" => (new WebPStreamBuilder().Vp8(4, 4).RiffSize(4 + 8 + 26 + 100).Build(), 0L),
            _ => (anim.Build(anim.Find("UNKN", 2).Data + 5), anim.Find("UNKN", 2).Header),
        };

        WebPFile walked = Walk(file);
        Assert.Equal(frames, walked.Frames.Count);
        Assert.False(walked.Frames[^1].CutOff);
        Assert.Equal(
            $"the input ends at byte {file.Length} inside {fourCc} at byte {offset}",
            Assert.Single(walked.Warnings).Message
        );
    }

    // A later frame the input cuts does not exist (§3), so what would refuse it complete, a second ALPH, is not read:
    // the earlier frames stay with one webp.truncated.
    [Fact]
    public void A_cut_later_frame_is_read_leniently()
    {
        WebPStreamBuilder anim = new WebPStreamBuilder().Vp8X(8, 8, animation: true, alpha: true).Anim(0);
        for (int k = 0; k < 2; k++)
            anim.BeginAnmf(0, 0, 4, 4, 40).Vp8(4, 4).EndAnmf();
        anim.BeginAnmf(0, 0, 4, 4, 40).Alph(8).Alph(8).Vp8(4, 4, dataBytes: 32).EndAnmf();
        Assert.Throws<MalformedFileException>(() => Walk(anim.Build()));

        byte[] file = anim.Build(anim.Find("VP8 ", 2).Data + 10);
        WebPFile walked = Walk(file);
        Assert.Equal(2, walked.Frames.Count);
        Assert.Equal("webp.truncated", Assert.Single(walked.Warnings).Code);
    }

    [Fact]
    public void Chunks_past_one_buffer_are_refused()
    {
        byte[] head = new WebPStreamBuilder().Vp8X(16, 16).Vp8(16, 16).Build()[..(12 + 18 + 8 + 10)];
        const long Declared = 0x9000_0000;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(4), (uint)(4 + 18 + 8 + Declared));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(12 + 18 + 4), (uint)Declared);
        using var source = new VirtualSource(head, 12 + 18 + 8 + Declared);
        Assert.Throws<ImageLimitExceededException>(() =>
            WebPChunkWalker.Walk(source, DecodeLimits.Default, CancellationToken.None)
        );
    }

    // A source of the given length that holds head and zeros after it, so a test can reach sizes past 2 GiB.
    private sealed class VirtualSource(byte[] head, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            int n = (int)Math.Clamp(length - offset, 0, destination.Length);
            destination[..n].Clear();
            if (offset < head.Length)
                head.AsSpan((int)offset, (int)Math.Min(head.Length - offset, n)).CopyTo(destination);
            return n;
        }

        public void Dispose() { }
    }

    [Theory]
    [InlineData("still-vp8-header")]
    [InlineData("still-alph")]
    [InlineData("frame0-anmf-header")]
    [InlineData("frame0-vp8-header")]
    [InlineData("frame0-alph")]
    public void Truncation_before_the_first_bitstream_header_is_malformed(string name)
    {
        WebPStreamBuilder still = new WebPStreamBuilder().Vp8X(16, 16, alpha: true).Alph(20).Vp8(16, 16, dataBytes: 64);
        WebPStreamBuilder anim = new WebPStreamBuilder()
            .Vp8X(8, 8, animation: true)
            .Anim(0)
            .BeginAnmf(0, 0, 4, 4, 0)
            .Alph()
            .Vp8(4, 4)
            .EndAnmf();
        byte[] file = name switch
        {
            "still-vp8-header" => still.Build(still.Find("VP8 ").Data + 9),
            "still-alph" => still.Build(still.Find("ALPH").Data + 5),
            "frame0-anmf-header" => anim.Build(anim.Find("ANMF").Data + 15),
            "frame0-vp8-header" => anim.Build(anim.Find("VP8 ").Data + 4),
            _ => anim.Build(anim.Find("ALPH").Data + 2),
        };
        Assert.Throws<MalformedFileException>(() => Walk(file));
    }

    public static TheoryData<string> RefusalCases() =>
        [
            "not-riff",
            "not-webp",
            "riff-header-cut",
            "vp8x-cut",
            "vp8x-short",
            "no-image",
            "canvas-mismatch",
            "frame2-short-payload",
            "frame2-sub-overrun",
            "frame2-header-bad",
            "frame2-unknown-before",
            "frame-outside",
            "anim-flag-no-anim",
            "anmf-no-flag",
            "anmf-before-anim",
            "anim-image-outside-anmf",
            "alph-only-frame",
            "canvas-area",
            "vp8-inter",
            "vp8-version-4",
            "vp8l-version-1",
            "empty",
            "rf64",
            "image-overrun",
            "anim-no-frames",
            "anmf-no-anim",
            "frame1-short-payload",
            "frame1-no-bitstream",
            "exif-only",
        ];

    private static byte[] Refusal(string name)
    {
        WebPStreamBuilder Frames2(Action<WebPStreamBuilder> third)
        {
            WebPStreamBuilder b = new WebPStreamBuilder().Vp8X(8, 8, animation: true).Anim(0);
            b.BeginAnmf(0, 0, 4, 4, 0).Vp8(4, 4).EndAnmf().BeginAnmf(0, 0, 4, 4, 0).Vp8(4, 4).EndAnmf();
            third(b);
            return b;
        }

        switch (name)
        {
            case "not-riff":
                return "RIFX\x10\0\0\0WEBPVP8 "u8.ToArray();
            case "not-webp":
                return [.. "RIFF\x10\0\0\0WEBQ"u8, .. WebPStreamBuilder.Vp8Payload(4, 4)];
            case "riff-header-cut":
                return new WebPStreamBuilder().Vp8(4, 4).Build(10);
            case "vp8x-cut":
                return new WebPStreamBuilder().Vp8X(4, 4).Vp8(4, 4).Build(12 + 8 + 6);
            case "vp8x-short":
                return new WebPStreamBuilder().Vp8X(4, 4, size: 8).Vp8(4, 4).Build();
            case "no-image":
                return new WebPStreamBuilder().Vp8X(4, 4).Unknown().Build();
            case "canvas-mismatch":
                return new WebPStreamBuilder().Vp8X(8, 8).Vp8(4, 4).Build();
            case "frame2-short-payload":
                return Frames2(b => b.Chunk("ANMF", new byte[10])).Build();
            case "frame2-sub-overrun":
                return Frames2(b => b.BeginAnmf(0, 0, 4, 4, 0).Vp8(4, 4).EndAnmf(declaredSize: 16 + 8 + 10)).Build();
            case "frame2-header-bad":
                return Frames2(b => b.BeginAnmf(0, 0, 4, 4, 0).Chunk("VP8L", new byte[] { 0x2e, 0, 0, 0, 0, 0 }).EndAnmf())
                    .Build();
            case "frame2-unknown-before":
                return Frames2(b => b.BeginAnmf(0, 0, 4, 4, 0).Unknown().Vp8(4, 4).EndAnmf()).Build();
            case "frame-outside":
                return Frames2(b => b.BeginAnmf(6, 6, 4, 4, 0).Vp8(4, 4).EndAnmf()).Build();
            case "anim-flag-no-anim":
                return new WebPStreamBuilder().Vp8X(4, 4, animation: true).Vp8(4, 4).Build();
            case "anmf-no-flag":
                return new WebPStreamBuilder().Vp8X(4, 4).Anim(0).BeginAnmf(0, 0, 4, 4, 0).Vp8(4, 4).EndAnmf().Build();
            case "anmf-before-anim":
                return new WebPStreamBuilder()
                    .Vp8X(4, 4, animation: true)
                    .BeginAnmf(0, 0, 4, 4, 0)
                    .Vp8(4, 4)
                    .EndAnmf()
                    .Anim(0)
                    .Build();
            case "anim-image-outside-anmf":
                return Frames2(b => b.Vp8(4, 4)).Build();
            case "alph-only-frame":
                return Frames2(b => b.BeginAnmf(0, 0, 4, 4, 0).Alph().EndAnmf()).Build();
            case "canvas-area":
                return new WebPStreamBuilder().Vp8X(16_777_216, 256, animation: true).Anim(0).Build();
            case "vp8-inter":
                return new WebPStreamBuilder().Chunk("VP8 ", WebPStreamBuilder.Vp8Payload(4, 4, interFrame: true)).Build();
            case "vp8-version-4":
                return new WebPStreamBuilder().Chunk("VP8 ", WebPStreamBuilder.Vp8Payload(4, 4, version: 4)).Build();
            case "empty":
                return [];
            case "rf64":
            {
                byte[] file = new WebPStreamBuilder().Vp8L(4, 4).Build();
                "RF64"u8.CopyTo(file);
                return file;
            }
            case "image-overrun":
                return new WebPStreamBuilder().Chunk("VP8L", new byte[] { 1, 2, 3, 4 }, declaredSize: 1000).Build();
            case "anim-no-frames":
                return new WebPStreamBuilder().Vp8X(8, 8, animation: true).Anim(0).Build();
            case "anmf-no-anim":
                return new WebPStreamBuilder()
                    .Vp8X(8, 8, animation: true)
                    .BeginAnmf(0, 0, 8, 8, 10, blend: false)
                    .Vp8L(8, 8)
                    .EndAnmf()
                    .Build();
            case "frame1-short-payload":
                return new WebPStreamBuilder().Vp8X(8, 8, animation: true).Anim(0).Chunk("ANMF", new byte[10]).Build();
            case "frame1-no-bitstream":
                return new WebPStreamBuilder()
                    .Vp8X(8, 8, animation: true)
                    .Anim(0)
                    .BeginAnmf(0, 0, 8, 8, 10, blend: false)
                    .EndAnmf()
                    .Build();
            case "exif-only":
                return new WebPStreamBuilder().Unknown("EXIF", 4).Build();
            case "vp8l-version-1":
                return new WebPStreamBuilder().Chunk("VP8L", WebPStreamBuilder.Vp8LPayload(4, 4, version: 1)).Build();
            default:
                throw new ArgumentOutOfRangeException(nameof(name), name, null);
        }
    }

    [Theory]
    [MemberData(nameof(RefusalCases))]
    public void Refusals(string name)
    {
        var unlimited = new DecodeLimits { MaxWidth = int.MaxValue, MaxPixels = long.MaxValue };
        Exception error = Assert.ThrowsAny<Exception>(() => Walk(Refusal(name), unlimited));
        Type expected =
            name.StartsWith("vp8", StringComparison.Ordinal) && name != "vp8x-cut" && name != "vp8x-short"
                ? typeof(UnsupportedFormatException)
                : typeof(MalformedFileException);
        Assert.IsType(expected, error);
    }

    public static TheoryData<string> RecoveryCases() =>
        [
            "riff-smaller",
            "odd-pad",
            "missing-final-pad",
            "unknown-top",
            "unknown-anmf-after",
            "dup-anim",
            "still-overrun",
            "still-stray",
            "no-bitstream",
            "size-differs",
            "alph-vp8l",
            "alph-no-flag",
        ];

    private static (byte[] File, int Frames) Recovery(string name)
    {
        switch (name)
        {
            case "riff-smaller":
            {
                byte[] file = new WebPStreamBuilder().Vp8(4, 4).Raw(new byte[8]).Build();
                byte[] trimmed = new WebPStreamBuilder().Vp8(4, 4).Build();
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(trimmed.Length - 8));
                return (file, 1);
            }
            case "odd-pad":
                return (new WebPStreamBuilder().Vp8X(4, 4).Unknown("XMP ", 5).Vp8(4, 4).Unknown("XMP ", 3).Build(), 1);
            case "missing-final-pad":
                return (FixRiffSize(new WebPStreamBuilder().Vp8X(4, 4).Vp8(4, 4).Unknown("EXIF", 3).Build()[..^1]), 1);
            case "unknown-top":
                return (new WebPStreamBuilder().Vp8X(4, 4).Unknown().Vp8(4, 4).Build(), 1);
            case "unknown-anmf-after":
                return (
                    new WebPStreamBuilder()
                        .Vp8X(4, 4, animation: true)
                        .Anim(0)
                        .BeginAnmf(0, 0, 4, 4, 0)
                        .Vp8(4, 4)
                        .Unknown()
                        .EndAnmf()
                        .Build(),
                    1
                );
            case "dup-anim":
                return (
                    new WebPStreamBuilder()
                        .Vp8X(4, 4, animation: true)
                        .Anim(3)
                        .Anim(5)
                        .BeginAnmf(0, 0, 4, 4, 0)
                        .Vp8(4, 4)
                        .EndAnmf()
                        .Build(),
                    1
                );
            case "still-overrun":
                return (new WebPStreamBuilder().Vp8X(4, 4).Vp8(4, 4).Chunk("EXIF", new byte[4], declaredSize: 400).Build(), 1);
            case "still-stray":
                return (new WebPStreamBuilder().Vp8X(4, 4).Vp8(4, 4).Raw(new byte[3]).Build(), 1);
            case "no-bitstream":
                return (ThreeFramesWith(b => b.BeginAnmf(0, 0, 4, 4, 0).Unknown().EndAnmf()).Build(), 2);
            case "size-differs":
                return (ThreeFramesWith(b => b.BeginAnmf(2, 2, 6, 6, 0).Vp8(3, 2).EndAnmf()).Build(), 3);
            case "alph-vp8l":
                return (new WebPStreamBuilder().Vp8X(4, 4, alpha: true).Alph().Vp8L(4, 4, alpha: true).Build(), 1);
            default:
                return (new WebPStreamBuilder().Vp8X(4, 4).Alph().Vp8(4, 4).Build(), 1);
        }
    }

    private static WebPStreamBuilder ThreeFramesWith(Action<WebPStreamBuilder> third)
    {
        WebPStreamBuilder b = new WebPStreamBuilder().Vp8X(8, 8, animation: true).Anim(0);
        b.BeginAnmf(0, 0, 4, 4, 0).Vp8(4, 4).EndAnmf().BeginAnmf(4, 4, 4, 4, 0).Vp8L(4, 4).EndAnmf();
        third(b);
        return b;
    }

    private static byte[] FixRiffSize(byte[] file)
    {
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(file.Length - 8));
        return file;
    }

    [Theory]
    [MemberData(nameof(RecoveryCases))]
    public void Silent_recoveries(string name)
    {
        (byte[] file, int frames) = Recovery(name);
        WebPFile walked = Walk(file);

        Assert.Empty(walked.Warnings);
        Assert.Equal(frames, walked.Frames.Count);
        if (name == "dup-anim")
            Assert.Equal(3, walked.LoopCount);
        if (name == "size-differs")
            Assert.Equal((2, 2, 3, 2), (walked.Frames[2].X, walked.Frames[2].Y, walked.Frames[2].Width, walked.Frames[2].Height));
        if (name == "alph-vp8l")
            Assert.Equal(-1, walked.Frames[0].AlphaOffset);
        if (name == "alph-no-flag")
            Assert.NotEqual(-1, walked.Frames[0].AlphaOffset);
    }

    [Fact]
    public void Limits_before_allocation()
    {
        Assert.Throws<ImageLimitExceededException>(() => Walk(ThreeFrames().Build(), new DecodeLimits { MaxFrames = 2 }));
        Assert.Equal(3, Walk(ThreeFrames().Build(), new DecodeLimits { MaxFrames = 3 }).Frames.Count);

        WebPStreamBuilder many = new WebPStreamBuilder().Vp8X(4, 4);
        for (int i = 0; i < 1_030; i++)
            many.Unknown();
        many.Vp8(4, 4);
        Assert.Throws<ImageLimitExceededException>(() => Walk(many.Build(), new DecodeLimits { MaxFrames = 1 }));
        Assert.Equal(int.MaxValue, WebPChunkWalker.MaxEntriesFor(new DecodeLimits { MaxFrames = int.MaxValue }));
        Assert.Equal(4 * 10_000 + 1_024, WebPChunkWalker.MaxEntriesFor(DecodeLimits.Default));

        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Walk(new WebPStreamBuilder().Vp8X(100, 4).Vp8(100, 4).Build(), new DecodeLimits { MaxWidth = 50 })
            );
            Assert.Throws<ImageLimitExceededException>(() =>
                Walk(new WebPStreamBuilder().Vp8(100, 100).Build(), new DecodeLimits { MaxPixels = 5_000 })
            );
            Assert.Throws<ImageLimitExceededException>(() => Walk(ThreeFrames().Build(), new DecodeLimits { MaxHeight = 7 }));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.DoesNotContain(requests, r => r > 1024);

        // Row (p): VP8L sides reach 16,384, and a canvas is bounded only by its 24-bit fields and an area below 2^32.
        var wide = new DecodeLimits { MaxWidth = int.MaxValue, MaxPixels = long.MaxValue };
        Assert.Equal(16_384, Walk(new WebPStreamBuilder().Vp8L(16_384, 1).Build(), wide).CanvasWidth);
        WebPStreamBuilder canvas = new WebPStreamBuilder()
            .Vp8X(16_384, 16, animation: true)
            .Anim(0)
            .BeginAnmf(0, 0, 4, 4, 0)
            .Vp8(4, 4)
            .EndAnmf();
        Assert.Equal(16_384, Walk(canvas.Build(), wide).CanvasWidth);
        Assert.Throws<MalformedFileException>(() =>
            Walk(new WebPStreamBuilder().Vp8X(16_777_216, 256, animation: true).Anim(0).Build(), wide)
        );
    }

    [Fact]
    public void Walk_checks_cancellation()
    {
        var checks = new List<(WebPCheckpoint Point, long Value)>();
        WebPCheckpoints.Hook = (point, value) => checks.Add((point, value));
        try
        {
            WebPStreamBuilder many = new WebPStreamBuilder().Vp8X(4, 4);
            for (int i = 0; i < 5_000; i++)
                many.Unknown();
            many.Vp8(4, 4);
            Walk(many.Build());
            WebPStreamBuilder.BuiltChunk chunk4096 = many.Chunks[4_095];
            Assert.Contains((WebPCheckpoint.Walk, chunk4096.Data + chunk4096.Size), checks);

            checks.Clear();
            const int Large = 256 * 1024;
            WebPStreamBuilder large = new WebPStreamBuilder().Vp8X(4, 4);
            for (int i = 0; i < 12; i++)
                large.Unknown("BIGC", Large);
            large.Vp8(4, 4);
            byte[] file = large.Build();
            Walk(file);
            long[] offsets = [0, .. checks.Where(c => c.Point == WebPCheckpoint.Walk).Select(c => c.Value), file.Length];
            Assert.True(offsets.Length >= 4, $"{offsets.Length - 2} checks over {file.Length} bytes");
            for (int i = 1; i < offsets.Length; i++)
                Assert.True(
                    offsets[i] - offsets[i - 1] <= (1 << 20) + Large + 8,
                    $"{offsets[i] - offsets[i - 1]} bytes without a check"
                );

            checks.Clear();
            using var cancellation = new CancellationTokenSource();
            WebPCheckpoints.Hook = (point, value) =>
            {
                checks.Add((point, value));
                cancellation.Cancel();
            };
            Assert.Throws<OperationCanceledException>(() => Walk(many.Build(), token: cancellation.Token));
            Assert.Single(checks);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
    }

    [Fact]
    public void Identify_reads_no_bitstream()
    {
        WebPCodec.BitstreamDecodersCreated = 0;
        Assert.Equal(3, Identify(ThreeFrames().Build()).FrameCount);
        Assert.Equal(0, WebPCodec.BitstreamDecodersCreated);
    }

    [Fact]
    public void Sniff_and_capabilities()
    {
        var codec = new WebPCodec();
        Assert.True(codec.Sniff(new WebPStreamBuilder().Vp8(4, 4).Build()));
        Assert.False(codec.Sniff("RIFF\0\0\0\0WAVE"u8));
        Assert.False(codec.Sniff("RIFF\0\0\0\0WEB"u8));
        Assert.Equal(12, codec.SniffLength);
        Assert.Equal(
            CodecCapabilities.Decode
                | CodecCapabilities.MultiFrameDecode
                | CodecCapabilities.Encode
                | CodecCapabilities.MultiFrameEncode,
            codec.Capabilities
        );
    }
}
