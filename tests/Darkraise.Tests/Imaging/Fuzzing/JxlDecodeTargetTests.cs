using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// D17. The store's seeds/ hold every conformance/jpeg-xl case's input.jxl by id, so a campaign fetches no LFS object
// (the corpus keeps each case in a folder, which the campaign's flat seed directories do not read), and
// seeds/fuzz-worst.jxl, the peak input; its corpus/ holds the first 16 cases of at most 4,096 bytes in ordinal order.
public sealed class JxlDecodeTargetTests(ITestOutputHelper output)
{
    internal static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static FuzzTarget JxlDecode => FuzzTargets.Find("jxl-decode") ?? throw new InvalidOperationException("no jxl-decode");

    internal static string StorePath(string target, string part, string name) =>
        VerificationAssets.Path(Path.Combine("fuzz", target, part, name));

    private static FuzzVerdict Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(JxlDecode, input, deadline);
    }

    internal static byte[] CommitInput(string id)
    {
        var (corpus, row) = JxlCorpus.Find(id);
        return corpus.Read(row, "input.jxl").Data!;
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = JxlDecode;
        Assert.Equal("jxl-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/JpegXl", target.SourcePaths);
        foreach (string path in target.SourcePaths)
            Assert.True(File.Exists(Path.Combine(Root(), path)) || Directory.Exists(Path.Combine(Root(), path)), path);

        // D17's limits.
        DecodeLimits limits = JxlDecodeTarget.Limits();
        Assert.Equal((1_048_576L, 16, 67_108_864L), (limits.MaxPixels, limits.MaxFrames, limits.MaxDecompressedBytes));

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.jxl-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/jxl-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "jxl-decode", "jxl-decode.dict"))));
        Assert.True(File.Exists(StorePath("jxl-decode", "seeds", "fuzz-worst.jxl")));
    }

    // A run identifies, decodes every frame, decodes the extra channels and decodes the preview.
    [Fact]
    public void Run_takes_every_step()
    {
        var steps = new List<string>();
        var context = new FuzzContext(CancellationToken.None);
        JxlDecodeTarget.RunHook = steps.Add;
        try
        {
            JxlDecode.Run(CommitInput("synth-preview"), context);
        }
        finally
        {
            JxlDecodeTarget.RunHook = null;
        }
        Assert.Equal(["identify", "frames", "extra", "preview"], steps);
        Assert.Null(context.Sink?.Violation);
        Assert.True(context.Sink?.BeginSeen);
    }

    // The oracle holds each frame and the preview to a whole delivery: a Begin, the image's size and extent, every row.
    [Fact]
    public void A_delivery_that_returned_must_be_whole()
    {
        var format = Darkraise.Imaging.Pixels.PixelFormat.Rgb8;
        var none = new ContractSink(chooseBgra: false);
        var error = Assert.Throws<InvalidOperationException>(() =>
            JxlDecodeTarget.ThrowIfIncomplete(none, 4, 2, format, "Frame 1")
        );
        Assert.Equal("Frame 1 returned without a Begin.", error.Message);

        var part = new ContractSink(chooseBgra: false);
        part.Begin(
            new ImageHeader(
                new Darkraise.Imaging.Primitives.SizeI(4, 2),
                format,
                1,
                null,
                new Darkraise.Imaging.Primitives.RectI(0, 0, 4, 2)
            )
        );
        part.WriteRows(0, 0, 1, new byte[12], 12);
        error = Assert.Throws<InvalidOperationException>(() =>
            JxlDecodeTarget.ThrowIfIncomplete(part, 4, 2, format, "the preview")
        );
        Assert.Equal("the preview returned after 1 of 2 rows.", error.Message);
        error = Assert.Throws<InvalidOperationException>(() => JxlDecodeTarget.ThrowIfIncomplete(part, 4, 3, format, "Frame 0"));
        Assert.StartsWith("Frame 0 has the size 4x2", error.Message, StringComparison.Ordinal);

        part.WriteRows(0, 1, 1, new byte[12], 12);
        Assert.Null(part.Violation);
        JxlDecodeTarget.ThrowIfIncomplete(part, 4, 2, format, "Frame 0");
    }

    // The seeds are every commit case unchanged, and the corpus the first 16 of at most 4,096 bytes.
    [Fact]
    public void Seeds_and_corpus_are_the_commit_cases()
    {
        string[] ids = [.. JxlCorpus.Commit.Cases.Select(JxlCorpus.Id).Order(StringComparer.Ordinal)];
        string[] seeds = Names("jxl-decode", "seeds");
        Assert.Equal([.. ids.Select(id => id + ".jxl").Append("fuzz-worst.jxl").Order(StringComparer.Ordinal)], seeds);
        foreach (string id in ids)
            Assert.Equal(CommitInput(id), File.ReadAllBytes(StorePath("jxl-decode", "seeds", id + ".jxl")));

        string[] small = [.. ids.Where(id => CommitInput(id).Length <= 4096).Take(16)];
        Assert.Equal(small, Names("jxl-decode", "corpus"));
        foreach (string id in small)
            Assert.Equal(CommitInput(id), File.ReadAllBytes(StorePath("jxl-decode", "corpus", id)));
    }

    public static TheoryData<string> Cases() => [.. JxlCorpus.Commit.Cases.Select(JxlCorpus.Id)];

    // Every commit case passes: a decode, or a refusal of an expected type.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Cases_fail_only_as_expected(string id)
    {
        FuzzVerdict verdict = Evaluate(CommitInput(id), FuzzOracle.TheoryDeadline);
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
        // A fuzzing process decodes many inputs, so its code is already compiled and tiered up; a lone first decode
        // here would time the JIT as well.
        RunWorstSeed();
        var (_, time) = RunWorstSeed();
        Assert.SkipWhen(
            typeof(JpegXlCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    // The peak input's sixteen frames take about 2.6 s in Release and about 65 s in Debug, past TheoryDeadline; the
    // budgets are measured here and the time by the Release-only test above.
    private static readonly TimeSpan WorstSeedDeadline = TimeSpan.FromMinutes(4);

    private (FuzzVerdict Verdict, TimeSpan Time) RunWorstSeed()
    {
        byte[] file = File.ReadAllBytes(StorePath("jxl-decode", "seeds", "fuzz-worst.jxl"));
        Assert.True(file.Length <= JxlDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            ImageInfo info = new JpegXlCodec().Identify(source, JxlDecodeTarget.Limits(), CancellationToken.None);
            Assert.Equal(JxlDecodeTarget.Limits().MaxPixels, (long)info.Width * info.Height);
        }
        var watch = Stopwatch.StartNew();
        FuzzVerdict verdict = Evaluate(file, WorstSeedDeadline);
        watch.Stop();
        output.WriteLine(
            $"{watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );
        return (verdict, watch.Elapsed);
    }

    internal static string[] Names(string target, string part) =>
        [
            .. Directory
                .EnumerateFiles(VerificationAssets.Path(Path.Combine("fuzz", target, part)))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Order(StringComparer.Ordinal),
        ];

    private static string Root() => Path.GetFullPath(Path.Combine(VerificationAssets.Path("."), "..", "..", ".."));
}
