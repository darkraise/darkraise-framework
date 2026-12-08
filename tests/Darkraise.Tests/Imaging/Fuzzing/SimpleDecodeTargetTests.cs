using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Ico;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Qoi;
using Darkraise.Imaging.Codecs.Tga;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs;
using Darkraise.Imaging.Tests.Codecs.Ico;
using Darkraise.Imaging.Tests.Codecs.Pnm;
using Darkraise.Imaging.Tests.Codecs.Qoi;
using Darkraise.Imaging.Tests.Codecs.Tga;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The five decode targets of the simple formats: bmp-decode, ico-decode, tga-decode, pnm-decode and qoi-decode.
public sealed class SimpleDecodeTargetTests(ITestOutputHelper output)
{
    private const long MiB = 1024 * 1024;

    private static readonly string[] ExpectedFailures =
    [
        typeof(MalformedFileException).FullName!,
        typeof(UnsupportedFormatException).FullName!,
        typeof(ImageLimitExceededException).FullName!,
    ];

    private static readonly string[] Prefixes = ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];

    private static ReadOnlySpan<byte> LfsPointer => "version https://git-lfs.github.com/spec/v1"u8;

    // Folders are relative to src/Darkraise/Imaging/Codecs. SetHook reaches the target's per-thread RunHook.
    private sealed record Simple(
        string Format,
        string WorstSeed,
        Func<Func<IImageCodec>, FuzzTarget> TargetFor,
        Action<Action<string, int>?> SetHook,
        Func<IImageCodec> Codec,
        Func<DecodeLimits> Limits,
        int MaxFileBytes,
        FuzzBudgets Budgets,
        int MaxPixels,
        string[] Folders,
        string[] Files
    )
    {
        public string Id => $"{Format}-decode";

        public FuzzTarget Target => FuzzTargets.Find(Id) ?? throw new InvalidOperationException($"no {Id}");
    }

    private static readonly Simple[] All =
    [
        new(
            "bmp",
            "fuzz-worst.bmp",
            BmpDecodeTarget.TargetFor,
            hook => BmpDecodeTarget.RunHook = hook,
            static () => new BmpCodec(),
            BmpDecodeTarget.Limits,
            BmpDecodeTarget.MaxFileBytes,
            new FuzzBudgets(32 * MiB, 16 * MiB, 256 * MiB, 256 * MiB),
            4_194_304,
            ["Bmp", "Png", "Jpeg"],
            ["SliceSource.cs"]
        ),
        new(
            "ico",
            "fuzz-worst.ico",
            IcoDecodeTarget.TargetFor,
            hook => IcoDecodeTarget.RunHook = hook,
            static () => new IcoCodec(),
            IcoDecodeTarget.Limits,
            IcoDecodeTarget.MaxFileBytes,
            new FuzzBudgets(16 * MiB, 8 * MiB, 256 * MiB, 256 * MiB),
            262_144,
            ["Ico", "Bmp", "Png"],
            ["SliceSource.cs"]
        ),
        new(
            "tga",
            "fuzz-worst.tga",
            TgaDecodeTarget.TargetFor,
            hook => TgaDecodeTarget.RunHook = hook,
            static () => new TgaCodec(),
            TgaDecodeTarget.Limits,
            TgaDecodeTarget.MaxFileBytes,
            new FuzzBudgets(16 * MiB, 8 * MiB, 64 * MiB, 128 * MiB),
            4_194_304,
            ["Tga"],
            []
        ),
        new(
            "pnm",
            "fuzz-worst.ppm",
            PnmDecodeTarget.TargetFor,
            hook => PnmDecodeTarget.RunHook = hook,
            static () => new PnmCodec(),
            PnmDecodeTarget.Limits,
            PnmDecodeTarget.MaxFileBytes,
            new FuzzBudgets(48 * MiB, 8 * MiB, 128 * MiB, 128 * MiB),
            4_194_304,
            ["Pnm"],
            []
        ),
        new(
            "qoi",
            "fuzz-worst.qoi",
            QoiDecodeTarget.TargetFor,
            hook => QoiDecodeTarget.RunHook = hook,
            static () => new QoiCodec(),
            QoiDecodeTarget.Limits,
            QoiDecodeTarget.MaxFileBytes,
            new FuzzBudgets(16 * MiB, 8 * MiB, 64 * MiB, 128 * MiB),
            4_194_304,
            ["Qoi"],
            []
        ),
    ];

    public static IEnumerable<TheoryDataRow<string>> Ids() => All.Select(simple => new TheoryDataRow<string>(simple.Id));

    private static Simple Of(string id) => All.First(simple => simple.Id == id);

    private static string Store(string id, string part) => VerificationAssets.Path(Path.Combine("fuzz", id, part));

    private static string[] SeedNames(string id) =>
        [
            .. Directory
                .EnumerateFiles(Store(id, "seeds"))
                .Select(Path.GetFileName)
                .OfType<string>()
                .Where(name => !name.StartsWith('.'))
                .Order(StringComparer.Ordinal),
        ];

    // The file as each of the target's run modes takes it: ico-decode reads a selector byte first, and its seeds run
    // behind the selectors tools/fuzz/run.py writes.
    private static IEnumerable<(string Label, byte[] Input)> Inputs(Simple simple, byte[] file)
    {
        if (simple.Format != "ico")
        {
            yield return ("", file);
            yield break;
        }
        foreach (byte selector in new byte[] { 3, 4, 5 })
            yield return ($", selector {selector}", [selector, .. file]);
    }

    private static byte[]? ReadAsset(string relative)
    {
        string path = VerificationAssets.Path(relative);
        if (!File.Exists(path))
            return null;
        byte[] file = File.ReadAllBytes(path);
        return file.AsSpan().StartsWith(LfsPointer) ? null : file;
    }

    // The hook is per thread and the oracle runs its own, so the calls are read from a run on this thread.
    private static (List<(string Kind, int Frame)> Calls, FuzzContext Context) RunHere(Simple simple, byte[] input)
    {
        var calls = new List<(string, int)>();
        var context = new FuzzContext(CancellationToken.None);
        simple.SetHook((kind, frame) => calls.Add((kind, frame)));
        try
        {
            simple.Target.Run(input, context);
        }
        finally
        {
            simple.SetHook(null);
        }
        return (calls, context);
    }

    private static FuzzVerdict Evaluate(FuzzTarget target, byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, input, deadline);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Registered_with_their_stores(string id)
    {
        Simple simple = Of(id);
        FuzzTarget target = Assert.Single(FuzzTargets.All, t => t.Id == id);
        Assert.Same(target, FuzzTargets.Find(id));
        Assert.Equal($"{id}.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Equal(Prefixes, target.InstrumentPrefixes);
        Assert.Equal(simple.Budgets, target.Budgets);
        Assert.Equal(1_048_576, simple.MaxFileBytes);

        foreach (string part in new[] { "corpus", "repros", "seeds" })
            Assert.True(Directory.Exists(Store(id, part)), $"{id}: no {part}/");
        Assert.True(File.Exists(Store(id, $"{id}.dict")), $"{id}: no dictionary");
        Assert.True(File.Exists(Store(id, "campaigns.jsonl")), $"{id}: no campaigns.jsonl");
        Assert.Contains(simple.WorstSeed, SeedNames(id));
        // The replay theory needs a committed input of every target: a starting corpus, then a campaign's.
        Assert.Contains(Directory.EnumerateFiles(Store(id, "corpus")), path => !Path.GetFileName(path).StartsWith('.'));

        RegisteredAsset asset = VerificationAssets.Locate().Register.ById($"fuzz.{id}");
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.Equal(AssetGate.Commit, asset.Gate);
        Assert.Equal($"fuzz/{id}/**", asset.PathGlob);

        foreach (string folder in simple.Folders)
            Assert.Contains($"src/Darkraise/Imaging/Codecs/{folder}", target.SourcePaths);
        foreach (string file in simple.Files.Concat(["CodecCheckpoints.cs", "DecodeWarning.cs", "DecodeLimits.cs"]))
            Assert.Contains($"src/Darkraise/Imaging/Codecs/{file}", target.SourcePaths);
        Assert.DoesNotContain("src/Darkraise/IO/Compression/LzwDecoder.cs", target.SourcePaths);

        DecodeLimits limits = simple.Limits();
        Assert.Equal(16_384, limits.MaxWidth);
        Assert.Equal(16_384, limits.MaxHeight);
        Assert.Equal(simple.MaxPixels, limits.MaxPixels);
        Assert.Equal(16, limits.MaxFrames);
        Assert.Equal(67_108_864, limits.MaxDecompressedBytes);
    }

    // A25: every undamaged case of the target's corpus that fits the input ceiling, and every stored seed, gets as far
    // as a decode. A TGA has no signature, so tga-decode gets there only by asking SniffWithHint.
    [Theory]
    [Trait("Category", "Conformance")]
    [MemberData(nameof(Ids))]
    public void Undamaged_seeds_reach_a_decode(string id)
    {
        Simple simple = Of(id);
        var files = new List<(string Name, byte[] Bytes)>();
        foreach (
            ConformanceCase row in SimpleCorpus
                .LoadManifest(simple.Format)
                .Cases.Where(row => row.Outcome == "decode" && row.Warnings is not { Count: > 0 })
        )
        {
            if (ReadAsset($"conformance/{simple.Format}/{row.Input}") is { } file && file.Length <= simple.MaxFileBytes)
                files.Add((row.Input, file));
        }
        int fromCorpus = files.Count;
        foreach (string name in SeedNames(id))
            files.Add(($"seeds/{name}", File.ReadAllBytes(Path.Combine(Store(id, "seeds"), name))));
        Assert.True(files.Count > fromCorpus, $"{id}: no stored seed");

        foreach ((string name, byte[] file) in files)
        {
            foreach ((string label, byte[] input) in Inputs(simple, file))
            {
                var (calls, context) = RunHere(simple, input);
                var call = Assert.Single(calls);
                if (simple.Format == "ico")
                {
                    using IByteSource source = ByteSource.FromMemory(file);
                    int frames = IconDirectory.Read(source, simple.Limits(), default).Entries.Count(entry => entry.Frame >= 0);
                    (string, int) expected = (input[0] % 3) switch
                    {
                        0 => ("frames", -1),
                        1 => ("frame", (input[0] / 3) % frames),
                        _ => ("region", (input[0] / 3) % frames),
                    };
                    Assert.True(expected == call, $"{name}{label}: {call}");
                }
                else
                {
                    Assert.True(call == ("decode", 0), $"{name}: {call}");
                }
                Assert.True(context.Sink is { BeginSeen: true, Violation: null }, $"{name}{label}: {context.Sink?.Violation}");
            }
        }
        if (fromCorpus == 0)
            Assert.Skip($"the conformance/{simple.Format} cases are not fetched from Git LFS");
    }

    public static IEnumerable<TheoryDataRow<string, string>> SeedsAndDamagedCases()
    {
        foreach (Simple simple in All)
        {
            foreach (string name in SeedNames(simple.Id))
                yield return new TheoryDataRow<string, string>(simple.Id, $"fuzz/{simple.Id}/seeds/{name}");
        }
        foreach (var row in SimpleFormatsCrossTests.DamagedCases())
        {
            string input = row.Data.Item2.Replace('\\', '/');
            yield return new TheoryDataRow<string, string>($"{row.Data.Item1}-decode", $"conformance/{row.Data.Item1}/{input}");
        }
    }

    // A16: every stored seed, every damaged or refused case of the five corpora and every excluded file the corpora
    // hold pass the oracle, failing, where they fail, only with one of the three typed exceptions.
    [Theory]
    [Trait("Category", "Conformance")]
    [MemberData(nameof(SeedsAndDamagedCases))]
    public void Seeds_and_damaged_cases_fail_only_as_expected(string id, string input)
    {
        Simple simple = Of(id);
        if (ReadAsset(input) is not { } file)
        {
            Assert.Skip($"LFS object not fetched: {input}");
            return;
        }
        foreach ((string label, byte[] bytes) in Inputs(simple, file))
        {
            FuzzVerdict verdict = Evaluate(simple.Target, bytes, FuzzOracle.TheoryDeadline);
            Assert.True(
                verdict.Kind == FuzzKind.Pass,
                $"{input}{label}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}"
            );
            Assert.True(
                verdict.ExceptionType is null || ExpectedFailures.Contains(verdict.ExceptionType),
                $"{input}{label}: {verdict.ExceptionType}: {verdict.Message}"
            );
        }
    }

    // A file whose Identify reports one structural warning, where the format has one: 4x4 pixels of three bytes cut
    // after 20 of their 48 bytes, and an icon whose second entry is cut inside its colour rows. A QOI has none.
    private static byte[] Damaged(string format) =>
        format switch
        {
            "bmp" => BmpFixture.Build(40, 4, 4, 24, 0, new byte[20]),
            "ico" => IcoFiles.Icon(IcoFiles.Bitmap(16, 16, 32), IcoFiles.Bitmap(32, 32, 32).CutTo(40 + (32 * 4 * 10))),
            "tga" => TgaFiles.Build(2, 4, 4, 24, new byte[20]),
            "pnm" => PnmFiles.File("P6\n4 4\n255\n", new byte[20]),
            "qoi" => QoiFiles.File(4, 4, 4, QoiFiles.Run(16)),
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
        };

    public static IEnumerable<TheoryDataRow<string, string>> Disagreements() =>
        All.SelectMany(simple =>
            new[] { "size", "format", "frame count", "warning" }.Select(fault => new TheoryDataRow<string, string>(
                simple.Id,
                fault
            ))
        );

    [Theory]
    [MemberData(nameof(Disagreements))]
    public void Disagreement_is_a_violation(string id, string fault)
    {
        Simple simple = Of(id);
        byte[] file = Damaged(simple.Format);
        using (IByteSource source = ByteSource.FromMemory(file))
        {
            int structural = simple.Codec().Identify(source, simple.Limits(), default).Warnings.Count;
            Assert.Equal(simple.Format == "qoi" ? 0 : 1, structural);
        }
        FuzzTarget liar = simple.TargetFor(() => new DisagreeingCodec(simple.Codec(), fault));

        foreach ((string label, byte[] input) in Inputs(simple, file))
        {
            FuzzVerdict verdict = Evaluate(liar, input, FuzzOracle.ReplayDeadline);
            Assert.True(verdict.Kind == FuzzKind.Crash, $"{fault}{label}: {verdict.Kind}: {verdict.Message}");
            Assert.Equal(typeof(InvalidOperationException).FullName, verdict.ExceptionType);
            string expected = fault switch
            {
                "size" => @"Decode reported \d+x\d+ where Identify reported ",
                "format" => "Decode reported format ",
                "frame count" => @"Decode reported \d+ frames where Identify reported ",
                _ => @"Decode reported the structural warnings \[",
            };
            Assert.Matches(expected, verdict.Message);

            FuzzVerdict honest = Evaluate(simple.Target, input, FuzzOracle.ReplayDeadline);
            Assert.True(honest.Kind == FuzzKind.Pass, $"{label}: {honest.Kind}: {honest.Message}");
            Assert.Null(honest.ExceptionType);
        }
    }

    [Fact]
    public void Ico_selector_chooses_all_frames_one_frame_or_a_region()
    {
        Simple ico = Of("ico-decode");
        // Best first: the 48-pixel entry is frame 0, the 32-pixel one frame 1 and the 16-pixel one frame 2.
        byte[] file = IcoFiles.Icon(IcoFiles.Bitmap(16, 16, 32), IcoFiles.Bitmap(32, 32, 32), IcoFiles.Bitmap(48, 48, 32));

        foreach (
            var (selector, expected) in new[]
            {
                (3, ("frames", -1)),
                (4, ("frame", 1)),
                (5, ("region", 1)),
                (0, ("frames", -1)),
                (7, ("frame", 2)),
                (2, ("region", 0)),
            }
        )
        {
            var (calls, context) = RunHere(ico, [(byte)selector, .. file]);
            Assert.Equal([expected], calls);
            Assert.Null(context.Sink?.Violation);
            Assert.True(context.Sink?.BeginSeen);

            FuzzVerdict verdict = Evaluate(ico.Target, [(byte)selector, .. file], FuzzOracle.ReplayDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{selector}: {verdict.Kind}: {verdict.Message}");
            Assert.Null(verdict.ExceptionType);
        }

        // The region is the middle of the frame, a quarter in from each side: (8, 8, 16, 16) of the 32-pixel frame.
        var (_, region) = RunHere(ico, [5, .. file]);
        ImageHeader header = Assert.IsType<ImageHeader>(region.Sink?.Header);
        Assert.Equal(new SizeI(32, 32), header.Size);
        Assert.Equal(new RectI(8, 8, 16, 16), header.Extent);
        Assert.Equal([16], region.Sink!.RowsSeen);

        // A cursor is decoded by CurCodec.
        byte[] cursor = IcoFiles.Cursor(IcoFiles.Bitmap(16, 16, 32).At(3, 4));
        Assert.Equal([("frames", -1)], RunHere(ico, [3, .. cursor]).Calls);

        Assert.Empty(RunHere(ico, []).Calls);
        Assert.Empty(RunHere(ico, [3]).Calls);
        Assert.Empty(RunHere(ico, [3, .. new byte[IcoDecodeTarget.MaxFileBytes + 1]]).Calls);
        Assert.Empty(RunHere(ico, [3, .. BmpFixture.Build(40, 4, 4, 24, 0, new byte[48])]).Calls);
    }

    [Fact]
    public void Oversized_and_unsniffed_inputs_return_before_the_codec()
    {
        foreach (Simple simple in All.Where(simple => simple.Format != "ico"))
        {
            byte[] other =
                simple.Format == "bmp"
                    ? QoiFiles.File(4, 4, 4, QoiFiles.Run(16))
                    : BmpFixture.Build(40, 4, 4, 24, 0, new byte[48]);
            Assert.Empty(RunHere(simple, []).Calls);
            Assert.Empty(RunHere(simple, new byte[simple.MaxFileBytes + 1]).Calls);
            Assert.Empty(RunHere(simple, other).Calls);
        }
    }

    // A25: the slowest input each target's limits admit, found by measurement (the target's remarks record it), under
    // every selector for ico-decode.
    [Theory]
    [Trait("Category", "Timing")]
    [MemberData(nameof(Ids))]
    public void Worst_seeds_run_under_two_seconds(string id)
    {
        Simple simple = Of(id);
        byte[] file = File.ReadAllBytes(Path.Combine(Store(id, "seeds"), simple.WorstSeed));
        Assert.True(file.Length <= simple.MaxFileBytes, $"{file.Length} bytes");
        foreach ((string label, byte[] input) in Inputs(simple, file))
        {
            Evaluate(simple.Target, input, FuzzOracle.TheoryDeadline);
            var watch = Stopwatch.StartNew();
            FuzzVerdict verdict = Evaluate(simple.Target, input, FuzzOracle.TheoryDeadline);
            watch.Stop();
            output.WriteLine(
                $"{simple.WorstSeed}{label}: {watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                    + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                    + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{label}: {verdict.Kind}: {verdict.Message}");
            // A seed refused early would meet the bound without measuring the decode.
            Assert.True(verdict.ExceptionType is null, $"{label}: {verdict.ExceptionType}: {verdict.Message}");
            // The bound is the Release campaign's; an unoptimised Debug build is several times slower.
            Assert.SkipWhen(
                typeof(BmpCodec).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
                "The two-second bound holds for a Release build; this is a Debug build."
            );
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{label}: {watch.Elapsed.TotalMilliseconds:F0} ms");
        }
    }

    // A PNG of zero pixels, interlaced 16-bit RGBA, with the most metadata the two targets that reach PngCodec admit:
    // a profile that inflates to one byte past 512 KiB, so the reader's doubling buffer reaches 1 MiB, and an XMP
    // packet that inflates to 520,000 bytes, the two together just under the targets' metadata limit.
    private static byte[] MetadataHeavyPng(int width, int height)
    {
        long raw = 0;
        foreach (
            var (x, y, dx, dy) in new[]
            {
                (0, 0, 8, 8),
                (4, 0, 8, 8),
                (0, 4, 4, 8),
                (2, 0, 4, 4),
                (0, 2, 2, 4),
                (1, 0, 2, 2),
                (0, 1, 1, 2),
            }
        )
        {
            int columns = (width - x + dx - 1) / dx;
            int rows = (height - y + dy - 1) / dy;
            if (columns > 0 && rows > 0)
                raw += rows * (1L + (columns * 8L));
        }
        return
        [
            .. PngFixture.Signature,
            .. PngFixture.Ihdr(width, height, 16, 6, interlaced: true),
            .. PngFixture.Chunk("iCCP", [.. "icc"u8, 0, 0, .. PngFixture.Zlib(new byte[524_289])]),
            .. PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, .. PngFixture.Zlib(new byte[520_000])]),
            .. PngFixture.Chunk("IDAT", PngFixture.Zlib(new byte[raw])),
            .. PngFixture.Iend(),
        ];
    }

    private static byte[] ProgressiveJpeg(int width, int height)
    {
        using PixelBuffer image = PixelBuffer.Wrap(new byte[width * height * 3], width, height, PixelFormat.Rgb8, width * 3);
        using var stream = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(image)], stream, new JpegEncoderOptions { Progressive = true }, default);
        return stream.ToArray();
    }

    private static byte[] MetadataPeak(string name) =>
        name switch
        {
            "sixteen PNG entries" => IcoFiles.Icon([
                .. Enumerable.Repeat(new IcoFiles.Image(MetadataHeavyPng(16_384, 16), 0, 16, 1, 32), 16),
            ]),
            "PNG payload" => BmpFixture.Build(40, 16_384, 256, 0, 5, MetadataHeavyPng(16_384, 256)),
            "progressive JPEG payload" => BmpFixture.Build(40, 2_048, 2_048, 0, 4, ProgressiveJpeg(2_048, 2_048)),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    public static IEnumerable<TheoryDataRow<string, string>> MetadataPeaks() =>
        [
            new("ico-decode", "sixteen PNG entries"),
            new("bmp-decode", "PNG payload"),
            new("bmp-decode", "progressive JPEG payload"),
        ];

    // The budgets of the two targets that reach PngCodec follow what their limits admit, not the seeds: each of its
    // chunk walks keeps up to MaxMetadataBytes of inflated metadata, whatever the pixel limit.
    [Theory]
    [MemberData(nameof(MetadataPeaks))]
    public void Metadata_peak_inputs_pass_within_budget(string id, string name)
    {
        Simple simple = Of(id);
        byte[] file = MetadataPeak(name);
        Assert.True(file.Length <= simple.MaxFileBytes, $"{name}: {file.Length} bytes");
        foreach ((string label, byte[] input) in Inputs(simple, file))
        {
            FuzzVerdict verdict = Evaluate(simple.Target, input, FuzzOracle.TheoryDeadline);
            output.WriteLine(
                $"{name}{label}: {file.Length} bytes; {verdict.ExceptionType ?? "no exception"}; "
                    + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                    + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{name}{label}: {verdict.Kind}: {verdict.Message}");
            // A file the limits refuse would meet every budget without measuring the decode.
            Assert.True(verdict.ExceptionType is null, $"{name}{label}: {verdict.ExceptionType}: {verdict.Message}");
            Assert.True(
                verdict.MaxRequestBytes <= simple.Budgets.MaxRequest,
                $"{name}{label}: request {verdict.MaxRequestBytes}"
            );
            Assert.True(
                verdict.IdentifyBytes <= simple.Budgets.IdentifyBudget,
                $"{name}{label}: identify {verdict.IdentifyBytes}"
            );
            Assert.True(verdict.BufferBytes <= simple.Budgets.BufferBudget, $"{name}{label}: buffers {verdict.BufferBytes}");
            Assert.True(verdict.HeapBytes <= simple.Budgets.HeapCeiling, $"{name}{label}: heap {verdict.HeapBytes}");
        }
    }

    [Fact]
    public void Targets_that_reach_the_png_codec_admit_one_mebibyte_of_metadata()
    {
        Assert.Equal(1_048_576, BmpDecodeTarget.Limits().MaxMetadataBytes);
        Assert.Equal(1_048_576, IcoDecodeTarget.Limits().MaxMetadataBytes);
    }

    // Reports what the wrapped codec reports, except for one fault: a decode with another width, format or frame
    // count, or with one structural warning fewer than Identify. A format whose Identify never warns gets the
    // difference from an Identify that reports one more.
    private sealed class DisagreeingCodec(IImageCodec inner, string fault) : IImageCodec
    {
        public ImageFormatInfo Format => inner.Format;
        public CodecCapabilities Capabilities => inner.Capabilities;
        public IReadOnlyList<PixelFormat> EncodeFormats => inner.EncodeFormats;
        public MetadataSupport MetadataSupport => inner.MetadataSupport;
        public int SniffLength => inner.SniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) => inner.Sniff(header);

        public bool SniffWithHint(ReadOnlySpan<byte> header, string extension) => inner.SniffWithHint(header, extension);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
        {
            ImageInfo info = inner.Identify(source, limits, cancellationToken);
            if (fault != "warning" || info.Warnings.Count > 0)
                return info;
            return info with
            {
                Warnings = [new DecodeWarning($"{inner.Format.Id}.truncated", "the file ends inside the pixel data at byte 0")],
            };
        }

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => Misreport(inner.Decode(source, request, sink, cancellationToken));

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        ) => Misreport(inner.DecodeFrames(source, request, sink, cancellationToken));

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        private ImageInfo Misreport(ImageInfo info) =>
            fault switch
            {
                "size" => info with { Width = info.Width + 1 },
                "format" => info with
                {
                    PixelFormat = info.PixelFormat == PixelFormat.Gray8 ? PixelFormat.Rgba8 : PixelFormat.Gray8,
                },
                "frame count" => info with { FrameCount = (info.FrameCount ?? 1) + 1 },
                _ => info with { Warnings = [.. info.Warnings.Skip(1)] },
            };
    }
}
