using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Png;
using Darkraise.IO;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class PngDecodeTargetTests(ITestOutputHelper output)
{
    private const long MiB = 1024 * 1024;
    private const int InputCeiling = 1_048_576;

    private static readonly string[] Prefixes = ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];

    private static readonly string[] Ids =
    [
        "png-decode",
        "jpeg-decode",
        "jxl-decode",
        "jxl-jbrd",
        "jxl-encode",
        "gif-decode",
        "dds-decode",
        "webp-decode",
        "bmp-decode",
        "ico-decode",
        "tga-decode",
        "pnm-decode",
        "qoi-decode",
        "icc-profile",
        "tiff-ifd",
        "riff",
        "isobmff",
        "gltf-read",
        "obj-read",
        "fbx-read",
        "figure-read",
        "polygon-mesh-read",
        "svg-read",
        "unity-meta",
        "wav-decode",
        "vorbis-decode",
        "data-postgres-messages",
        "data-postgres-values",
        "data-postgres-scram",
        "data-postgres-connstring",
        "data-mysql-connstring",
        "data-mysql-packets",
        "data-mysql-values",
        "data-mysql-auth",
        "data-sqlserver-connstring",
        "data-sqlserver-tokens",
        "data-sqlserver-values",
        "data-sqlite-file",
        "data-sqlite-journal",
        "games-ktex-decode",
        "games-ktex-file",
        "games-zl-unpack",
        "games-zl01",
        "games-zl-chunks",
        "metadata-read",
        "metadata-rewrite",
        "xmp",
        "jxl-header",
        "serving",
        "avif-encode",
        "avif-decode",
        "av1-frame",
        "heic-decode",
        "heic-encode",
        "hevc-stream",
        "font-sfnt",
        "font-woff2",
        "font-charstrings",
        "font-subset",
        "html-parse",
        "css-parse",
        "web-layout",
        "graphics-canvas",
        "graphics-glyphs",
        "svg-draw",
        "pdf-read",
        "pdf-draw",
        "pdf-signature",
        "book-read",
        "book-pages",
        "archive-read",
        "kindle-read",
        "djvu-read",
        "markdown-read",
        "office-read",
        "ocr-read",
        "media-read",
        "audio-tags",
        "sound-decode",
        "video-decode",
        "js-parse",
        "text-shaping",
        "text-paragraph",
        "tiff-decode",
        "ccitt-fax",
        "jbig2-decode",
        "raw-dng",
        "raw-lossless-jpeg",
        "raw-canon",
        "raw-crx",
        "raw-nikon-sony",
        "raw-fujifilm",
        "raw-compact",
        "raw-medium",
        "raw-vc5",
        "raw-legacy",
        "raw-x3f",
        "jpeg2000-decode",
        "psd-read",
        "dfp-read",
        "dcp-read",
        "remote-connections-proxies",
        "remote-ssh-keys-public",
        "remote-ssh-keys-private",
        "remote-ssh-keys-putty",
        "remote-ssh-keys-certificate",
        "remote-ssh-knownhosts-file",
        "remote-ssh-transport-packets",
        "remote-ssh-agent-messages",
        "remote-ssh-authentication-messages",
        "remote-ssh-channels-messages",
        "remote-ssh-forwarding-requests",
        "remote-ssh-configuration-files",
        "remote-sftp-replies",
        "remote-telnet-stream",
        "net-sse",
        "net-jsonrpc",
        "llm-stream",
        "inference-files",
        "inference-text",
        "self-test-crash",
        "self-test-hang",
        "self-test-overcap",
        "self-test-contract",
        "self-test-abort",
    ];

    private static readonly (int X0, int Y0, int Dx, int Dy)[] OnePass = [(0, 0, 1, 1)];

    private static readonly (int X0, int Y0, int Dx, int Dy)[] Adam7 =
    [
        (0, 0, 8, 8),
        (4, 0, 8, 8),
        (0, 4, 4, 8),
        (2, 0, 4, 4),
        (0, 2, 2, 4),
        (1, 0, 2, 2),
        (0, 1, 1, 2),
    ];

    private static FuzzTarget PngDecode => FuzzTargets.Find("png-decode") ?? throw new InvalidOperationException("no png-decode");

    private static byte[] Rgba8(int width, int height) =>
        PngFixture.Encode(width, height, 8, 6, false, PngFixture.Samples(width, height, 8, 6));

    private static byte[] Input(byte selector, byte[] file) => [selector, .. file];

    private static (FuzzVerdict Verdict, ContractSink? Sink) Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(PngDecode, input, deadline);
        return (verdict, oracle.LastSink);
    }

    [Fact]
    public void Repair_mode_reaches_the_row_loop()
    {
        byte[] file = Rgba8(4, 4);
        int idat = FrameOffset(file, "IDAT");
        int length = (file[idat] << 24) | (file[idat + 1] << 16) | (file[idat + 2] << 8) | file[idat + 3];
        file[idat + 8 + (length / 2)] ^= 0x5A;

        var (_, repaired) = Evaluate(Input(3, file), FuzzOracle.ReplayDeadline);
        Assert.NotNull(repaired);
        Assert.True(repaired.BeginSeen);

        var (verdict, refused) = Evaluate(Input(0, file), FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.NotNull(refused);
        Assert.False(refused.BeginSeen);
    }

    [Fact]
    public void Modes_reach_bgra_and_region()
    {
        byte[] rgba = Rgba8(4, 4);
        var (bgra, bgraSink) = Evaluate(Input(4, rgba), FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Pass, bgra.Kind);
        Assert.NotNull(bgraSink);
        Assert.Null(bgraSink.Violation);
        Assert.Equal(PixelFormat.Bgra8, bgraSink.ChosenFormat);
        Assert.Equal(PixelFormat.Bgra8, bgraSink.Header?.Format);
        Assert.Equal(PixelFormat.Rgba8, Evaluate(Input(3, rgba), FuzzOracle.ReplayDeadline).Sink?.ChosenFormat);

        byte[] tall = Rgba8(8, 1024);
        var (region, regionSink) = Evaluate(Input(5, tall), FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Pass, region.Kind);
        Assert.NotNull(regionSink?.Header);
        Assert.Equal(new RectI(0, 0, 4, 512), regionSink.Header.Extent);
        Assert.Equal(512, regionSink.RowsSeen[0]);
        Assert.Equal(1024, Evaluate(Input(3, tall), FuzzOracle.ReplayDeadline).Sink?.RowsSeen[0]);

        var (_, tinySink) = Evaluate(Input(5, Rgba8(1, 1)), FuzzOracle.ReplayDeadline);
        Assert.NotNull(tinySink?.Header);
        Assert.Equal(new RectI(0, 0, 1, 1), tinySink.Header.Extent);
        Assert.Equal(1, tinySink.RowsSeen[0]);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("over the ceiling")]
    [InlineData("at the ceiling")]
    public void Input_ceiling_returns_before_the_codec(string row)
    {
        byte[] input = row switch
        {
            "empty" => [],
            "over the ceiling" => Input(3, Padded(InputCeiling + 1)),
            "at the ceiling" => Input(3, Padded(InputCeiling)),
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };

        var (verdict, sink) = Evaluate(input, FuzzOracle.ReplayDeadline);

        if (row == "at the ceiling")
        {
            Assert.NotNull(sink);
            Assert.True(sink.BeginSeen);
            return;
        }
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.Null(sink);
        Assert.Equal(0L, verdict.MaxRequestBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Peak_inputs_pass_within_budget(bool interlaced)
    {
        var (file, rawBytes, imageDataBytes) = PeakFile(interlaced);
        Assert.True(file.Length < InputCeiling, $"{file.Length} bytes of file");
        Assert.True(imageDataBytes >= rawBytes / 1032, $"{imageDataBytes} bytes of image data for {rawBytes} raw");

        var (verdict, sink) = Evaluate(Input(3, file), FuzzOracle.TheoryDeadline);
        output.WriteLine(
            $"interlaced {interlaced}: MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );

        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.Null(verdict.ExceptionType);
        Assert.NotNull(sink);
        Assert.Equal(256, sink.RowsSeen[0]);
        FuzzBudgets budgets = PngDecode.Budgets;
        Assert.Equal(33_554_432L, verdict.MaxRequestBytes);
        Assert.True(verdict.IdentifyBytes <= budgets.IdentifyBudget, $"identify {verdict.IdentifyBytes}");
        Assert.True(verdict.BufferBytes <= budgets.BufferBudget, $"buffer {verdict.BufferBytes}");
        Assert.True(verdict.HeapBytes <= budgets.HeapCeiling, $"heap {verdict.HeapBytes}");
    }

    [Fact]
    public void Registry_lists_every_target()
    {
        Assert.Equal(Ids, FuzzTargets.All.Select(t => t.Id));
        Assert.Null(FuzzTargets.Find("png"));

        FuzzTarget png = PngDecode;
        Assert.Equal(new FuzzBudgets(33_554_432, 134_217_728, 805_306_368, 805_306_368), png.Budgets);
        Assert.Equal("png-decode.dict", png.Dictionary);
        Assert.False(png.SelfTest);
        Assert.Equal(Prefixes, png.InstrumentPrefixes);

        foreach (FuzzTarget selfTest in FuzzTargets.All.Where(t => t.Id.StartsWith("self-test-", StringComparison.Ordinal)))
        {
            Assert.Equal(new FuzzBudgets(MiB, MiB, MiB, 16 * MiB), selfTest.Budgets);
            Assert.True(selfTest.SelfTest, selfTest.Id);
            Assert.Null(selfTest.Dictionary);
            Assert.Equal(Prefixes, selfTest.InstrumentPrefixes);
        }
    }

    [Theory]
    [InlineData("self-test-crash", FuzzKind.Crash)]
    [InlineData("self-test-overcap", FuzzKind.Overcap)]
    [InlineData("self-test-contract", FuzzKind.Contract)]
    [InlineData("self-test-hang", FuzzKind.Hang)]
    public void Self_test_targets_give_their_kind(string id, FuzzKind kind)
    {
        FuzzTarget target = FuzzTargets.Find(id) ?? throw new InvalidOperationException(id);
        using var oracle = new FuzzOracle();
        Assert.Equal(FuzzKind.Pass, oracle.Evaluate(target, ReadOnlyMemory<byte>.Empty, FuzzOracle.ReplayDeadline).Kind);

        if (kind != FuzzKind.Hang)
        {
            Assert.Equal(kind, oracle.Evaluate(target, new byte[] { 1 }, FuzzOracle.ReplayDeadline).Kind);
            return;
        }

        TimeSpan deadline = TimeSpan.FromMilliseconds(200);
        try
        {
            Assert.Equal(FuzzKind.Hang, oracle.Evaluate(target, new byte[] { 1 }, deadline).Kind);
            SelfTestTargets.ReleaseForTests();
            Assert.Equal(FuzzKind.Hang, oracle.Evaluate(target, new byte[] { 1 }, deadline).Kind);
        }
        finally
        {
            SelfTestTargets.ReleaseForTests();
        }
    }

    // The campaign's seed selectors (tools/fuzz/run.py SELECTORS) decode every frame; 9 and 21 decode frame 0 and 1.
    private static readonly byte[] SeedSelectors = [3, 4, 5, 9, 21];

    private static string SeedPath(string name) => VerificationAssets.Path(Path.Combine("fuzz", "png-decode", "seeds", name));

    private static PngFrameChoice? Choose(byte[] input)
    {
        PngFrameChoice? choice = null;
        try
        {
            PngDecodeTarget.Run(input, new FuzzContext(CancellationToken.None), static () => new PngCodec(), c => choice = c);
        }
        catch (FileFormatException) { }
        return choice;
    }

    private static void AssertChoice(byte selector, PngFrameChoice choice)
    {
        Assert.Equal(selector % 3, choice.Mode);
        Assert.Equal((selector / 3) % 2 == 1, choice.Repair);
        int? frame = (selector / 6) % 2 == 0 ? null : (selector / 12) % choice.FrameCount;
        Assert.Equal(frame, choice.Frame);
    }

    [Fact]
    public void Selector_KeepsOldMeaning_AndChoosesFrames()
    {
        int chosen = 0;
        foreach (string path in Directory.EnumerateFiles(VerificationAssets.Path(Path.Combine("fuzz", "png-decode", "corpus"))))
        {
            byte[] input = File.ReadAllBytes(path);
            if (input.Length == 0 || Choose(input) is not PngFrameChoice choice)
                continue;
            AssertChoice(input[0], choice);
            chosen++;
        }
        Assert.True(chosen > 100, $"{chosen} stored inputs reached the choice");

        byte[] apng = File.ReadAllBytes(SeedPath("rgba-8-none-over.png"));
        var frames = new HashSet<int?>();
        for (int selector = 0; selector < 256; selector++)
        {
            PngFrameChoice choice =
                Choose(Input((byte)selector, apng)) ?? throw new InvalidOperationException($"selector {selector}");
            Assert.True(choice.FrameCount > 1);
            AssertChoice((byte)selector, choice);
            frames.Add(choice.Frame);
        }
        Assert.Equal(frames.Count - 1, frames.Max(f => f ?? -1) + 1);
        Assert.Contains(null, frames);
        Assert.Equal(
            Enumerable.Range(0, Choose(Input(0, apng))!.Value.FrameCount).Cast<int?>(),
            frames.Where(f => f is not null).Order()
        );
    }

    [Theory]
    [InlineData("frame count", 3)]
    [InlineData("frame count", 9)]
    [InlineData("animation", 3)]
    [InlineData("animation", 9)]
    [InlineData("format", 3)]
    [InlineData("format", 9)]
    [InlineData("frame order", 3)]
    [InlineData("later frame", 3)]
    public void Disagreement_IsAViolation(string row, byte selector)
    {
        FuzzTarget target = PngDecodeTarget.TargetFor(() => new DisagreeingCodec(row));
        using var oracle = new FuzzOracle();

        FuzzVerdict verdict = oracle.Evaluate(target, Input(selector, Rgba8(4, 4)), FuzzOracle.ReplayDeadline);

        Assert.Equal(FuzzKind.Crash, verdict.Kind);
        Assert.Equal(typeof(InvalidOperationException).FullName, verdict.ExceptionType);
        string expected = row switch
        {
            "frame count" => "Decode reported 2 frames where Identify reported 1.",
            "animation" => "Decode reported an animation different from Identify's.",
            "format" => "Decode reported format Gray8 where Identify reported Rgba8.",
            "frame order" => "BeginFrame(1) where frame 0 was due.",
            _ => "Frame 1: WriteRows came before Begin.",
        };
        Assert.EndsWith(expected, verdict.Message);

        Assert.Equal(FuzzKind.Pass, oracle.Evaluate(PngDecode, Input(selector, Rgba8(4, 4)), FuzzOracle.ReplayDeadline).Kind);
    }

    public static IEnumerable<TheoryDataRow<string, byte>> Seeds()
    {
        foreach (
            string path in Directory.EnumerateFiles(VerificationAssets.Path(Path.Combine("fuzz", "png-decode", "seeds"))).Order()
        )
        {
            string name = Path.GetFileName(path);
            foreach (byte selector in SeedSelectors)
                yield return new TheoryDataRow<string, byte>(name, selector);
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Seeds_FailOnlyTyped(string name, byte selector)
    {
        var (verdict, sink) = Evaluate(Input(selector, File.ReadAllBytes(SeedPath(name))), FuzzOracle.TheoryDeadline);

        Assert.True(
            verdict.Kind == FuzzKind.Pass,
            $"{verdict.Kind}: {verdict.Message}\n{verdict.ExceptionType}\n{verdict.StackTrace}"
        );
        Assert.Null(verdict.ExceptionType);
        Assert.NotNull(sink);
        Assert.True(sink.BeginSeen);
    }

    // The two slowest inputs under the target's limits: the fuzz-worst seed delivers its canvas once per frame, and the
    // Adam7 PREVIOUS frames also unpack, save and restore the whole canvas per frame.
    [Theory]
    [Trait("Category", "Timing")]
    [InlineData("fuzz-worst", (byte)3)]
    [InlineData("fuzz-worst", (byte)4)]
    [InlineData("previous adam7 frames", (byte)3)]
    [InlineData("previous adam7 frames", (byte)4)]
    public void WorstSeed_RunsUnderTwoSeconds(string input, byte selector)
    {
        byte[] file = input == "fuzz-worst" ? File.ReadAllBytes(SeedPath("fuzz-worst.png")) : PreviousAdam7Frames();
        Assert.True(file.Length <= InputCeiling, $"{file.Length} bytes");
        if (input == "fuzz-worst")
        {
            using IByteSource source = ByteSource.FromMemory(file);
            ImageInfo info = new PngCodec().Identify(source, PngDecodeTarget.Limits(), CancellationToken.None);
            Assert.Equal((2048, 2048, PixelFormat.Rgba16, 16), (info.Width, info.Height, info.PixelFormat, info.FrameCount));
        }
        Evaluate(Input(selector, file), FuzzOracle.TheoryDeadline);

        var watch = Stopwatch.StartNew();
        var (verdict, _) = Evaluate(Input(selector, file), FuzzOracle.TheoryDeadline);
        watch.Stop();
        output.WriteLine(
            $"{input}, selector {selector}: {watch.Elapsed.TotalMilliseconds:F0} ms; MaxRequest {verdict.MaxRequestBytes}; "
                + $"IdentifyBudget {verdict.IdentifyBytes}; BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        // The bound is the Release campaign's; an unoptimised Debug build takes 5-21 s.
        Assert.SkipWhen(
            typeof(PngCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The two-second bound holds for a Release build; this is a Debug build."
        );
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.Elapsed.TotalMilliseconds:F0} ms");
    }

    // The frame loop's peaks under the target's limits (MaxPixels 4,194,304, MaxFrames 16, 64 MiB inflated): a band of
    // canvas rows is requested per delivered frame, so 16 one-pixel frames on a 16,384 x 256 RGBA 16-bit canvas request
    // the most; 16 full-canvas PREVIOUS frames of Adam7 1-bit gray request a saved copy and a pass buffer per frame.
    [Theory]
    [InlineData("wide one-pixel frames", (byte)3)]
    [InlineData("wide one-pixel frames", (byte)4)]
    [InlineData("previous adam7 frames", (byte)3)]
    [InlineData("previous adam7 frames", (byte)4)]
    public void Frame_peak_inputs_pass_within_budget(string row, byte selector)
    {
        byte[] file = row == "wide one-pixel frames" ? WideOnePixelFrames() : PreviousAdam7Frames();
        Assert.True(file.Length <= InputCeiling, $"{file.Length} bytes of file");

        var (verdict, sink) = Evaluate(Input(selector, file), FuzzOracle.TheoryDeadline);
        output.WriteLine(
            $"{row}, selector {selector}: {verdict.Elapsed.TotalMilliseconds:F0} ms; MaxRequest {verdict.MaxRequestBytes}; "
                + $"IdentifyBudget {verdict.IdentifyBytes}; BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Null(verdict.ExceptionType);
        Assert.NotNull(sink);
        Assert.True(sink.BeginSeen);
        FuzzBudgets budgets = PngDecode.Budgets;
        Assert.True(verdict.MaxRequestBytes <= budgets.MaxRequest, $"max request {verdict.MaxRequestBytes}");
        Assert.True(verdict.IdentifyBytes <= budgets.IdentifyBudget, $"identify {verdict.IdentifyBytes}");
        Assert.True(verdict.BufferBytes <= budgets.BufferBudget, $"buffer {verdict.BufferBytes}");
        Assert.True(verdict.HeapBytes <= budgets.HeapCeiling, $"heap {verdict.HeapBytes}");
    }

    private static byte[] WideOnePixelFrames()
    {
        const int width = 16_384;
        const int height = 256;
        var png = new PngStreamBuilder().Ihdr(width, height, 16, PngColorType.Rgba).Actl(16);
        png.Idat(PngStreamBuilder.Rows(new byte[height * width * 8], width * 8));
        byte[] pixel = PngStreamBuilder.Rows([0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE, 0xF0], 8);
        for (uint k = 0; k < 16; k++)
            png.Fctl(1, 1, (k * 97) % width, (k * 389) % height, delayDen: 1, blend: 1).Fdat(pixel);
        return png.Iend().Build();
    }

    internal static byte[] PreviousAdam7Frames()
    {
        const int size = 2048;
        var raw = new MemoryStream();
        foreach (var (x0, y0, dx, dy) in Adam7)
        {
            int passWidth = (size - x0 + dx - 1) / dx;
            int passHeight = (size - y0 + dy - 1) / dy;
            raw.Write(new byte[passHeight * (1 + ((passWidth + 7) / 8))]);
        }
        byte[] frame = Zlib(raw.ToArray());
        var png = new PngStreamBuilder().Ihdr(size, size, 1, PngColorType.Gray, interlaced: true).Actl(16);
        png.Fctl(size, size, dispose: 2).Idat(frame);
        for (int k = 1; k < 16; k++)
            png.Fctl(size, size, dispose: 2).Fdat(frame);
        return png.Iend().Build();
    }

    // Identify is PngCodec's; the decode misreports one fact, or misdrives the frame sink.
    private sealed class DisagreeingCodec(string row) : IImageCodec
    {
        private readonly PngCodec _png = new();

        public ImageFormatInfo Format => _png.Format;
        public CodecCapabilities Capabilities => _png.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _png.EncodeFormats;
        public MetadataSupport MetadataSupport => _png.MetadataSupport;
        public int SniffLength => _png.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _png.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _png.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => Misreport(_png.Decode(source, request, sink, cancellationToken));

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            if (row == "frame order")
                sink.BeginFrame(1, TimeSpan.Zero);
            ImageInfo info = _png.DecodeFrames(source, request, sink, cancellationToken);
            if (row == "later frame")
                sink.BeginFrame(1, TimeSpan.Zero)?.WriteRows(0, 0, 1, new byte[16], 16);
            return Misreport(info);
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        private ImageInfo Misreport(ImageInfo info) =>
            row switch
            {
                "frame count" => info with { FrameCount = 2 },
                "animation" => info with
                {
                    Animation = new AnimationInfo { LoopCount = 0, FrameDelays = [TimeSpan.Zero] },
                },
                "format" => info with { PixelFormat = PixelFormat.Gray8 },
                _ => info,
            };
    }

    private static int FrameOffset(byte[] file, string type)
    {
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = (file[pos] << 24) | (file[pos + 1] << 16) | (file[pos + 2] << 8) | file[pos + 3];
            if (System.Text.Encoding.ASCII.GetString(file, pos + 4, 4) == type)
                return pos;
            pos += 12 + length;
        }
        throw new InvalidOperationException($"no {type} frame");
    }

    private static byte[] Padded(int length)
    {
        byte[] valid = Rgba8(4, 4);
        var file = new byte[length];
        valid.CopyTo(file, 0);
        return file;
    }

    // A 16,384 x 256 RGBA 16-bit file at the pixel cap: rows repeat a 4,096-byte pseudo-random pattern, so the image
    // data stays under the input ceiling yet above the codec's deflate-ratio floor, and iCCP and XMP each inflate to
    // half the 16 MiB metadata cap, which they share, so together they reach it.
    private static (byte[] File, long RawBytes, int ImageDataBytes) PeakFile(bool interlaced)
    {
        const int width = 16_384;
        const int height = 256;
        var pattern = new byte[4096];
        uint state = 0x9E3779B9;
        for (int i = 0; i < pattern.Length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            pattern[i] = (byte)state;
        }

        using var raw = new MemoryStream();
        foreach (var (x0, y0, dx, dy) in interlaced ? Adam7 : OnePass)
        {
            int passWidth = (width - x0 + dx - 1) / dx;
            int passHeight = (height - y0 + dy - 1) / dy;
            int rowBytes = passWidth * 8;
            for (int y = 0; y < passHeight; y++)
            {
                raw.WriteByte(0);
                for (int i = 0; i < rowBytes; i += pattern.Length)
                    raw.Write(pattern, 0, Math.Min(pattern.Length, rowBytes - i));
            }
        }

        byte[] imageData = Zlib(raw.ToArray());
        byte[] metadata = Zlib(new byte[8 * MiB]);
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(width, height, 16, 6, interlaced),
            PngFixture.Chunk("iCCP", [.. "icc"u8, 0, 0, .. metadata]),
            PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, .. metadata]),
            PngFixture.Chunk("IDAT", imageData),
            PngFixture.Iend()
        );
        return (file, raw.Length, imageData.Length);
    }

    private static byte[] Zlib(byte[] raw)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(raw);
        return compressed.ToArray();
    }
}
