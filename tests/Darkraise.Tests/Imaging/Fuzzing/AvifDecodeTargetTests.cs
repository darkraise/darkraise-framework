using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The peak input, seeds/fuzz-worst.avif, is four 1024x1024 key frames (MaxPixels) at 12 bits in 4:2:2 with alpha and
// loop restoration, one a sample, 584,424 bytes, written by the generator's libaom build (avif_decode_encode at speed 6,
// quality 52, restoration on, every frame a key frame) from four noisy sources. Grain coded for alpha would be refused:
// libaom's release encoder writes a monochrome stream's grain parameters with chroma fields its decoder does not read,
// and libavif refuses such a file too. AvifDecodeTarget's remarks give the measurements.
public sealed class AvifDecodeTargetTests(ITestOutputHelper output)
{
    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    // The selectors the theories run: every frame with grain (the seeds' first), the top-left quarter of frame 0
    // without grain, and frame 0 alone as BGRA with grain.
    private static readonly byte[] Selectors = [3, 8, 10];

    private static FuzzTarget AvifDecode =>
        FuzzTargets.Find("avif-decode") ?? throw new InvalidOperationException("no avif-decode");

    private static byte[] Input(byte selector, byte[] file) => [selector, .. file];

    private static string SeedPath(string name) => VerificationAssets.Path(Path.Combine("fuzz", "avif-decode", "seeds", name));

    private static string CasePath(string file) => VerificationAssets.Path(Path.Combine("conformance", "avif-decode", file));

