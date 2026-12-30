using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.WebP;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class WebPDecodeTargetTests(ITestOutputHelper output)
{
    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    // The generated seeds of the store, the slowest inputs the limits admit; every other seed is a conformance/webp case.
    private static readonly string[] GeneratedSeeds = ["fuzz-worst.webp"];

    private static readonly Lazy<ConformanceManifest> Manifest = new(() =>
        ConformanceManifest.Load(VerificationAssets.Path(Path.Combine("conformance", "webp", "manifest.json")))
    );

    private static FuzzTarget WebPDecode =>
        FuzzTargets.Find("webp-decode") ?? throw new InvalidOperationException("no webp-decode");

    private static byte[] Input(byte selector, byte[] file) => [selector, .. file];

    private static string SeedPath(string name) => VerificationAssets.Path(Path.Combine("fuzz", "webp-decode", "seeds", name));

    // Three 2x2 frames of different colours, so a frame choice shows in what is delivered.
    private static byte[] ThreeFrames() =>
        new WebPStreamBuilder()
            .Vp8X(2, 2, animation: true, alpha: true)
            .Chunk("ANIM", [0, 0, 0, 0, 0, 0])
            .Frame(0, 0, 2, 2, (0, 255, 0, 255))
            .Frame(0, 0, 2, 2, (255, 0, 0, 255))
            .Frame(0, 0, 2, 2, (0, 0, 255, 255))
            .Build();

    private static (FuzzVerdict Verdict, ContractSink? Sink) Evaluate(FuzzTarget target, byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(target, input, deadline);
        return (verdict, oracle.LastSink);
    }

    [Fact]
    public void Selector_chooses_every_frame_or_one()
    {
        byte[] file = ThreeFrames();
        foreach (
            var (selector, expected) in new[] { (0, ("frames", -1)), (5, ("frame", 2)), (1, ("frame", 0)), (3, ("frame", 1)) }
        )
        {
            // The hook is per thread and the oracle runs its own, so the choice is read from a run on this thread.
            var calls = new List<(string, int)>();
            var context = new FuzzContext(CancellationToken.None);
            WebPDecodeTarget.RunHook = (kind, frame) => calls.Add((kind, frame));
            try
            {
                WebPDecode.Run(Input((byte)selector, file), context);
            }
            finally
            {
                WebPDecodeTarget.RunHook = null;
            }
            Assert.Equal([expected], calls);
            Assert.Null(context.Sink?.Violation);
            Assert.True(context.Sink?.BeginSeen);

            var (verdict, _) = Evaluate(WebPDecode, Input((byte)selector, file), FuzzOracle.ReplayDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{selector}: {verdict.Kind}: {verdict.Message}");
            Assert.Null(verdict.ExceptionType);
        }
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = WebPDecode;
        Assert.Equal("webp-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Equal(new FuzzBudgets(16_777_216, 8_388_608, 268_435_456, 402_653_184), target.Budgets);
        string[] own =
        [
            "src/Darkraise/Imaging/Codecs/WebP",
            "src/Darkraise/IO/Compression/BoolDecoder.cs",
            "src/Darkraise/IO/Compression/HuffmanDecodeTable.cs",
            "src/Darkraise/IO/Bits/LsbBitReader.cs",
            "src/Darkraise/IO/Containers/RiffReader.cs",
            "src/Darkraise/IO/Containers/ContainerLimits.cs",
            "src/Darkraise/IO/Bits/BitOrder.cs",
            "src/Darkraise/Imaging/Codecs/CanvasDelivery.cs",
            "src/Darkraise/Imaging/Pixels/SimdSupport.cs",
        ];
        string[] shared =
        [
            .. GifDecodeTarget.Target.SourcePaths.Where(path =>
                !path.StartsWith("src/Darkraise/Imaging/Codecs/Gif", StringComparison.Ordinal)
                && path != "src/Darkraise/IO/Compression/LzwDecoder.cs"
                && path != "tests/Darkraise.Imaging.Testing/Fuzzing/GifDecodeTarget.cs"
            ),
        ];
        Assert.All(own.Concat(shared), path => Assert.Contains(path, target.SourcePaths));
        DecodeLimits limits = WebPDecodeTarget.Limits();
        Assert.Equal(16, limits.MaxFrames);
        Assert.Equal(67_108_864, limits.MaxDecompressedBytes);

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.webp-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/webp-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path("fuzz/webp-decode/campaigns.jsonl")));
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "webp-decode", "webp-decode.dict"))));
        string[] seeds = [.. Directory.EnumerateFiles(SeedPath("")).Select(Path.GetFileName).OfType<string>()];
        Assert.All(GeneratedSeeds, name => Assert.Contains(name, seeds));
        // Every conformance/webp case the input ceiling admits is a seed, byte for byte.
        int compared = 0;
        foreach (ConformanceCase row in Manifest.Value.Cases)
        {
            byte[]? file = Read(row);
            if (file is null || file.Length > WebPDecodeTarget.MaxFileBytes)
                continue;
            Assert.Equal(file, File.ReadAllBytes(SeedPath(Path.GetFileName(row.Input))));
            compared++;
        }
        Assert.SkipWhen(compared == 0, "no conformance/webp case is checked out (LFS pointers only)");
    }

    [Theory]
    [InlineData("frame count", 0)]
    [InlineData("frame count", 1)]
    [InlineData("animation", 0)]
    [InlineData("animation", 1)]
    [InlineData("format", 0)]
    [InlineData("format", 1)]
    [InlineData("frame order", 0)]
    [InlineData("later frame", 0)]
    [InlineData("extra frame", 0)]
    [InlineData("missing frame", 0)]
    public void Disagreement_is_a_violation(string row, byte selector)
    {
        FuzzTarget target = WebPDecodeTarget.TargetFor(() => new DisagreeingCodec(row));

        var (verdict, _) = Evaluate(target, Input(selector, ThreeFrames()), FuzzOracle.ReplayDeadline);

        Assert.Equal(FuzzKind.Crash, verdict.Kind);
        Assert.Equal(typeof(InvalidOperationException).FullName, verdict.ExceptionType);
        string expected = row switch
        {
            "frame count" => "Decode reported 2 frames where Identify reported 3.",
            "animation" => "Decode reported an animation different from Identify's.",
            "format" => "Decode reported format Gray8 where Identify reported Rgba8.",
            "frame order" => "BeginFrame(1) where frame 0 was due.",
            "extra frame" => "DecodeFrames delivered 4 frames where Identify reported 3.",
            "missing frame" => "DecodeFrames delivered 2 frames where Identify reported 3.",
            _ => "Frame 3: WriteRows came before Begin.",
        };
        Assert.EndsWith(expected, verdict.Message);

        Assert.Equal(FuzzKind.Pass, Evaluate(WebPDecode, Input(selector, ThreeFrames()), FuzzOracle.ReplayDeadline).Verdict.Kind);
    }

    private static byte[]? Read(ConformanceCase row)
    {
        byte[] bytes = File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "webp", row.Input)));
        return bytes.AsSpan().StartsWith("version https://git-lfs"u8) ? null : bytes;
    }

    public static IEnumerable<TheoryDataRow<string>> SeedsAndDamagedCases() =>
        Directory
            .EnumerateFiles(SeedPath(""))
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .Select(name => new TheoryDataRow<string>($"seeds/{name}"))
            .Concat(
                Manifest
                    .Value.Cases.Where(c => c.Warnings is { Count: > 0 } || c.Outcome == "refuse")
                    .Select(c => new TheoryDataRow<string>($"conformance/{c.Id}"))
            );

    // Every seed, and every damaged or refused conformance/webp case, under both kinds of selector (A10).
    [Theory]
    [MemberData(nameof(SeedsAndDamagedCases))]
    public void Seeds_and_damaged_cases_fail_only_as_expected(string name)
    {
        byte[]? file = name.StartsWith("seeds/", StringComparison.Ordinal)
            ? File.ReadAllBytes(SeedPath(name["seeds/".Length..]))
            : Read(Manifest.Value.Cases.Single(c => c.Id == name["conformance/".Length..]));
        if (file is null)
            Assert.Skip("the conformance/webp cases are not fetched from Git LFS");
        foreach (byte selector in new byte[] { 0, 1, 31 })
        {
            var (verdict, _) = Evaluate(WebPDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
            Assert.True(
                verdict.Kind == FuzzKind.Pass,
                $"{name}, selector {selector}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}"
            );
            Assert.True(
                verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
                $"{name}, selector {selector}: {verdict.ExceptionType}: {verdict.Message}"
            );
        }
    }

    public static IEnumerable<TheoryDataRow<string>> WorstSeeds() =>
        GeneratedSeeds.Select(name => new TheoryDataRow<string>(name));

    // Each generated seed, every frame decoded (selector 0) and its last frame alone (the odd selector naming it), which
    // composites every frame before it (A24).
    [Theory]
    [Trait("Category", "Timing")]
    [MemberData(nameof(WorstSeeds))]
    public void Worst_seed_runs_under_two_seconds(string name)
    {
        byte[] file = File.ReadAllBytes(SeedPath(name));
        Assert.True(file.Length <= WebPDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        using IByteSource source = ByteSource.FromMemory(file);
        int frames = new WebPCodec().Identify(source, WebPDecodeTarget.Limits(), CancellationToken.None).FrameCount ?? 1;
        var elapsed = new List<(byte Selector, TimeSpan Time)>();
        foreach (byte selector in new[] { (byte)0, (byte)(2 * frames - 1) })
        {
            Evaluate(WebPDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
            var watch = Stopwatch.StartNew();
            var (verdict, _) = Evaluate(WebPDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
            watch.Stop();
            output.WriteLine(
                $"{name}, selector {selector}: {watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                    + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                    + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
            // A seed refused early would meet the bound without measuring the decode.
            Assert.True(
                verdict.ExceptionType is null,
                $"{name}, selector {selector}: {verdict.ExceptionType}: {verdict.Message}"
            );
            elapsed.Add((selector, watch.Elapsed));
        }

        // The bound is the Release campaign's; an unoptimised Debug build is several times slower.
        Assert.SkipWhen(
            typeof(WebPCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The two-second bound holds for a Release build; this is a Debug build."
        );
        // The hosted macOS runners are slower than the machines the two seconds were set on.
        TimeSpan bound = TimeSpan.FromSeconds(OperatingSystem.IsMacOS() ? 5 : 2);
        foreach (var (selector, time) in elapsed)
            Assert.True(time < bound, $"{name}, selector {selector}: {time.TotalMilliseconds:F0} ms");
    }

    private sealed class DroppingFrameSink(IFrameSink inner, int dropped) : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => index == dropped ? null : inner.BeginFrame(index, delay);
    }

    private sealed class DisagreeingCodec(string row) : IImageCodec
    {
        private readonly WebPCodec _webp = new();

        public ImageFormatInfo Format => _webp.Format;
        public CodecCapabilities Capabilities => _webp.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _webp.EncodeFormats;
        public MetadataSupport MetadataSupport => _webp.MetadataSupport;
        public int SniffLength => _webp.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _webp.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _webp.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => Misreport(_webp.Decode(source, request, sink, cancellationToken));

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            if (row == "frame order")
                sink.BeginFrame(1, TimeSpan.Zero);
            ImageInfo info = _webp.DecodeFrames(
                source,
                request,
                row == "missing frame" ? new DroppingFrameSink(sink, 2) : sink,
                cancellationToken
            );
            if (row == "later frame")
                sink.BeginFrame(3, TimeSpan.Zero)?.WriteRows(0, 0, 1, new byte[16], 16);
            // A frame past the last whose sink sees no call: only the frame count can tell.
            if (row == "extra frame")
                sink.BeginFrame(3, TimeSpan.Zero);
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
                    Animation = new AnimationInfo { LoopCount = 7, FrameDelays = [TimeSpan.Zero] },
                },
                "format" => info with { PixelFormat = PixelFormat.Gray8 },
                _ => info,
            };
    }
}
