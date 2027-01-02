using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Darkraise.Tests.Imaging.Codecs.Raw;
using Darkraise.Tests.Imaging.Codecs.Raw.Compression;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The raw-lossless-jpeg target. Its seeds are the first stream of every lossless JPEG case of conformance/raw-dng behind a
// selector of 0, two streams with subsampled components, which DNG does not store, and fuzz-worst.ljpeg; until the first
// campaign its corpus is the cases' streams.
public sealed class RawLosslessJpegTargetTests(ITestOutputHelper output)
{
    private const string Worst = "fuzz-worst.ljpeg";
    private const int WorstSide = 2048;

    private static FuzzTarget LosslessJpeg =>
        FuzzTargets.Find("raw-lossless-jpeg") ?? throw new InvalidOperationException("no raw-lossless-jpeg");

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "raw-lossless-jpeg", .. parts]));

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(LosslessJpeg, input, FuzzOracle.TheoryDeadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = LosslessJpeg;
        Assert.Equal(["Darkraise.Imaging.Formats.Raw"], target.InstrumentPrefixes);
        Assert.Contains("src/Darkraise/Imaging/Formats/Raw/Compression/LosslessJpegReader.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Formats/Raw/Compression/LosslessJpegTable.cs", target.SourcePaths);
        Assert.Equal("raw-lossless-jpeg.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.True(File.Exists(StorePath("raw-lossless-jpeg.dict")));
        Assert.Equal("fuzz/raw-lossless-jpeg/**", VerificationAssets.Locate().Register.ById("fuzz.raw-lossless-jpeg").PathGlob);
    }

    [Fact]
    public void The_store_holds_every_seed()
    {
        IReadOnlyDictionary<string, byte[]> seeds = Seeds();
        Assert.Equal(20, seeds.Count);
        Assert.Equal(
            seeds.Keys.Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(StorePath("seeds")).Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );
        foreach ((string name, byte[] seed) in seeds)
            Assert.Equal(seed, File.ReadAllBytes(StorePath("seeds", name)));
        if (File.ReadLines(StorePath("campaigns.jsonl")).Any(line => line.Trim().Length > 0))
            return;

        string[] cases = [.. seeds.Keys.Where(name => !name.Contains('.', StringComparison.Ordinal))];
        Assert.Equal(17, cases.Length);
        foreach (string name in cases)
            Assert.Equal(seeds[name], File.ReadAllBytes(StorePath("corpus", name)));
    }

    // A seed is decoded to its end, with either selector bit too, but for the one with differences of category 16, which take
    // no bits of their own in it.
    [Fact]
    public void Seeds_are_read_whole()
    {
        foreach ((string name, byte[] seed) in Seeds())
        {
            foreach (byte selector in (byte[])[0, 1, 2])
            {
                FuzzVerdict verdict = Evaluate([selector, .. seed.AsSpan(1)]);
                Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}: {verdict.Kind} {verdict.Message}\n{verdict.StackTrace}");
                Assert.True(
                    (verdict.ExceptionType is null) == (name != "ljpeg-16-full-range" || selector != 1),
                    $"{name}, selector {selector}: {verdict.Message}"
                );
            }
        }
    }

    // The widest row of the most samples a unit has, and tables of 17 bytes each to the end of the data.
    [Fact]
    public void The_largest_requests_and_the_most_tables_pass_within_budget()
    {
        byte[] wide = new LosslessJpegStream
        {
            Width = 65_535,
            Height = 1,
            Components = 4,
        }.ToArray();
        // 3,854 tables without a code fill a marker segment of 65,520 bytes.
        byte[] segment = [0xFF, 0xC4, 0xFF, 0xF0, .. new byte[3854 * 17]];
        List<byte> tables = [0xFF, 0xD8];
        while (tables.Count + segment.Length <= RawLosslessJpegTarget.MaxDataBytes)
            tables.AddRange(segment);

        foreach (byte[] stream in (byte[][])[wide, [.. tables]])
        {
            FuzzVerdict verdict = Evaluate([0, .. stream]);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
            output.WriteLine($"{verdict.Message}; {Figures(verdict)}");
        }
    }

    [Fact]
    public void Worst_seed_passes_within_budget()
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(StorePath("seeds", Worst)));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Null(verdict.ExceptionType);
        output.WriteLine(Figures(verdict));
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Fact]
    [Trait("Category", "Timing")]
    public void Worst_seed_runs_within_the_bound()
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(StorePath("seeds", Worst)));
        Assert.SkipWhen(
            typeof(LosslessJpegReader).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(verdict.Elapsed < TimeSpan.FromSeconds(4), $"{verdict.Elapsed.TotalMilliseconds:F0} ms");
    }

    // The reader fails with these alone.
    [Fact]
    public void Another_exception_is_a_crash()
    {
        Assert.True(LosslessJpeg.Expected!(new MalformedFileException("damaged")));
        Assert.True(LosslessJpeg.Expected!(new UnsupportedFormatException("five components")));
        Assert.True(LosslessJpeg.Expected!(new LimitExceededException("too large")));
        Assert.False(LosslessJpeg.Expected!(new ArgumentOutOfRangeException()));
        Assert.False(LosslessJpeg.Expected!(new InvalidOperationException()));
    }

    internal static IReadOnlyDictionary<string, byte[]> Seeds()
    {
        var seeds = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (RawCorpusCase sample in RawCorpusCase.All.Where(sample => !sample.Refuse && sample.Values(259) is [7]))
        {
            byte[] file = File.ReadAllBytes(sample.FilePath);
            ulong[] offsets = sample.Values(324) is { Length: > 0 } tiles ? tiles : sample.Values(273);
            ulong[] counts = sample.Values(325) is { Length: > 0 } bytes ? bytes : sample.Values(279);
            byte[] stream = file.AsSpan((int)offsets[0], (int)counts[0]).ToArray();
            if (IsLossless(stream))
                seeds.Add(sample.Id, [0, .. stream]);
        }

        seeds.Add("subsampled-2x1.ljpeg", [0, .. Subsampled(0x21, 2)]);
        seeds.Add("subsampled-2x2.ljpeg", [0, .. Subsampled(0x22, 4)]);
        seeds.Add(Worst, [0, .. MostSamples()]);
        return seeds;
    }

    private static bool IsLossless(ReadOnlySpan<byte> stream)
    {
        int at = 2;
        while (stream[at + 1] is not (>= 0xC0 and <= 0xC3))
            at += 2 + (stream[at + 2] << 8 | stream[at + 3]);
        return stream[at + 1] == 0xC3;
    }

    private static byte[] Subsampled(byte factors, int luma)
    {
        var stream = new LosslessJpegStream
        {
            Width = 16,
            Height = 8,
            Components = 3,
            Precision = 15,
            FirstFactors = factors,
        };
        int units = 8 * (luma == 4 ? 4 : 8);
        for (int i = 0; i < units; i++)
            stream.Units(luma, luma + 2, [.. Enumerable.Range(0, luma + 2).Select(k => (i * 5 + k * 3) % 17 - 8)]);
        return stream.ToArray();
    }

    // Four million differences of 0, each one bit.
    private static byte[] MostSamples()
    {
        var stream = new LosslessJpegStream
        {
            Width = WorstSide,
            Height = WorstSide,
            Precision = 16,
            HuffmanTables = LosslessJpegStream.Table(0, [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [0]),
        };
        for (int i = 0; i < WorstSide * WorstSide / 16; i++)
            stream.Put(0, 16);
        return stream.ToArray();
    }

    private static string Figures(FuzzVerdict verdict) =>
        $"MaxRequest {verdict.MaxRequestBytes}; BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}; "
        + $"{verdict.Elapsed.TotalMilliseconds:F0} ms";
}
