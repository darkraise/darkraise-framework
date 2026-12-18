using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// D17. The store's seeds/ hold every jbrd-* case of conformance/jpeg-xl by id in both forms (<id>.jxl unchanged,
// <id>-jbrU.jxl with the Brotli part stored) and seeds/fuzz-worst.jxl, the peak input; its corpus/ holds the first 16
// seeds of at most 4,096 bytes in ordinal order.
public sealed class JxlJbrdTargetTests(ITestOutputHelper output)
{
    private static FuzzTarget JxlJbrd => FuzzTargets.Find("jxl-jbrd") ?? throw new InvalidOperationException("no jxl-jbrd");

    private static FuzzVerdict Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(JxlJbrd, input, deadline);
    }

    private static string[] JbrdIds() =>
        [
            .. JxlCorpus
                .Commit.Cases.Where(row => row.GetProperty("area").GetString() == "jbrd")
                .Select(JxlCorpus.Id)
                .Order(StringComparer.Ordinal),
        ];

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = JxlJbrd;
        Assert.Equal("jxl-jbrd.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/JpegXl", target.SourcePaths);
        Assert.Equal(JxlDecodeTarget.Budgets, target.Budgets);

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.jxl-jbrd");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/jxl-jbrd/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "jxl-jbrd", "jxl-jbrd.dict"))));
        Assert.True(File.Exists(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", "fuzz-worst.jxl")));
    }

    // Each jbrd case in both forms; the stored form, compressed again, rebuilds the same JPEG.
    [Fact]
    public void Seeds_hold_both_forms_of_every_jbrd_case()
    {
        string[] ids = JbrdIds();
        Assert.Equal(12, ids.Length);
        string[] expected = [.. ids.SelectMany(id => new[] { id + ".jxl", id + "-jbrU.jxl" }).Append("fuzz-worst.jxl")];
        Assert.Equal(expected.Order(StringComparer.Ordinal), JxlDecodeTargetTests.Names("jxl-jbrd", "seeds"));
        foreach (string id in ids)
        {
            byte[] file = JxlDecodeTargetTests.CommitInput(id);
            Assert.Equal(file, File.ReadAllBytes(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", id + ".jxl")));
            byte[] stored = File.ReadAllBytes(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", id + "-jbrU.jxl"));
            Assert.Equal(JxlJbrdTarget.Store(file), stored);
            Assert.Equal(Rebuild(file), Rebuild(JxlJbrdTarget.Unstore(stored)));
        }

        string[] small =
        [
            .. JxlDecodeTargetTests
                .Names("jxl-jbrd", "seeds")
                .Where(name => new FileInfo(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", name)).Length <= 4096)
                .Take(16),
        ];
        Assert.Equal(small, JxlDecodeTargetTests.Names("jxl-jbrd", "corpus"));
        foreach (string name in small)
        {
            Assert.Equal(
                File.ReadAllBytes(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", name)),
                File.ReadAllBytes(JxlDecodeTargetTests.StorePath("jxl-jbrd", "corpus", name))
            );
        }
    }

    public static TheoryData<string> Seeds() => [.. JxlDecodeTargetTests.Names("jxl-jbrd", "seeds")];

    // Every seed rebuilds its JPEG within the oracle's checks.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Seeds_rebuild(string name)
    {
        byte[] file = File.ReadAllBytes(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", name));
        FuzzVerdict verdict = Evaluate(file, FuzzOracle.TheoryDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(verdict.ExceptionType is null, $"{name}: {verdict.ExceptionType}: {verdict.Message}");
    }

    // A file without a jbrd box passes, and the oracle sees the rebuild return false.
    [Fact]
    public void A_file_without_a_jbrd_box_passes()
    {
        FuzzVerdict verdict = Evaluate(JxlDecodeTargetTests.CommitInput("synth-preview"), FuzzOracle.TheoryDeadline);
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.Null(verdict.ExceptionType);
    }

    // A damaged stored part is refused with an expected type and writes nothing.
    [Fact]
    public void A_damaged_stored_part_fails_only_as_expected()
    {
        byte[] stored = File.ReadAllBytes(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", "jbrd-com-tail-jbrU.jxl"));
        for (int cut = 1; cut <= 64; cut += 7)
        {
            byte[] damaged = (byte[])stored.Clone();
            damaged[^cut] ^= 0x5A;
            FuzzVerdict verdict = Evaluate(damaged, FuzzOracle.TheoryDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{cut}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
            Assert.True(
                verdict.ExceptionType is null || JxlDecodeTargetTests.ExpectedFailures.Contains(verdict.ExceptionType),
                $"{cut}: {verdict.ExceptionType}: {verdict.Message}"
            );
        }
    }

    [Fact]
    public void Worst_seed_passes_within_budget()
    {
        var (verdict, _) = RunWorstSeed();
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.True(verdict.ExceptionType is null, $"{verdict.ExceptionType}: {verdict.Message}");
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Fact]
    [Trait("Category", "Timing")]
    public void Worst_seed_runs_within_the_bound()
    {
        var (_, time) = RunWorstSeed();
        Assert.SkipWhen(
            typeof(JpegXlCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunWorstSeed()
    {
        byte[] file = File.ReadAllBytes(JxlDecodeTargetTests.StorePath("jxl-jbrd", "seeds", "fuzz-worst.jxl"));
        Assert.True(file.Length <= JxlDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        Assert.NotEmpty(Rebuild(file));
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

    private static byte[] Rebuild(byte[] file)
    {
        using var stream = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(file);
        Assert.True(new JpegXlCodec().TryReconstructJpeg(source, stream, JxlDecodeTarget.Limits(), CancellationToken.None));
        return stream.ToArray();
    }
}
