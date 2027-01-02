using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Heic.Hevc;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The store's seeds are every conformance/hevc case, malformed and unsupported ones included, each its Annex B units in
// the target's form behind selector 3 (4-byte lengths, consecutive pictures), named by the case's id; corpus/ holds
// those of at most 4,096 bytes. The peak input, seeds/fuzz-worst.hevc, is one 1024x1024 (MaxPixels) 10-bit 4:2:0
// picture of seeded noise (hevc_generate's pattern source, seed 1) HM coded at QP 40, its parameter sets once and its
// slice data four times, behind selector 3: four pictures, 1,015,284 bytes.
public sealed class HevcStreamTargetTests(ITestOutputHelper output)
{
    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(LimitExceededException).FullName!,
    ];

    private static FuzzTarget HevcStream =>
        FuzzTargets.Find("hevc-stream") ?? throw new InvalidOperationException("no hevc-stream");

    private static string StorePath(string part, string name) =>
        VerificationAssets.Path(Path.Combine("fuzz", "hevc-stream", part, name));

    private static FuzzVerdict Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(HevcStream, input, deadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = HevcStream;
        Assert.Equal("hevc-stream.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Heic/Hevc", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/HeicDecodeTarget.cs", target.SourcePaths);

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.hevc-stream");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/hevc-stream/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path(Path.Combine("fuzz", "hevc-stream", "hevc-stream.dict"))));
        Assert.True(File.Exists(StorePath("seeds", "fuzz-worst.hevc")));
    }

    [Fact]
    public void Selector_chooses_the_length_size_and_the_pictures()
    {
        List<byte[]> units = HevcStreams.Split(HevcStreams.Read("hevc", HevcStreams.Row("hevc", "unfiltered-main-ctb64")));
        (int Selector, (int, bool) Expected)[] table =
        [
            (0, (4, false)),
            (1, (2, false)),
            (2, (1, false)),
            (3, (4, true)),
            (4, (2, true)),
            (5, (1, true)),
        ];
        foreach (var (selector, expected) in table)
        {
            // A 1-byte length cannot hold the slice data, so those selectors are tried on the shorter units.
            byte[] input = HevcStreamTarget.FromUnits(
                expected.Item1 == 1 ? units.Where(unit => unit.Length < 256) : units,
                (byte)selector
            );
            var calls = new List<(int, bool)>();
            HevcStreamTarget.RunHook = (size, pictures) => calls.Add((size, pictures));
            try
            {
                Record.Exception(() => HevcStream.Run(input, new FuzzContext(CancellationToken.None)));
            }
            finally
            {
                HevcStreamTarget.RunHook = null;
            }
            Assert.Equal([expected], calls);
        }
    }

    // One picture under selector 0, as an item's data is decoded; under selector 3 consecutive pictures through one
    // decoder, up to four.
    [Fact]
    public void Pictures_mode_decodes_each_picture()
    {
        List<byte[]> units = HevcStreams.Split(HevcStreams.Read("hevc", HevcStreams.Row("hevc", "unfiltered-main-ctb64")));
        byte[][] parameterSets = [.. units.Where(unit => ((unit[0] >> 1) & 63) is >= 32 and <= 34)];
        byte[][] slices = [.. units.Where(unit => ((unit[0] >> 1) & 63) < 32)];
        byte[][] twice = [.. parameterSets, .. slices, .. slices];

        Assert.Throws<MalformedFileException>(() =>
            HevcStream.Run(HevcStreamTarget.FromUnits(twice, 0), new FuzzContext(CancellationToken.None))
        );

        var rows = new List<long>();
        HeicCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == HeicCheckpoint.CtuRow && value == 0)
                rows.Add(value);
        };
        try
        {
            HevcStream.Run(HevcStreamTarget.FromUnits(twice, 3), new FuzzContext(CancellationToken.None));
            Assert.Equal(2, rows.Count);
            rows.Clear();
            byte[][] six = [.. parameterSets, .. Enumerable.Repeat(slices, 6).SelectMany(s => s)];
            HevcStream.Run(HevcStreamTarget.FromUnits(six, 3), new FuzzContext(CancellationToken.None));
            Assert.Equal(HevcStreamTarget.MaxPictures, rows.Count);
        }
        finally
        {
            HeicCheckpoints.Hook = null;
        }
    }

    public static IEnumerable<TheoryDataRow<string>> Seeds() =>
        Directory
            .EnumerateFiles(StorePath("seeds", ""))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)
            .Select(name => new TheoryDataRow<string>(name));

    // Every seed is its case's units, and passes under both modes and the 4-byte length.
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Seeds_fail_only_as_expected(string name)
    {
        byte[] seed = File.ReadAllBytes(StorePath("seeds", name));
        if (name != "fuzz-worst.hevc")
        {
            byte[] expected = HevcStreamTarget.FromUnits(
                HevcStreams.Split(HevcStreams.Read("hevc", HevcStreams.Row("hevc", name))),
                3
            );
            Assert.Equal(expected, seed);
            string corpus = StorePath("corpus", name);
            Assert.Equal(seed.Length <= 4_096, File.Exists(corpus));
            if (File.Exists(corpus))
                Assert.Equal(seed, File.ReadAllBytes(corpus));
        }
        foreach (byte selector in new byte[] { 0, 3 })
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

    // The peak input decodes its four pictures within the budgets.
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
            typeof(HeicCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunWorstSeed()
    {
        byte[] seed = File.ReadAllBytes(StorePath("seeds", "fuzz-worst.hevc"));
        Assert.True(seed.Length - 1 <= HevcStreamTarget.MaxFileBytes, $"{seed.Length} bytes");
        Assert.Equal(3, seed[0]);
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
