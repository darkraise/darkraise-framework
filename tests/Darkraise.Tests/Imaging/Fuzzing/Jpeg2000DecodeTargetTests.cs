using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Jpeg2000;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The jpeg2000-decode target. Its seeds are the conformance/jpeg2000 cases; its corpus holds every one of at most 1 KiB
// by id.
public sealed class Jpeg2000DecodeTargetTests(ITestOutputHelper output)
{
    private const int CorpusCaseBytes = 1024;

    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static FuzzTarget Jpeg2000Decode =>
        FuzzTargets.Find("jpeg2000-decode") ?? throw new InvalidOperationException("no jpeg2000-decode");

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "jpeg2000-decode", .. parts]));

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Jpeg2000Decode, input, FuzzOracle.TheoryDeadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = Jpeg2000Decode;
        Assert.Equal("jpeg2000-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Jpeg2000", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Containers/IsoBmffReader.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/DecodeLimitsExtensions.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Tiff/TiffLab.cs", target.SourcePaths);

        DecodeLimits limits = Jpeg2000DecodeTarget.Limits();
        Assert.Equal(
            (1_048_576L, 16_384, 16_384, 33_554_432L, 16_777_216L, 1_048_576L),
            (
                limits.MaxPixels,
                limits.MaxWidth,
                limits.MaxHeight,
                limits.MaxDecompressedBytes,
                limits.MaxInputBytes,
                limits.MaxMetadataBytes
            )
        );

        RegisteredAsset asset = VerificationAssets.Locate().Register.ById("fuzz.jpeg2000-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/jpeg2000-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(StorePath("jpeg2000-decode.dict")));
    }

    [Theory]
    [InlineData("rgb-8")]
    [InlineData("jp2-palette-4")]
    public void Run_takes_every_step(string id)
    {
        var steps = new List<string>();
        var context = new FuzzContext(CancellationToken.None);
        Jpeg2000DecodeTarget.RunHook = steps.Add;
        try
        {
            Jpeg2000Decode.Run(Jpeg2000Assets.Bytes(CodestreamBytes.File(id)), context);
        }
        finally
        {
            Jpeg2000DecodeTarget.RunHook = null;
        }

        Assert.Equal(["identify", "decode", "scaled", "region", "components"], steps);
        Assert.Null(context.Sink?.Violation);
        Assert.True(context.Sink?.BeginSeen);
    }

    // Until the target's first campaign the store's corpus is every conformance/jpeg2000 case of at most 1 KiB,
    // unchanged; a campaign's take may replace it with the merge's units, which FuzzReplayTests runs.
    [Fact]
    public void Corpus_is_the_small_conformance_cases()
    {
        string[] names = [.. Directory.EnumerateFiles(StorePath("corpus")).Select(Path.GetFileName).OfType<string>()];
        if (File.ReadLines(StorePath("campaigns.jsonl")).Any(line => line.Trim().Length > 0))
        {
            Assert.Contains(names, name => !name.StartsWith('.'));
            return;
        }

        var small = new List<string>();
        foreach (string id in CaseIds())
        {
            byte[] file = Jpeg2000Assets.Bytes(CodestreamBytes.File(id));
            if (file.Length > CorpusCaseBytes)
                continue;
            small.Add(id);
            Assert.Equal(file, File.ReadAllBytes(StorePath("corpus", id)));
        }

        Assert.Equal(small.Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
    }

    public static TheoryData<string> Cases() => [.. CaseIds()];

    // Every commit case, refused ones included, passes: a decode, or a refusal of an expected type.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Cases_fail_only_as_expected(string id)
    {
        FuzzVerdict verdict = Evaluate(Jpeg2000Assets.Bytes(CodestreamBytes.File(id)));
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{id}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(
            verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
            $"{id}: {verdict.ExceptionType}: {verdict.Message}"
        );
    }

    // The largest untiled picture the limits admit, every step decoded within the budgets.
    [Fact]
    public void Peak_input_passes_within_budget()
    {
        var (verdict, _) = RunPeakInput();
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        // A peak input refused early would meet the budgets without measuring the decode.
        Assert.True(verdict.ExceptionType is null, $"{verdict.ExceptionType}: {verdict.Message}");
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Fact]
    [Trait("Category", "Timing")]
    public void Peak_input_runs_within_the_bound()
    {
        var (_, time) = RunPeakInput();
        Assert.SkipWhen(
            typeof(Jpeg2000Codec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunPeakInput()
    {
        using PixelBuffer picture = Jpeg2000EncodeTests.Picture(1024, 1024, PixelFormat.Rgb8);
        byte[] file = Jpeg2000EncodeTests.Encode(picture, new Jpeg2000EncoderOptions { CompressionRatios = [3.5] });
        Assert.InRange(file.Length, Jpeg2000DecodeTarget.MaxFileBytes / 2, Jpeg2000DecodeTarget.MaxFileBytes);
        var watch = Stopwatch.StartNew();
        FuzzVerdict verdict = Evaluate(file);
        watch.Stop();
        output.WriteLine(
            $"{file.Length} bytes, {watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );
        return (verdict, watch.Elapsed);
    }

    private static IEnumerable<string> CaseIds() => [.. CodestreamBytes.Ids("decode"), .. CodestreamBytes.Ids("refuse")];
}
