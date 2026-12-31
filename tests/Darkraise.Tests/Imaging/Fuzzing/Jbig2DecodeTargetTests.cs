using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Jbig2;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The jbig2-decode target. A campaign starts from the conformance/jbig2 cases, which are files, and from its store's
// seeds/: the corpus's embedded images behind the target's length field, and the costliest file the limits admit.
public sealed class Jbig2DecodeTargetTests(ITestOutputHelper output)
{
    // The largest conformance case the starting corpus/ takes; a campaign reads the larger ones from the cases.
    private const int CorpusCaseBytes = 4096;

    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static FuzzTarget Jbig2Decode =>
        FuzzTargets.Find("jbig2-decode") ?? throw new InvalidOperationException("no jbig2-decode");

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "jbig2-decode", .. parts]));

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(Jbig2Decode, input, FuzzOracle.TheoryDeadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = Jbig2Decode;
        Assert.Equal("jbig2-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Jbig2", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Compression/CcittFaxDecoder.cs", target.SourcePaths);

        DecodeLimits limits = Jbig2DecodeTarget.Limits();
        Assert.Equal(
            (4_194_304L, 16_384, 16_384, 67_108_864L, 1_048_576L),
            (limits.MaxPixels, limits.MaxWidth, limits.MaxHeight, limits.MaxDecompressedBytes, limits.MaxInputBytes)
        );

        RegisteredAsset asset = VerificationAssets.Locate().Register.ById("fuzz.jbig2-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/jbig2-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(StorePath("jbig2-decode.dict")));
    }

    [Fact]
    public void A_file_takes_every_step()
    {
        Assert.Equal(
            ["identify", "pages", "region"],
            Steps(Jbig2TestStream.Case("pages-interleaved.jb2"), out FuzzContext context)
        );
        Assert.Null(context.Sink?.Violation);
        Assert.True(context.Sink?.BeginSeen);
    }

    // The first two bytes are the length of the shared segments; one that passes the input is not run.
    [Fact]
    public void Anything_else_is_an_embedded_image()
    {
        byte[] globals = Jbig2TestStream.Case("embedded-pages-interleaved-2.globals");
        byte[] page = Jbig2TestStream.Case("embedded-pages-interleaved-2.page");
        byte[] input = Jbig2DecodeTarget.Embedded(globals, page);

        Assert.Equal([0, (byte)globals.Length, .. globals, .. page], input);
        Assert.Equal(["embedded"], Steps(input, out _));
        Assert.Empty(Steps([0xFF, .. input.AsSpan(1)], out _));
        Assert.Empty(Steps([0], out _));
    }

    [Fact]
    public void A_run_decodes_the_first_four_pages()
    {
        byte[] file = Jbig2TestStream.File([
            .. Enumerable.Range(1, 6).Select(page => Jbig2TestStream.PageInformation((uint)page, (uint)page, 7u + (uint)page, 2)),
        ]);

        FuzzVerdict verdict = Evaluate(file);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Null(verdict.ExceptionType);
    }

    // Until the target's first campaign the store's corpus is every conformance/jbig2 file of at most 4 KiB and the
    // embedded seeds, unchanged; a campaign's take may replace it with the merge's units, which FuzzReplayTests runs.
    [Fact]
    public void Corpus_is_the_small_conformance_cases()
    {
        string[] names = [.. Directory.EnumerateFiles(StorePath("corpus")).Select(Path.GetFileName).OfType<string>()];
        if (File.ReadLines(StorePath("campaigns.jsonl")).Any(line => line.Trim().Length > 0))
        {
            Assert.Contains(names, name => !name.StartsWith('.'));
            return;
        }

        var expected = new List<string>();
        foreach (Jbig2TestStream.Row row in Jbig2TestStream.Rows())
        {
            byte[] input = Input(row);
            if (input.Length <= CorpusCaseBytes)
            {
                expected.Add(row.Id);
                Assert.Equal(input, File.ReadAllBytes(StorePath("corpus", row.Id)));
            }
        }

        Assert.Equal(expected.Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Seeds_are_the_embedded_images_and_the_peak_input()
    {
        string[] expected = [.. EmbeddedRows().Select(row => row.Id), "fuzz-worst.jb2"];

        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(StorePath("seeds")).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)
        );
        Assert.All(EmbeddedRows(), row => Assert.Equal(Input(row), File.ReadAllBytes(StorePath("seeds", row.Id))));
        Assert.Equal(PeakInput(), File.ReadAllBytes(StorePath("seeds", "fuzz-worst.jb2")));
    }

    public static TheoryData<string> Cases() => [.. Jbig2TestStream.Rows().Select(row => row.Id)];

    // Every commit case passes: a decode, or a refusal of an expected type. Of the files the default limits read, the
    // target's refuse one, whose dictionary holds 262,144 symbols.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Cases_fail_only_as_expected(string id)
    {
        Jbig2TestStream.Row row = Jbig2TestStream.Rows().Single(row => row.Id == id);

        FuzzVerdict verdict = Evaluate(Input(row));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{id}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(
            row.Refuse is null && id != "suite-bitmap-symbol-manysyms"
                ? verdict.ExceptionType is null
                : ExpectedFailures.Contains(verdict.ExceptionType),
            $"{id}: {verdict.ExceptionType}: {verdict.Message}"
        );
    }

    // README "Adding a target" step 5: four pages that each spend their 64 MiB on the pixels that take longest.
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
            typeof(Jbig2Codec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunPeakInput()
    {
        byte[] file = PeakInput();
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            ImageInfo info = new Jbig2Codec().Identify(source, Jbig2DecodeTarget.Limits(), CancellationToken.None);
            Assert.Equal((2048, 2048, 4), (info.Width, info.Height, info.FrameCount));
        }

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

    private static List<string> Steps(byte[] input, out FuzzContext context)
    {
        var steps = new List<string>();
        context = new FuzzContext(CancellationToken.None);
        Jbig2DecodeTarget.RunHook = steps.Add;
        try
        {
            Jbig2Decode.Run(input, context);
        }
        finally
        {
            Jbig2DecodeTarget.RunHook = null;
        }

        return steps;
    }

    private static IEnumerable<Jbig2TestStream.Row> EmbeddedRows() => Jbig2TestStream.Rows().Where(row => row.Embedded);

    private static byte[] Input(Jbig2TestStream.Row row) =>
        row.Embedded
            ? Jbig2DecodeTarget.Embedded(
                row.Globals is null ? [] : Jbig2TestStream.Case(row.Globals),
                Jbig2TestStream.Case(row.File)
            )
            : Jbig2TestStream.Case(row.File);

    // Pages of 2048 by 2048 pixels, each under five generic regions of its size: three with a moved adaptive pixel, whose
    // pixels take longest and cost four units, and two without, which bring the page to 66 million units. A few bytes of
    // arithmetic data code each region whole, since past its end the data goes on.
    private static byte[] PeakInput()
    {
        var segments = new List<byte[]>();
        for (uint page = 1; page <= Jbig2DecodeTarget.MaxPages; page++)
        {
            uint first = page * 8;
            segments.Add(Jbig2TestStream.PageInformation(first, page, 2048, 2048));
            for (uint region = 1; region <= 5; region++)
            {
                sbyte moved = region <= 3 ? (sbyte)-7 : (sbyte)3;
                segments.Add(
                    Jbig2TestStream.Segment(
                        first + region,
                        38,
                        page,
                        [],
                        Jbig2TestStream.Region(2048, 2048, 0, 0, Jbig2TestStream.Xor),
                        [0, (byte)moved, 0xFF, 0xFD, 0xFF, 2, 0xFE, 0xFE, 0xFE],
                        [(byte)(page * 37), (byte)(region * 91), 0x5A, 0x13, 0xC4, 0x2F, 0x88, 0x61]
                    )
                );
            }
        }

        return Jbig2TestStream.File([.. segments]);
    }
}