    private static (FuzzVerdict Verdict, ContractSink? Sink) Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(AvifDecode, input, deadline);
        return (verdict, oracle.LastSink);
    }

    // Three 8x8 frames of different colours, so a frame choice shows in what is delivered.
    private static byte[] ThreeFrames()
    {
        var frames = new List<EncodeFrame>();
        try
        {
            for (int k = 0; k < 3; k++)
            {
                var buffer = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(8, 8, PixelFormat.Rgb8);
                buffer.GetPlane(0).Span.Fill((byte)(40 + (k * 80)));
                frames.Add(new EncodeFrame(buffer, TimeSpan.FromMilliseconds(100)));
            }
            using var file = new MemoryStream();
            new AvifCodec().Encode(frames, file, new AvifEncoderOptions { Speed = 9 }, CancellationToken.None);
            return file.ToArray();
        }
        finally
        {
            foreach (EncodeFrame frame in frames)
                frame.Buffer.Dispose();
        }
    }

    [Fact]
    public void Selector_chooses_every_frame_or_one()
    {
        byte[] file = ThreeFrames();
        foreach (
            var (selector, expected) in new[] { (0, ("frames", -1)), (6, ("frame", 0)), (18, ("frame", 1)), (30, ("frame", 2)) }
        )
        {
            // The hook is per thread and the oracle runs its own, so the choice is read from a run on this thread.
            var calls = new List<(string, int)>();
            var context = new FuzzContext(CancellationToken.None);
            AvifDecodeTarget.RunHook = (kind, frame) => calls.Add((kind, frame));
            try
            {
                AvifDecode.Run(Input((byte)selector, file), context);
            }
            finally
            {
                AvifDecodeTarget.RunHook = null;
            }
            Assert.Equal([expected], calls);
            Assert.Null(context.Sink?.Violation);
            Assert.True(context.Sink?.BeginSeen);

            var (verdict, _) = Evaluate(Input((byte)selector, file), FuzzOracle.ReplayDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{selector}: {verdict.Kind}: {verdict.Message}");
            Assert.Null(verdict.ExceptionType);
        }
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = AvifDecode;
        Assert.Equal("avif-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Avif", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Heif", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Containers/HeifMeta.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Containers/IsoTrack.cs", target.SourcePaths);

        // D14's limits.
        DecodeLimits limits = AvifDecodeTarget.Limits();
        Assert.Equal(
            (1_048_576L, 4, 64, 1_048_576L, 1_048_576L, 67_108_864L),
            (
                limits.MaxPixels,
                limits.MaxFrames,
                limits.MaxItems,
                limits.MaxItemBytes,
                limits.MaxInputBytes,
                limits.MaxDecompressedBytes
            )
        );

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.avif-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/avif-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "avif-decode", "avif-decode.dict"))));
        Assert.True(File.Exists(SeedPath("fuzz-worst.avif")));
    }

    public static IEnumerable<TheoryDataRow<string>> SeedsAndCases()
    {
        IEnumerable<string> seeds = Directory
            .EnumerateFiles(SeedPath(""))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .Select(name => $"seeds/{name}");
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllText(CasePath("cases.json")));
        string[] corpus =
        [
            .. cases
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Where(c => c.GetProperty("bytes").GetInt64() <= AvifDecodeTarget.MaxFileBytes)
                .Select(c => $"conformance/{c.GetProperty("file").GetString()}"),
        ];
        return seeds.Concat(corpus).Select(name => new TheoryDataRow<string>(name));
    }

    // Every seed and every avif-decode case within the input ceiling, refused ones included, passes under each selector:
    // a decode, or a refusal of an expected type.
    [Theory]
    [MemberData(nameof(SeedsAndCases))]
    public void Seeds_and_cases_fail_only_as_expected(string name)
    {
        byte[] file = name.StartsWith("seeds/", StringComparison.Ordinal)
            ? File.ReadAllBytes(SeedPath(name["seeds/".Length..]))
            : File.ReadAllBytes(CasePath(name["conformance/".Length..]));
        if (file.AsSpan().StartsWith("version https://git-lfs"u8))
            Assert.Skip("the conformance/avif-decode cases are not fetched from Git LFS");
        foreach (byte selector in Selectors)
        {
            var (verdict, _) = Evaluate(Input(selector, file), FuzzOracle.TheoryDeadline);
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

    // The peak input decodes within the budgets under every frame and under its last frame alone, with grain (D14).
    [Fact]
    public void Worst_seed_passes_within_budget()
    {
        foreach (var (selector, verdict, _) in RunWorstSeed())
        {
            Assert.True(verdict.Kind == FuzzKind.Pass, $"selector {selector}: {verdict.Kind}: {verdict.Message}");
            // A seed refused early would meet the budgets without measuring the decode.
            Assert.True(verdict.ExceptionType is null, $"selector {selector}: {verdict.ExceptionType}: {verdict.Message}");
        }
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Fact]
    [Trait("Category", "Timing")]
    public void Worst_seed_runs_within_the_bound()
    {
        var runs = RunWorstSeed();
        Assert.SkipWhen(
            typeof(AvifCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        foreach (var (selector, _, time) in runs)
            Assert.True(time < TimeSpan.FromSeconds(4), $"selector {selector}: {time.TotalMilliseconds:F0} ms");
    }

    private List<(byte Selector, FuzzVerdict Verdict, TimeSpan Time)> RunWorstSeed()
    {
        byte[] file = File.ReadAllBytes(SeedPath("fuzz-worst.avif"));
        Assert.True(file.Length <= AvifDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        using IByteSource source = ByteSource.FromMemory(file);
        int frames = new AvifCodec().Identify(source, AvifDecodeTarget.Limits(), CancellationToken.None).FrameCount ?? 1;
        Assert.Equal(4, frames);
        var runs = new List<(byte, FuzzVerdict, TimeSpan)>();
        // Every frame with grain, and the last frame alone with grain.
        foreach (byte selector in new[] { (byte)3, (byte)((12 * (frames - 1)) + 9) })
        {
            var watch = Stopwatch.StartNew();
            var (verdict, _) = Evaluate(Input(selector, file), FuzzOracle.TheoryDeadline);
            watch.Stop();
            output.WriteLine(
                $"selector {selector}: {watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                    + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                    + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
            );
            runs.Add((selector, verdict, watch.Elapsed));
        }
        return runs;
    }
}
