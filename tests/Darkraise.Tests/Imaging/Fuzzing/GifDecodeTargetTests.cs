using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Gif;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class GifDecodeTargetTests(ITestOutputHelper output)
{
    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static FuzzTarget GifDecode => FuzzTargets.Find("gif-decode") ?? throw new InvalidOperationException("no gif-decode");

    private static byte[] Input(byte selector, byte[] file) => [selector, .. file];

    private static string SeedPath(string name) => VerificationAssets.Path(Path.Combine("fuzz", "gif-decode", "seeds", name));

    // Three 4x4 frames of different colours, so a frame choice shows in what is delivered.
    private static byte[] ThreeFrames()
    {
        var gif = new GifStreamBuilder().Header().Screen(4, 4, [0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255]).Netscape(0);
        for (int k = 0; k < 3; k++)
            gif.GraphicControl(delayCs: 5).Image(0, 0, 4, 4, [.. Enumerable.Repeat((byte)(k + 1), 16)]);
        return gif.Trailer().Build();
    }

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
            GifDecodeTarget.RunHook = (kind, frame) => calls.Add((kind, frame));
            try
            {
                GifDecode.Run(Input((byte)selector, file), context);
            }
            finally
            {
                GifDecodeTarget.RunHook = null;
            }
            Assert.Equal([expected], calls);
            Assert.Null(context.Sink?.Violation);
            Assert.True(context.Sink?.BeginSeen);

            var (verdict, _) = Evaluate(GifDecode, Input((byte)selector, file), FuzzOracle.ReplayDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{selector}: {verdict.Kind}: {verdict.Message}");
            Assert.Null(verdict.ExceptionType);
        }
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = GifDecode;
        Assert.Equal("gif-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Equal(new FuzzBudgets(16_777_216, 8_388_608, 67_108_864, 134_217_728), target.Budgets);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Gif", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Compression/LzwDecoder.cs", target.SourcePaths);
        DecodeLimits limits = GifDecodeTarget.Limits();
        Assert.Equal(16, limits.MaxFrames);
        Assert.Equal(67_108_864, limits.MaxDecompressedBytes);
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "gif-decode", "gif-decode.dict"))));
        Assert.Contains("fuzz-worst.gif", Directory.EnumerateFiles(SeedPath("")).Select(Path.GetFileName));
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
    public void Disagreement_is_a_violation(string row, byte selector)
    {
        FuzzTarget target = GifDecodeTarget.TargetFor(() => new DisagreeingCodec(row));

        var (verdict, _) = Evaluate(target, Input(selector, ThreeFrames()), FuzzOracle.ReplayDeadline);

        Assert.Equal(FuzzKind.Crash, verdict.Kind);
        Assert.Equal(typeof(InvalidOperationException).FullName, verdict.ExceptionType);
        string expected = row switch
        {
            "frame count" => "Decode reported 2 frames where Identify reported 3.",
            "animation" => "Decode reported an animation different from Identify's.",
            "format" => "Decode reported format Gray8 where Identify reported Rgba8.",
            "frame order" => "BeginFrame(1) where frame 0 was due.",
            _ => "Frame 3: WriteRows came before Begin.",
        };
        Assert.EndsWith(expected, verdict.Message);

        Assert.Equal(FuzzKind.Pass, Evaluate(GifDecode, Input(selector, ThreeFrames()), FuzzOracle.ReplayDeadline).Verdict.Kind);
    }

    public static IEnumerable<TheoryDataRow<string>> Seeds() =>
        Directory.EnumerateFiles(SeedPath("")).Select(Path.GetFileName).Order().Select(name => new TheoryDataRow<string>(name!));

    // Every seed, and every conformance/gif case, damaged ones included, under both kinds of selector (A10).
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Seeds_fail_only_as_expected(string name)
    {
        byte[] file = File.ReadAllBytes(SeedPath(name));
        foreach (byte selector in new byte[] { 0, 1, 31 })
            AssertFailsOnlyAsExpected($"{name}, selector {selector}", Input(selector, file));
    }

    [Fact]
    public void Corpus_cases_fail_only_as_expected()
    {
        int read = 0;
        foreach (ConformanceCase row in GifCorpus.Manifest.Cases)
        {
            if (GifCorpus.Read(row) is not { } file)
                continue;
            read++;
            foreach (byte selector in new byte[] { 0, 3 })
                AssertFailsOnlyAsExpected($"{row.Id}, selector {selector}", Input(selector, file));
        }
        if (read == 0)
            Assert.Skip("the conformance/gif cases are not fetched from Git LFS");
    }

    private static void AssertFailsOnlyAsExpected(string label, byte[] input)
    {
        var (verdict, _) = Evaluate(GifDecode, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{label}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(
            verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
            $"{label}: {verdict.ExceptionType}: {verdict.Message}"
        );
    }

    // Every stored seed, each frame decoded (selector 0) and the last of 16 frames alone (selector 31), which composites
    // every frame before it (A24).
    [Theory]
    [Trait("Category", "Timing")]
    [MemberData(nameof(Seeds))]
    public void Worst_seed_runs_under_two_seconds(string name)
    {
        byte[] file = File.ReadAllBytes(SeedPath(name));
        Assert.True(file.Length <= GifDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        foreach (byte selector in new byte[] { 0, 31 })
        {
            Evaluate(GifDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
            var watch = Stopwatch.StartNew();
            var (verdict, _) = Evaluate(GifDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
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
            // The bound is the Release campaign's; an unoptimised Debug build is several times slower.
            Assert.SkipWhen(
                typeof(GifCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
                "The two-second bound holds for a Release build; this is a Debug build."
            );
            Assert.True(
                watch.Elapsed < TimeSpan.FromSeconds(2),
                $"{name}, selector {selector}: {watch.Elapsed.TotalMilliseconds:F0} ms"
            );
        }
    }

    private sealed class DisagreeingCodec(string row) : IImageCodec
    {
        private readonly GifCodec _gif = new();

        public ImageFormatInfo Format => _gif.Format;
        public CodecCapabilities Capabilities => _gif.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _gif.EncodeFormats;
        public MetadataSupport MetadataSupport => _gif.MetadataSupport;
        public int SniffLength => _gif.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _gif.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _gif.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => Misreport(_gif.Decode(source, request, sink, cancellationToken));

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            if (row == "frame order")
                sink.BeginFrame(1, TimeSpan.Zero);
            ImageInfo info = _gif.DecodeFrames(source, request, sink, cancellationToken);
            if (row == "later frame")
                sink.BeginFrame(3, TimeSpan.Zero)?.WriteRows(0, 0, 1, new byte[16], 16);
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
}
