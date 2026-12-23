using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.IO.Compression;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// D17's tiff-decode target. Its seeds are the conformance/tiff cases and seeds/fuzz-worst.tif, overlapping full
// directories; its corpus holds every conformance/tiff case of at most 4 KiB by id.
public sealed class TiffDecodeTargetTests(ITestOutputHelper output)
{
    private const int CorpusCaseBytes = 4096;

    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static FuzzTarget TiffDecode =>
        FuzzTargets.Find("tiff-decode") ?? throw new InvalidOperationException("no tiff-decode");

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "tiff-decode", .. parts]));

    private static FuzzVerdict Evaluate(byte[] input, TimeSpan? deadline = null)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(TiffDecode, input, deadline ?? FuzzOracle.TheoryDeadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = TiffDecode;
        Assert.Equal("tiff-decode.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Tiff", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Jpeg", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Compression/CcittFaxDecoder.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Compression/LzwDecoder.cs", target.SourcePaths);

        DecodeLimits limits = TiffDecodeTarget.Limits();
        Assert.Equal(
            (4_194_304L, 16_384, 16_384, 67_108_864L, 16_777_216L, 1_048_576L),
            (
                limits.MaxPixels,
                limits.MaxWidth,
                limits.MaxHeight,
                limits.MaxDecompressedBytes,
                limits.MaxInputBytes,
                limits.MaxMetadataBytes
            )
        );

        RegisteredAsset asset = VerificationAssets.Locate().Register.ById("fuzz.tiff-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/tiff-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(StorePath("tiff-decode.dict")));
        Assert.True(File.Exists(StorePath("seeds", "fuzz-worst.tif")));
    }

    // A run identifies, decodes the pages and decodes page 0's top-left quarter.
    [Fact]
    public void Run_takes_every_step()
    {
        var file = new TiffTestFile();
        file.Add(file.Page(6, 4));
        file.Add(file.Page(3, 5, samples: 3, photometric: 2));
        var steps = new List<string>();
        var context = new FuzzContext(CancellationToken.None);
        TiffDecodeTarget.RunHook = steps.Add;
        try
        {
            TiffDecode.Run(file.Build(), context);
        }
        finally
        {
            TiffDecodeTarget.RunHook = null;
        }

        Assert.Equal(["identify", "pages", "region"], steps);
        Assert.Null(context.Sink?.Violation);
        Assert.True(context.Sink?.BeginSeen);
    }

    // A file of more pages than a run decodes stops at the fifth page's Begin, and the run passes.
    [Fact]
    public void A_run_decodes_the_first_four_pages()
    {
        var file = new TiffTestFile();
        for (int page = 0; page < 6; page++)
            file.Add(file.Page(2 + page, 2));
        FuzzVerdict verdict = Evaluate(file.Build());
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Null(verdict.ExceptionType);
    }

    // Until the target's first campaign the store's corpus is every conformance/tiff case of at most 4 KiB, unchanged; a
    // campaign's take may replace it with the merge's units, which FuzzReplayTests runs.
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
            byte[] file = TiffCorpus.Input(TiffCorpus.Commit, TiffCorpus.Case(TiffCorpus.Commit, id));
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
        byte[] file = TiffCorpus.Input(TiffCorpus.Commit, TiffCorpus.Case(TiffCorpus.Commit, id));
        FuzzVerdict verdict = Evaluate(file);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{id}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(
            verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
            $"{id}: {verdict.ExceptionType}: {verdict.Message}"
        );
    }

    [Fact]
    public void Worst_seed_is_built_by_its_builder() =>
        Assert.Equal(OverlappingDirectories(400), File.ReadAllBytes(StorePath("seeds", "fuzz-worst.tif")));

    // D17's worst seed: Identify walks the overlapping directories until the parsed entries pass 1 MiB, within the 10 s a
    // campaign gives an input.
    [Fact]
    public void Worst_seed_is_stopped_by_the_parsed_entry_total()
    {
        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(StorePath("seeds", "fuzz-worst.tif")), FuzzOracle.ReplayDeadline);
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Equal(typeof(ImageLimitExceededException).FullName, verdict.ExceptionType);
        Assert.Contains("MaxMetadataBytes", verdict.Message ?? "", StringComparison.Ordinal);
    }

    // README "Adding a target" step 5: four pages that the call's 64 MiB admits, each of another path, every step
    // decoded within the budgets.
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
            typeof(TiffCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunPeakInput()
    {
        byte[] file = PeakInput();
        Assert.True(file.Length <= TiffDecodeTarget.MaxFileBytes, $"{file.Length} bytes");
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            ImageInfo info = new TiffCodec().Identify(source, TiffDecodeTarget.Limits(), CancellationToken.None);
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

    private static IEnumerable<string> CaseIds()
    {
        using JsonDocument manifest = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "tiff", "manifest.json")))
        );
        return [.. manifest.RootElement.GetProperty("cases").EnumerateArray().Select(row => row.GetProperty("id").GetString()!)];
    }

    // Directories of 4,096 entries at 12-byte steps, each table overlapping the next: directory i's next-directory
    // field falls in record i + 4096 and names directory i + 1 (TiffLimitsTests' file).
    private static byte[] OverlappingDirectories(int count)
    {
        const int Base = 8;
        const int Entries = 4096;
        int records = Entries + count;
        var file = new byte[Base + (records * 12)];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), Base);
        for (int r = 0; r < records; r++)
        {
            Span<byte> record = file.AsSpan(Base + (r * 12), 12);
            BinaryPrimitives.WriteUInt16LittleEndian(record, Entries);
            if (r >= Entries)
                BinaryPrimitives.WriteUInt32LittleEndian(record[2..], (uint)(Base + (12 * (r - Entries + 1))));
        }

        return file;
    }

    // Page 0, a progressive 4:2:0 JPEG strip of 2048x2048 (12 MiB delivered); page 1, 2048x2048 16-bit RGB in eight
    // Deflate strips with the predictor (24 MiB); page 2, 2048x1024 16-bit RGBA in 32 LZW tiles (16 MiB); page 3, a
    // 4096x1024 Group 4 page (4 MiB). 56 MiB in all, and the region decodes page 0 again.
    internal static byte[] PeakInput()
    {
        var file = new TiffTestFile();
        file.AddProgressiveJpegPage(2048);

        byte[] deflateStrip = Deflate(new byte[256 * 2048 * 6]);
        file.Add(file.Page(2048, 1, bitsPerSample: 16, samples: 3, photometric: 2))
            .Remove(257)
            .Long(257, 2048)
            .Remove(259)
            .Short(259, 8)
            .Short(317, 2)
            .Remove(278)
            .Long(278, 256)
            .Segments([.. Enumerable.Repeat(deflateStrip, 8)]);

        byte[] lzwTile = Lzw(new byte[256 * 256 * 8]);
        file.Add(file.Page(2048, 1, bitsPerSample: 16, samples: 4, photometric: 2))
            .Remove(257)
            .Long(257, 1024)
            .Remove(259)
            .Short(259, 5)
            .Short(338, 2)
            .Remove(278)
            .Long(322, 256)
            .Long(323, 256)
            .Segments([.. Enumerable.Repeat(lzwTile, 32)], tiles: true);

        // Each white line is one vertical-mode-0 bit against the white line above, then the end of the block.
        byte[] fax = [.. Enumerable.Repeat((byte)0xFF, 1024 / 8), 0x00, 0x10, 0x01];
        file.Add(file.Page(4096, 1, bitsPerSample: 1, photometric: 0))
            .Remove(257)
            .Long(257, 1024)
            .Remove(259)
            .Short(259, 4)
            .Remove(278)
            .Long(278, 1024)
            .Strip(fax);
        return file.Build();
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(data);
        return output.ToArray();
    }

    private static byte[] Lzw(byte[] data)
    {
        var output = new ArrayBufferWriter<byte>();
        var encoder = new LzwEncoder(LzwOptions.Tiff, output);
        encoder.Encode(data);
        encoder.Finish();
        return output.WrittenSpan.ToArray();
    }
}
