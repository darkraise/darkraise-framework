using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Dds;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class DdsDecodeTargetTests(ITestOutputHelper output)
{
    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static FuzzTarget DdsDecode => FuzzTargets.Find("dds-decode") ?? throw new InvalidOperationException("no dds-decode");

    private static byte[] Input(byte selector, byte[] file) => [selector, .. file];

    private static string StorePath(string name) => VerificationAssets.Path(Path.Combine("fuzz", "dds-decode", name));

    private static string SeedPath(string name) => StorePath(Path.Combine("seeds", name));

    private static string CorpusPath(string name) => VerificationAssets.Path(Path.Combine("conformance", "dds", name));

    // Three mip levels of R8 pixels, each filled with its frame index, so a frame choice shows in what is delivered.
    private static byte[] ThreeMips() => DdsFixture.Dx10(61, 4, 4, DdsFixture.FramesFilled([(4, 4), (2, 2), (1, 1)]), mips: 3);

    private static (FuzzVerdict Verdict, ContractSink? Sink) Evaluate(FuzzTarget target, byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(target, input, deadline);
        return (verdict, oracle.LastSink);
    }

    [Fact]
    public void Selector_chooses_every_frame_or_one()
    {
        byte[] file = ThreeMips();
        foreach (
            var (selector, expected) in new[] { (0, ("frames", -1)), (5, ("frame", 2)), (1, ("frame", 0)), (3, ("frame", 1)) }
        )
        {
            // The hook is per thread and the oracle runs its own, so the choice is read from a run on this thread.
            var calls = new List<(string, int)>();
            var context = new FuzzContext(CancellationToken.None);
            DdsDecodeTarget.RunHook = (kind, frame) => calls.Add((kind, frame));
            try
            {
                DdsDecode.Run(Input((byte)selector, file), context);
            }
            finally
            {
                DdsDecodeTarget.RunHook = null;
            }
            Assert.Equal([expected], calls);
            Assert.Null(context.Sink?.Violation);
            Assert.True(context.Sink?.BeginSeen);

            var (verdict, _) = Evaluate(DdsDecode, Input((byte)selector, file), FuzzOracle.ReplayDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{selector}: {verdict.Kind}: {verdict.Message}");
            Assert.Null(verdict.ExceptionType);
        }
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = DdsDecode;
        Assert.Equal("dds-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Equal(new FuzzBudgets(4_194_304, 1_048_576, 16_777_216, 67_108_864), target.Budgets);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Dds", target.SourcePaths);
        Assert.Equal(["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"], target.InstrumentPrefixes);
        DecodeLimits limits = DdsDecodeTarget.Limits();
        Assert.Equal(16, limits.MaxFrames);
        Assert.Equal(4_194_304, limits.MaxPixels);
        Assert.True(File.Exists(StorePath("dds-decode.dict")));
        Assert.True(File.Exists(StorePath("campaigns.jsonl")));
        Assert.True(File.Exists(StorePath(Path.Combine("corpus", ".gitkeep"))));
        Assert.True(File.Exists(StorePath(Path.Combine("repros", ".gitkeep"))));
        Assert.Contains("fuzz-worst.dds", Directory.EnumerateFiles(SeedPath("")).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("frame count", 0)]
    [InlineData("frame count", 1)]
    [InlineData("format", 0)]
    [InlineData("format", 1)]
    [InlineData("size", 1)]
    [InlineData("frame order", 0)]
    [InlineData("delay", 0)]
    [InlineData("short", 0)]
    [InlineData("later frame", 0)]
    public void Disagreement_is_a_violation(string row, byte selector)
    {
        FuzzTarget target = DdsDecodeTarget.TargetFor(() => new DisagreeingCodec(row));

        var (verdict, _) = Evaluate(target, Input(selector, ThreeMips()), FuzzOracle.ReplayDeadline);

        Assert.Equal(FuzzKind.Crash, verdict.Kind);
        Assert.Equal(typeof(InvalidOperationException).FullName, verdict.ExceptionType);
        string expected = row switch
        {
            "frame count" => "Decode reported 2 frames where Identify reported 3.",
            "format" => "Decode reported format Rgba8 where Identify reported Gray8.",
            "size" => "Decode reported 5x4 where Identify reported 4x4.",
            "frame order" => "BeginFrame(1) where frame 0 was due.",
            "delay" => "BeginFrame(0) carried a delay of 00:00:00.0100000 for a texture's sub-image.",
            "short" => "DecodeFrames delivered 2 frames where Identify reported 3.",
            _ => "Frame 3: WriteRows came before Begin.",
        };
        Assert.EndsWith(expected, verdict.Message);

        Assert.Equal(FuzzKind.Pass, Evaluate(DdsDecode, Input(selector, ThreeMips()), FuzzOracle.ReplayDeadline).Verdict.Kind);
    }

    public static IEnumerable<TheoryDataRow<string>> Seeds() =>
        Directory.EnumerateFiles(SeedPath("")).Select(Path.GetFileName).Order().Select(name => new TheoryDataRow<string>(name!));

    // Every seed decodes whole under both kinds of selector: a seed refused early would not exercise the decoder.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Seeds_decode_within_budget(string name)
    {
        byte[] file = File.ReadAllBytes(SeedPath(name));
        Assert.True(file.Length <= DdsDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        foreach (byte selector in new byte[] { 0, 1, 31 })
        {
            var (verdict, _) = Evaluate(DdsDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
            output.WriteLine(
                $"{name}, selector {selector}: {verdict.ExceptionType ?? "no exception"}; MaxRequest {verdict.MaxRequestBytes}; "
                    + $"IdentifyBudget {verdict.IdentifyBytes}; BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}, selector {selector}: {verdict.Kind}: {verdict.Message}");
            Assert.True(
                verdict.ExceptionType is null,
                $"{name}, selector {selector}: {verdict.ExceptionType}: {verdict.Message}"
            );
        }
    }

    [Fact]
    public void Corpus_cases_fail_only_as_expected()
    {
        int read = 0;
        foreach (ConformanceCase row in ConformanceManifest.Load(CorpusPath("manifest.json")).Cases)
        {
            byte[] bytes = File.ReadAllBytes(CorpusPath(row.Input));
            if (bytes.AsSpan().StartsWith("version https://git-lfs"u8))
                continue;
            read++;
            foreach (byte selector in new byte[] { 0, 3 })
                AssertFailsOnlyAsExpected($"{row.Id}, selector {selector}", Input(selector, bytes));
        }
        if (read == 0)
            Assert.Skip("the conformance/dds cases are not fetched from Git LFS");
    }

    // Truncations and single-byte header damage of a BC1 cube with two mips (12 sub-images of 32 and 8 bytes): every one
    // passes or fails as an expected kind.
    [Fact]
    public void Damaged_files_fail_only_as_expected()
    {
        byte[] file = DdsFixture.Dx10(
            71,
            8,
            8,
            [.. Enumerable.Range(0, 6 * (32 + 8)).Select(i => (byte)(i * 29))],
            misc: 4,
            mips: 2
        );
        Assert.Equal(12, DdsFixture.Describe(file).SubImages.Count);
        for (int length = 0; length < file.Length; length += 7)
            AssertFailsOnlyAsExpected($"cut at {length}", Input(0, file[..length]));
        for (int at = 4; at < 148; at++)
        {
            foreach (byte value in new byte[] { 0x00, 0x01, 0x7F, 0xFF })
            {
                byte[] damaged = [.. file];
                damaged[at] = value;
                AssertFailsOnlyAsExpected($"byte {at} = {value}", Input((byte)(at & 1), damaged));
            }
        }
    }

    private static void AssertFailsOnlyAsExpected(string label, byte[] input)
    {
        var (verdict, _) = Evaluate(DdsDecode, input, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{label}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(
            verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
            $"{label}: {verdict.ExceptionType}: {verdict.Message}"
        );
    }

    [Theory]
    [Trait("Category", "Timing")]
    [MemberData(nameof(Seeds))]
    public void Worst_seed_runs_under_two_seconds(string name)
    {
        byte[] file = File.ReadAllBytes(SeedPath(name));
        foreach (byte selector in new byte[] { 0, 31 })
        {
            Evaluate(DdsDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
            var watch = Stopwatch.StartNew();
            var (verdict, _) = Evaluate(DdsDecode, Input(selector, file), FuzzOracle.TheoryDeadline);
            watch.Stop();
            output.WriteLine($"{name}, selector {selector}: {watch.Elapsed.TotalMilliseconds:F0} ms");
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
            // The bound is the Release campaign's; an unoptimised Debug build is several times slower.
            Assert.SkipWhen(
                typeof(DdsCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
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
        private readonly DdsCodec _dds = new();

        public ImageFormatInfo Format => _dds.Format;
        public CodecCapabilities Capabilities => _dds.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => _dds.EncodeFormats;
        public MetadataSupport MetadataSupport => _dds.MetadataSupport;
        public int SniffLength => _dds.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => _dds.Sniff(header);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            _dds.Identify(source, limits, cancellationToken);

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => Misreport(_dds.Decode(source, request, sink, cancellationToken));

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        )
        {
            switch (row)
            {
                case "frame order":
                    sink.BeginFrame(1, TimeSpan.Zero);
                    break;
                case "delay":
                    sink.BeginFrame(0, TimeSpan.FromMilliseconds(10));
                    return Misreport(_dds.Identify(source, request.Limits, cancellationToken));
                case "short":
                    _dds.DecodeFrames(source, request, new FirstFrames(sink, 2), cancellationToken);
                    return _dds.Identify(source, request.Limits, cancellationToken);
            }
            ImageInfo info = _dds.DecodeFrames(source, request, sink, cancellationToken);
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
                "format" => info with { PixelFormat = PixelFormat.Rgba8 },
                "size" => info with { Width = 5 },
                _ => info,
            };
    }

    // Passes the first `count` frames through and declines the rest.
    private sealed class FirstFrames(IFrameSink inner, int count) : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => index < count ? inner.BeginFrame(index, delay) : null;
    }
}
