using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.Tests.Imaging.Codecs.Raw;
using Darkraise.Tests.Imaging.Codecs.Raw.Compression;
using Darkraise.Tests.Imaging.Codecs.Raw.Dng;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The raw-dng target. A campaign starts from the conformance/raw-dng cases and from this store's seeds: small files that
// Seeds builds, each with much of the format in few bytes, and fuzz-worst.dng. Until the first campaign its corpus holds the
// cases of at most 8 KiB.
public sealed class RawDngTargetTests(ITestOutputHelper output)
{
    private const int CorpusCaseBytes = 8192;
    private const string Worst = "fuzz-worst.dng";

    private static FuzzTarget RawDng => FuzzTargets.Find("raw-dng") ?? throw new InvalidOperationException("no raw-dng");

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "raw-dng", .. parts]));

    private static FuzzVerdict Evaluate(byte[] input, TimeSpan? deadline = null)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(RawDng, input, deadline ?? FuzzOracle.TheoryDeadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = RawDng;
        Assert.Equal("raw-dng.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.Contains("src/Darkraise/Imaging/Formats/Raw", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/JpegXl", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Jpeg", target.SourcePaths);
        Assert.Equal(target.SourcePaths.Count, target.SourcePaths.Distinct().Count());

        DecodeLimits limits = RawDngTarget.Limits();
        Assert.Equal(
            (1_048_576L, 8_192, 8_192, 33_554_432L, 4_194_304L, 1_048_576L),
            (
                limits.MaxPixels,
                limits.MaxWidth,
                limits.MaxHeight,
                limits.MaxDecompressedBytes,
                limits.MaxInputBytes,
                limits.MaxMetadataBytes
            )
        );

        RegisteredAsset asset = VerificationAssets.Locate().Register.ById("fuzz.raw-dng");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/raw-dng/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(StorePath("raw-dng.dict")));
    }

    [Fact]
    public void Run_takes_every_step()
    {
        var steps = new List<string>();
        var context = new FuzzContext(CancellationToken.None);
        RawDngTarget.RunHook = steps.Add;
        try
        {
            RawDng.Run(Seeds()["preview.dng"](), context);
        }
        finally
        {
            RawDngTarget.RunHook = null;
        }

        Assert.Equal(["facts", "preview", "picture"], steps);
        Assert.Null(context.Sink?.Violation);
        Assert.Equal([20], context.Sink!.RowsSeen);
    }

    [Fact]
    public void Another_file_returns_at_once()
    {
        var context = new FuzzContext(CancellationToken.None);

        RawDng.Run(new TiffTestFile().Build(), context);

        Assert.Null(context.Sink);
        Assert.False(context.IdentifyDone);
    }

    public static TheoryData<string> Cases() => [.. RawCorpusCase.All.Select(sample => sample.Id)];

    // Each corpus case is decoded, or refused with an expected type; the larger ones pass the target's limits.
    [Theory]
    [MemberData(nameof(Cases))]
    public void Cases_fail_only_as_expected(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);

        FuzzVerdict verdict = Evaluate(File.ReadAllBytes(sample.FilePath));

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{id}: {verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        // A file cut off before its directory is not known for a DNG.
        Assert.True(
            sample.Refuse == (verdict.ExceptionType is not null) || id == "refuse-cut",
            $"{id}: {verdict.ExceptionType ?? "decoded"}: {verdict.Message}"
        );
    }

    [Fact]
    public void Corpus_is_the_small_conformance_cases()
    {
        string[] names = [.. Directory.EnumerateFiles(StorePath("corpus")).Select(Path.GetFileName).OfType<string>()];
        names = [.. names.Where(name => !name.StartsWith('.'))];
        if (File.ReadLines(StorePath("campaigns.jsonl")).Any(line => line.Trim().Length > 0))
        {
            Assert.NotEmpty(names);
            return;
        }

        RawCorpusCase[] small = [.. RawCorpusCase.All.Where(sample => new FileInfo(sample.FilePath).Length <= CorpusCaseBytes)];
        Assert.Equal(small.Select(sample => sample.Id).Order(StringComparer.Ordinal), names.Order(StringComparer.Ordinal));
        foreach (RawCorpusCase sample in small)
            Assert.Equal(File.ReadAllBytes(sample.FilePath), File.ReadAllBytes(StorePath("corpus", sample.Id)));
    }

    public static TheoryData<string> SeedNames() => [.. Seeds().Keys];

    [Fact]
    public void The_store_holds_the_seeds_and_no_other() =>
        Assert.Equal(
            Seeds().Keys.Order(StringComparer.Ordinal),
            Directory.EnumerateFiles(StorePath("seeds")).Select(Path.GetFileName).Order(StringComparer.Ordinal)
        );

    // Decoded, so that a mutation starts from inside the decoder.
    [Theory]
    [MemberData(nameof(SeedNames))]
    public void A_seed_is_built_by_its_builder_and_decoded(string name)
    {
        byte[] seed = Seeds()[name]();
        Assert.Equal(seed, File.ReadAllBytes(StorePath("seeds", name)));

        FuzzVerdict verdict = Evaluate(seed);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}\n{verdict.StackTrace}");
        Assert.True(verdict.ExceptionType is null, $"{verdict.ExceptionType}: {verdict.Message}");
        output.WriteLine(
            $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}; {verdict.Elapsed.TotalMilliseconds:F0} ms"
        );
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Fact]
    [Trait("Category", "Timing")]
    public void Worst_seed_runs_within_the_bound()
    {
        byte[] seed = File.ReadAllBytes(StorePath("seeds", Worst));
        Evaluate(seed);
        FuzzVerdict verdict = Evaluate(seed);
        Assert.SkipWhen(
            typeof(RawDecoder).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(verdict.Elapsed < TimeSpan.FromSeconds(4), $"{verdict.Elapsed.TotalMilliseconds:F0} ms");
    }

    internal static IReadOnlyDictionary<string, Func<byte[]>> Seeds() =>
        new Dictionary<string, Func<byte[]>>(StringComparer.Ordinal)
        {
            ["levels.dng"] = Levels,
            ["opcodes.dng"] = Opcodes,
            ["preview.dng"] = Preview,
            ["tiles.dng"] = Tiles,
            ["x-trans.dng"] = XTrans,
            ["deflate-float.dng"] = DeflateFloat,
            [Worst] = WorstFile,
        };

    // A table, black by a pattern, by column and by row, white, an active area and a crop, two rational matrices.
    private static byte[] Levels() =>
        DngTestFile.Build(raw =>
            Mosaic(raw)
                .Set(50712, 3, [.. Enumerable.Range(0, 256).Select(value => (ulong)value * 16)])
                .Set(50713, 3, 2, 2)
                .Set(50714, 3, 64, 65, 66, 67)
                .Rationals(50715, [.. Enumerable.Range(0, 20).Select(value => value * 100)])
                .Rationals(50716, [.. Enumerable.Range(0, 18).Select(value => value * -100)])
                .Set(50717, 4, 4000)
                .Set(50829, 4, 1, 2, 19, 22)
                .Set(50719, 4, 2, 2)
                .Set(50720, 4, 16, 14)
                .Rationals(50722, DngTestFile.MatrixA)
                .Set(50778, 3, 17)
                .Set(50779, 3, 21)
                .Rationals(50728, 5000, 10_000, 7000)
                .Set(278, 4, 7)
                .Segments([Ramp(24 * 7), Ramp(24 * 7), Ramp(24 * 6)])
        );

    // Every opcode the format names, each in the list that is made for it.
    private static byte[] Opcodes() =>
        DngTestFile.Build(raw =>
            Mosaic(raw)
                .Opcodes(51008, (4, [0, 0]), (5, [0, 1, 1, 3, 4, 8, 8, 9, 9]))
                .Opcodes(
                    51009,
                    (6, [0, 0, 20, 24]),
                    (7, [0, 0, 20, 24, 0, 1, 1, 1, 2, 0x0010_0020]),
                    (8, [0, 0, 20, 24, 0, 1, 1, 1, 1, .. Double(0.01), .. Double(0.9)]),
                    (9, GainMap(20, 24)),
                    (12, [0, 0, 20, 24, 0, 1, 10, 1, 2, .. Singles(1, 1.1f)]),
                    (13, [0, 0, 20, 24, 0, 1, 1, 12, 2, .. Singles(0.9f, 1)])
                )
                .Opcodes(
                    51022,
                    (1, [1, .. Doubles(0.99, 0.02, -0.01, 0.005, 0.001, -0.002, 0.5, 0.5)]),
                    (2, [1, .. Doubles(1, -0.02, 0.01, 0, 0.5, 0.5)]),
                    (3, Doubles(0.3, 0.1, 0.05, 0, 0, 0.5, 0.5)),
                    (10, [0, 0, 20, 24, 0, 3, 10, 1, 2, .. Singles(0, 0.1f)]),
                    (11, [0, 0, 20, 24, 0, 3, 1, 12, 2, .. Singles(0.1f, 0)])
                )
        );

    // The raw picture in a SubIFD, a preview of rows before it.
    private static byte[] Preview() => DngTestFile.BuildWithPreview((_, first) => first.Set(274, 3, 6), raw => Mosaic(raw));

    // Lossless JPEG of two components, half as wide as its tiles, with restarts.
    private static byte[] Tiles()
    {
        var stream = new LosslessJpegStream
        {
            Width = 8,
            Height = 16,
            Components = 2,
            Precision = 12,
            Interval = 8 * 4,
        };
        for (int i = 0; i < 8 * 16; i++)
        {
            if (i > 0 && i % (8 * 4) == 0)
                stream.Marker((byte)(0xD0 + (i / (8 * 4) - 1) % 8));
            stream.Units(1, 2, i % 7 - 3, i % 5 - 2);
        }

        byte[] tile = stream.ToArray();
        return DngTestFile.Build(raw =>
            Mosaic(raw)
                .Set(259, 3, 7)
                .Remove(278)
                .Set(322, 4, 16)
                .Set(323, 4, 16)
                .Set(50717, 4, 4095)
                .Segments([tile, tile, tile, tile], tiles: true)
        );
    }

    private static byte[] XTrans() =>
        DngTestFile.Build(raw =>
            WithXTransPattern(Mosaic(raw).Set(256, 4, 24).Set(257, 4, 24).Set(278, 4, 24)).Strip(Ramp(24 * 24))
        );

    // Three channels of 16-bit floats behind the horizontal predictor.
    private static byte[] DeflateFloat()
    {
        byte[] samples = Ramp(24 * 20 * 3);
        return DngTestFile.Build(raw =>
            Mosaic(raw)
                .Set(259, 3, 8)
                .Set(262, 3, 34892)
                .Set(277, 3, 3)
                .Set(258, 3, 16, 16, 16)
                .Set(339, 3, 3, 3, 3)
                .Set(317, 3, 3)
                .Remove(33421)
                .Remove(33422)
                .Strip(Deflate(samples))
        );
    }

    // The most pixels a run admits, as an X-Trans mosaic of zeros, with as many corrections as the lists may hold: fifteen
    // that replace every sample, sixteen gain maps, and of three channels three warps, whose copies count against what may be
    // held, and two vignettes.
    private static byte[] WorstFile() =>
        DngTestFile.Build(raw =>
            WithXTransPattern(raw.Set(256, 4, 1024).Set(257, 4, 1024).Set(278, 4, 1024).Set(259, 3, 7))
                .Strip(Flat(1024))
                .Opcodes(51008, [.. Enumerable.Repeat((4, (uint[])[0, 0]), 15)])
                .Opcodes(51009, [.. Enumerable.Repeat((9, GainMap(1024, 1024)), 16)])
                .Opcodes(
                    51022,
                    [
                        .. Enumerable.Repeat((1, (uint[])[1, .. Doubles(0.99, 0.02, -0.01, 0.005, 0.001, -0.002, 0.5, 0.5)]), 3),
                        .. Enumerable.Repeat((3, Doubles(0.3, 0.1, 0.05, 0.01, 0.01, 0.5, 0.5)), 2),
                    ]
                )
        );

    private static TiffTestDirectory Mosaic(TiffTestDirectory raw) =>
        raw.Set(256, 4, 24).Set(257, 4, 20).Set(278, 4, 20).Strip(Ramp(24 * 20));

    private static TiffTestDirectory WithXTransPattern(TiffTestDirectory raw) =>
        raw.Set(33421, 3, 6, 6)
            .Remove(33422)
            .Bytes(
                33422,
                1,
                [1, 1, 0, 1, 1, 2, 1, 1, 2, 1, 1, 0, 2, 0, 1, 0, 2, 1, 1, 1, 2, 1, 1, 0, 1, 1, 0, 1, 1, 2, 0, 2, 1, 2, 0, 1]
            );

    private static byte[] Ramp(int samples)
    {
        byte[] bytes = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), (ushort)(i * 37 % 4096));
        return bytes;
    }

    private static uint[] GainMap(uint bottom, uint right) =>
        [0, 0, bottom, right, 0, 1, 1, 1, 2, 2, .. Doubles(1, 1, 0, 0), 1, .. Singles(1, 1.1f, 0.9f, 1.2f)];

    private static uint[] Doubles(params double[] values) => [.. values.SelectMany(Double)];

    private static uint[] Double(double value)
    {
        ulong bits = BitConverter.DoubleToUInt64Bits(value);
        return [(uint)(bits >> 32), (uint)bits];
    }

    private static uint[] Singles(params float[] values) => [.. values.Select(BitConverter.SingleToUInt32Bits)];

    // One stored block: what a compressor writes may change with the runtime.
    private static byte[] Deflate(byte[] data)
    {
        byte[] file = new byte[2 + 5 + data.Length + 4];
        new byte[] { 0x78, 0x01, 0x01 }.CopyTo(file, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(3), (ushort)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(5), (ushort)~data.Length);
        data.CopyTo(file, 7);
        (uint low, uint high) = (1, 0);
        foreach (byte value in data)
        {
            low = (low + value) % 65521;
            high = (high + low) % 65521;
        }

        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(7 + data.Length), high << 16 | low);
        return file;
    }

    // Differences of 0, each one bit.
    private static byte[] Flat(int side)
    {
        var stream = new LosslessJpegStream
        {
            Width = side,
            Height = side,
            Precision = 16,
            HuffmanTables = LosslessJpegStream.Table(0, [1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], [0]),
        };
        for (int i = 0; i < side * side / 16; i++)
            stream.Put(0, 16);
        return stream.ToArray();
    }
}
