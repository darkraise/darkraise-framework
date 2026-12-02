using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class JpegDecodeTargetTests
{
    private const string FuzzingFolder = "tests/Darkraise.Imaging.Testing/Fuzzing";

    private static readonly FuzzBudgets Budgets = new(
        MaxRequest: 16_777_216,
        IdentifyBudget: 67_108_864,
        BufferBudget: 335_544_320,
        HeapCeiling: 805_306_368
    );

    private static FuzzTarget JpegDecode =>
        FuzzTargets.Find("jpeg-decode") ?? throw new InvalidOperationException("no jpeg-decode");

    [Fact]
    public void Registered_with_assets()
    {
        FuzzTarget target = JpegDecode;
        Assert.False(target.SelfTest);
        Assert.Equal(new[] { "Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO" }, target.InstrumentPrefixes);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Jpeg", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Dct", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/DecodeLimits.cs", target.SourcePaths);
        Assert.Contains($"{FuzzingFolder}/JpegDecodeTarget.cs", target.SourcePaths);
        Assert.Equal("conformance/jpeg/cases", JpegDecodeTarget.SeedDirectory);

        VerificationAssets assets = VerificationAssets.Locate();
        RegisteredAsset asset = assets.Register.ById("fuzz.jpeg-decode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/jpeg-decode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(VerificationAssets.Path("fuzz/jpeg-decode/campaigns.jsonl")));
        Assert.True(Directory.Exists(VerificationAssets.Path(JpegDecodeTarget.SeedDirectory)));
    }

    [Fact]
    public void Limits_and_budgets()
    {
        DecodeLimits limits = JpegDecodeTarget.Limits();
        Assert.Equal(16_384, limits.MaxWidth);
        Assert.Equal(16_384, limits.MaxHeight);
        Assert.Equal(4_194_304, limits.MaxPixels);
        Assert.Equal(67_108_864, limits.MaxDecompressedBytes);
        Assert.Equal(100, limits.MaxScans);
        Assert.Equal(16_777_216, limits.MaxMetadataBytes);

        FuzzTarget target = JpegDecode;
        Assert.Equal(Budgets, target.Budgets);
        // An assembled ICC or Photoshop block is at most the metadata limit.
        Assert.True(target.Budgets.MaxRequest >= limits.MaxMetadataBytes);
        // Kept metadata requested twice, plus the header window over the input.
        Assert.True(target.Budgets.IdentifyBudget >= (2 * limits.MaxMetadataBytes) + JpegDecodeTarget.MaxFileBytes);
        // Identify, then two decodes, each the input, its metadata twice and a coefficient store at the limit.
        long decode = JpegDecodeTarget.MaxFileBytes + (2 * limits.MaxMetadataBytes) + limits.MaxDecompressedBytes;
        Assert.True(target.Budgets.BufferBudget >= target.Budgets.IdentifyBudget + (2 * decode));
        // The requests, plus each decode's output at the limit, which reaches the sink unrequested.
        Assert.True(target.Budgets.HeapCeiling >= target.Budgets.BufferBudget + (2 * limits.MaxDecompressedBytes));
    }

    [Fact]
    public void Runs_identify_full_and_scaled()
    {
        byte[] seed = Seed(37, 21);
        var context = new FuzzContext(CancellationToken.None);

        JpegDecode.Run(seed, context);

        Assert.True(context.IdentifyDone);
        ContractSink full = context.Sink ?? throw new InvalidOperationException("no sink");
        Assert.Null(full.Violation);
        Assert.Equal(new RectI(0, 0, 37, 21), full.Header?.Extent);
        Assert.Equal(21, full.RowsSeen[0]);
        ContractSink scaled = JpegDecodeTarget.LastScaledSink ?? throw new InvalidOperationException("no scaled decode");
        Assert.Null(scaled.Violation);
        Assert.Equal(new RectI(0, 0, 5, 3), scaled.Header?.Extent);
        Assert.Equal(3, scaled.RowsSeen[0]);
    }

    [Fact]
    public void Random_and_mutated_inputs_end_in_typed_refusals_or_nothing()
    {
        var random = new Random(20261201);
        byte[] seed = Seed(64, 48);
        using var oracle = new FuzzOracle();
        var failures = new List<string>();
        for (int i = 0; i < 200; i++)
        {
            byte[] input;
            if (i % 2 == 0)
            {
                input = new byte[random.Next(0, 512)];
                random.NextBytes(input);
                if (input.Length >= 3 && i % 4 == 0)
                    (input[0], input[1], input[2]) = ((byte)0xFF, (byte)0xD8, (byte)0xFF);
            }
            else
            {
                input = [.. seed];
                for (int flips = random.Next(1, 8); flips > 0; flips--)
                    input[random.Next(3, input.Length)] = (byte)random.Next(256);
            }

            FuzzVerdict verdict = oracle.Evaluate(JpegDecode, input, FuzzOracle.TheoryDeadline);
            if (verdict.Kind != FuzzKind.Pass)
                failures.Add($"input {i}: {verdict.Kind} {verdict.Message}");
            else if (verdict.ExceptionType is { } type && !IsTypedRefusal(type))
                failures.Add($"input {i}: {type}");
        }
        Assert.Empty(failures);
    }

    [Fact]
    public void Replays_seeds()
    {
        string directory = VerificationAssets.Path(JpegDecodeTarget.SeedDirectory);
        string[] files = [.. Directory.EnumerateFiles(directory, "*.jpg").Order(StringComparer.Ordinal)];
        Assert.NotEmpty(files);
        Assert.SkipWhen(
            File.ReadAllBytes(files[0]).AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8),
            "the conformance/jpeg LFS objects are not fetched"
        );

        using var oracle = new FuzzOracle();
        var failures = new List<string>();
        FuzzBudgets budgets = JpegDecode.Budgets;
        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            FuzzVerdict verdict = oracle.Evaluate(JpegDecode, File.ReadAllBytes(file), FuzzOracle.TheoryDeadline);
            if (verdict.Kind != FuzzKind.Pass)
                failures.Add($"{name}: {verdict.Kind} {verdict.Message}");
            else if (verdict.ExceptionType is { } type && !IsTypedRefusal(type))
                failures.Add($"{name}: {type}");
            if (verdict.MaxRequestBytes > budgets.MaxRequest)
                failures.Add($"{name}: request {verdict.MaxRequestBytes}");
            if (verdict.IdentifyBytes > budgets.IdentifyBudget)
                failures.Add($"{name}: identify {verdict.IdentifyBytes}");
            if (verdict.BufferBytes > budgets.BufferBudget)
                failures.Add($"{name}: buffer {verdict.BufferBytes}");
            if (verdict.HeapBytes > budgets.HeapCeiling)
                failures.Add($"{name}: heap {verdict.HeapBytes}");
        }
        Assert.Empty(failures);
    }

    // A FileFormatException subclass other than CodecFaultException.
    private static bool IsTypedRefusal(string typeName)
    {
        Type? type = typeof(FileFormatException).Assembly.GetType(typeName);
        return type is not null && type.IsAssignableTo(typeof(FileFormatException)) && type != typeof(CodecFaultException);
    }

    private static byte[] Seed(int width, int height)
    {
        using var buffer = PixelBuffer.Allocate(width, height, PixelFormat.Rgb8);
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int i = 0; i < row.Length; i++)
                row[i] = (byte)((i * 7) + (y * 13));
        }
        using var output = new MemoryStream();
        new JpegCodec().Encode([new EncodeFrame(buffer)], output, new JpegEncoderOptions(), CancellationToken.None);
        return output.ToArray();
    }
}
