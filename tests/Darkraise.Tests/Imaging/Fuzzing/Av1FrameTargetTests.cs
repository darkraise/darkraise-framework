using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Avif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The store's seeds are av1-streams' cases of at most 16 KB, each its first eight temporal units in the target's form
// behind selector 0, named by the case's path under cases/ with "--" for the "/" after items and without the extension. The peak input,
// seeds/fuzz-worst.av1, is eight 512x512 key frames at 12 bits in 4:2:0 with loop restoration and grain parameters in
// one temporal unit, behind selector 1: the samples of a sequence the generator's libaom build wrote (avif_decode_encode
// at speed 6, quality 52, restoration on, denoise-noise-level 25, every frame a key frame, no alpha). Av1FrameTarget's
// remarks give the measurements.
public sealed class Av1FrameTargetTests(ITestOutputHelper output)
{
    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(LimitExceededException).FullName!,
    ];

    private static FuzzTarget Av1Frame => FuzzTargets.Find("av1-frame") ?? throw new InvalidOperationException("no av1-frame");

    private static string SeedPath(string name) => VerificationAssets.Path(Path.Combine("fuzz", "av1-frame", "seeds", name));

    private static string CasesPath(string name) =>
        VerificationAssets.Path(Path.Combine("conformance", "av1-streams", "cases", name));

    private static FuzzVerdict Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Av1Frame, input, deadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = Av1Frame;
        Assert.Equal("av1-frame.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Avif/Av1", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/AvifDecodeTarget.cs", target.SourcePaths);

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.av1-frame");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/av1-frame/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "av1-frame", "av1-frame.dict"))));
        Assert.True(File.Exists(SeedPath("fuzz-worst.av1")));
    }

    [Fact]
    public void Selector_chooses_grain_and_the_operating_point()
    {
        byte[] seed = File.ReadAllBytes(SeedPath("compose-key-after-hidden"));
        foreach (var (selector, expected) in new[] { (0, (0, true)), (1, (0, false)), (6, (3, true)), (7, (3, false)) })
        {
            var calls = new List<(int, bool)>();
            Av1FrameTarget.RunHook = (point, grain) => calls.Add((point, grain));
            try
            {
                Av1Frame.Run((byte[])[(byte)selector, .. seed.AsSpan(1)], new FuzzContext(CancellationToken.None));
            }
            finally
            {
                Av1FrameTarget.RunHook = null;
            }
            Assert.Equal([expected], calls);
        }
    }

    // Each record gets its size field from its own length: the stream an input stands for is the stream it was made of,
    // and a payload that grows still ends where its record does.
    [Fact]
    public void Records_carry_their_real_length()
    {
        byte[] seed = File.ReadAllBytes(SeedPath("compose-key-after-hidden"));
        byte[] obus = Av1FrameTarget.Obus(seed.AsSpan(1));
        Assert.Equal(seed, Av1FrameTarget.FromObus(obus, seed[0]));

        int separator = seed.AsSpan().IndexOf(Av1FrameTarget.Separator);
        byte[] grown = [.. seed.AsSpan(0, separator), 0x55, 0x55, .. seed.AsSpan(separator)];
        byte[] regrown = Av1FrameTarget.Obus(grown.AsSpan(1));
        Assert.Equal(obus.Length + 2 + LebGrowth(seed.AsSpan(1, separator - 1)), regrown.Length);
        Assert.Equal(grown, Av1FrameTarget.FromObus(regrown, grown[0]));
    }

    // The bytes the record's size field grows by when its payload grows by two.
    private static int LebGrowth(ReadOnlySpan<byte> record)
    {
        int headerBytes = (record[0] & 4) != 0 ? 2 : 1;
        int length = record.Length - headerBytes;
        return Leb(length + 2) - Leb(length);

        static int Leb(int value) =>
            value < 0x80 ? 1
            : value < 0x4000 ? 2
            : value < 0x200000 ? 3
            : 4;
    }

    public static IEnumerable<TheoryDataRow<string>> Seeds() =>
        Directory
            .EnumerateFiles(SeedPath(""))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .Select(name => new TheoryDataRow<string>(name));

    // Every seed is its case's first eight temporal units, and passes under grain on and off and two operating points.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Seeds_fail_only_as_expected(string name)
    {
        byte[] seed = File.ReadAllBytes(SeedPath(name));
        if (name != "fuzz-worst.av1")
        {
            string relative = name.StartsWith("items--", StringComparison.Ordinal) ? "items/" + name["items--".Length..] : name;
            string? file = new[] { ".obu", ".ivf" }.Select(ext => CasesPath(relative + ext)).FirstOrDefault(File.Exists);
            Assert.True(file is not null, $"{name}: no av1-streams case");
            byte[] data = File.ReadAllBytes(file);
            if (!data.AsSpan().StartsWith("version https://git-lfs"u8))
            {
                byte[] units = [.. IvfFile.Units(data).Take(8).SelectMany(unit => unit)];
                Assert.Equal(Av1FrameTarget.FromObus(units, 0), seed);
            }
        }
        foreach (byte selector in new byte[] { 0, 1, 4 })
        {
            FuzzVerdict verdict = Evaluate([selector, .. seed.AsSpan(1)], FuzzOracle.TheoryDeadline);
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

    // The peak input decodes all eight frames within the budgets.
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
            typeof(AvifCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunWorstSeed()
    {
        byte[] seed = File.ReadAllBytes(SeedPath("fuzz-worst.av1"));
        Assert.True(seed.Length - 1 <= Av1FrameTarget.MaxFileBytes, $"{seed.Length} bytes");
        Assert.Equal(1, seed[0]);
        var watch = Stopwatch.StartNew();
        FuzzVerdict verdict = Evaluate(seed, FuzzOracle.TheoryDeadline);
        watch.Stop();
        output.WriteLine(
            $"{watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );
        return (verdict, watch.Elapsed);
    }
}
