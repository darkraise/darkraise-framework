using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Heic;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The peak input, seeds/fuzz-worst.heic, is a 1024x1024 (MaxPixels) 10-bit 4:2:0 image with four 1024x1024 10-bit
// 4:0:0 auxiliary images (alpha, depth, an Apple gain map and an unknown URN), each item its own copy of one HM stream:
// seeded noise (hevc_generate's pattern source, seeds 1 and 3) at QP 36 for the colour item and 42 for the four
// auxiliaries, written by heic_generate's box writer, 930,049 bytes. A run decodes the colour item and its alpha twice
// (the image and its region) and each auxiliary once; a grid would cost less, since the region decodes only the
// tiles it touches. The store's corpus/ holds every conformance/heic case, all under 4 KiB, by id.
public sealed class HeicDecodeTargetTests(ITestOutputHelper output)
{
    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static FuzzTarget HeicDecode =>
        FuzzTargets.Find("heic-decode") ?? throw new InvalidOperationException("no heic-decode");

    private static string StorePath(string part, string name) =>
        VerificationAssets.Path(Path.Combine("fuzz", "heic-decode", part, name));

    private static FuzzVerdict Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(HeicDecode, input, deadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = HeicDecode;
        Assert.Equal("heic-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Heic", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Heif", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Containers/HeifMeta.cs", target.SourcePaths);

        // D15's limits.
        DecodeLimits limits = HeicDecodeTarget.Limits();
        Assert.Equal(
            (1_048_576L, 4_096, 4_096, 67_108_864L),
            (limits.MaxPixels, limits.MaxWidth, limits.MaxHeight, limits.MaxDecompressedBytes)
        );

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.heic-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/heic-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "heic-decode", "heic-decode.dict"))));
        Assert.True(File.Exists(StorePath("seeds", "fuzz-worst.heic")));
    }

    // A run identifies, decodes, decodes the region, lists the auxiliary images and decodes at most four of them.
    [Fact]
    public void Run_takes_every_step()
    {
        byte[] file = HeicCorpus.File(HeicCorpus.Row("alpha-depth"));
        var steps = new List<string>();
        var context = new FuzzContext(CancellationToken.None);
        HeicDecodeTarget.RunHook = steps.Add;
        try
        {
            HeicDecode.Run(file, context);
        }
        finally
        {
            HeicDecodeTarget.RunHook = null;
        }
        Assert.Equal(["identify", "decode", "region", "list", "aux-0", "aux-1"], steps);
        Assert.Null(context.Sink?.Violation);
        Assert.True(context.Sink?.BeginSeen);
    }

    // The store's corpus is every conformance/heic case, unchanged.
    [Fact]
    public void Corpus_is_the_conformance_cases()
    {
        string[] names = [.. Directory.EnumerateFiles(StorePath("corpus", "")).Select(Path.GetFileName).OfType<string>()];
        string[] ids = [.. HeicCorpus.Cases.Select(row => row.GetProperty("id").GetString()!)];
        Assert.Equal(ids.Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
        foreach (string id in ids)
            Assert.Equal(HeicCorpus.File(HeicCorpus.Row(id)), File.ReadAllBytes(StorePath("corpus", id)));
    }

    public static TheoryData<string> Cases() => HeicCorpus.Ids(_ => true);

    // Every case, refused ones included, passes: a decode, or a refusal of an expected type.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Cases_fail_only_as_expected(string id)
    {
        FuzzVerdict verdict = Evaluate(HeicCorpus.File(HeicCorpus.Row(id)), FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{id}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(
            verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
            $"{id}: {verdict.ExceptionType}: {verdict.Message}"
        );
    }

    // The peak input decodes every step within the budgets.
    [Fact]
    public void Worst_seed_passes_within_budget()
    {
        var (verdict, _) = RunWorstSeed();
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        // A seed refused early would meet the budgets without measuring the decode.
        Assert.True(verdict.ExceptionType is null, $"{verdict.ExceptionType}: {verdict.Message}");
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Fact]
    [Trait("Category", "Timing")]
    public void Worst_seed_runs_within_the_bound()
    {
        var (_, time) = RunWorstSeed();
        Assert.SkipWhen(
            typeof(HeicCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunWorstSeed()
    {
        byte[] file = File.ReadAllBytes(StorePath("seeds", "fuzz-worst.heic"));
        Assert.True(file.Length <= HeicDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            var codec = new HeicCodec();
            ImageInfo info = codec.Identify(source, HeicDecodeTarget.Limits(), CancellationToken.None);
            Assert.Equal((1024, 1024), (info.Width, info.Height));
            IReadOnlyList<HeicAuxiliaryImage> auxiliaries = codec.GetAuxiliaryImages(
                source,
                HeicDecodeTarget.Limits(),
                CancellationToken.None
            );
            Assert.Equal(HeicDecodeTarget.MaxAuxiliaryDecodes, auxiliaries.Count);
        }
        var watch = Stopwatch.StartNew();
        FuzzVerdict verdict = Evaluate(file, FuzzOracle.TheoryDeadline);
        watch.Stop();
        output.WriteLine(
            $"{watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );
        return (verdict, watch.Elapsed);
    }
}
