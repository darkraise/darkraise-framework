using System.IO.Compression;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class PngDecodeTargetTests(ITestOutputHelper output)
{
    private const long MiB = 1024 * 1024;
    private const int InputCeiling = 1_048_576;

    private static readonly string[] Prefixes = ["Darkraise.Imaging.Codecs", "Darkraise.Imaging.Pixels", "Darkraise.IO"];

    private static readonly string[] Ids =
    [
        "png-decode",
        "jpeg-decode",
        "tiff-ifd",
        "riff",
        "isobmff",
        "data-postgres-messages",
        "data-postgres-values",
        "data-postgres-scram",
        "data-postgres-connstring",
        "self-test-crash",
        "self-test-hang",
        "self-test-overcap",
        "self-test-contract",
        "self-test-abort",
    ];

    private static readonly (int X0, int Y0, int Dx, int Dy)[] OnePass = [(0, 0, 1, 1)];

    private static readonly (int X0, int Y0, int Dx, int Dy)[] Adam7 =
    [
        (0, 0, 8, 8),
        (4, 0, 8, 8),
        (0, 4, 4, 8),
        (2, 0, 4, 4),
        (0, 2, 2, 4),
        (1, 0, 2, 2),
        (0, 1, 1, 2),
    ];

    private static FuzzTarget PngDecode => FuzzTargets.Find("png-decode") ?? throw new InvalidOperationException("no png-decode");

    private static byte[] Rgba8(int width, int height) =>
        PngFixture.Encode(width, height, 8, 6, false, PngFixture.Samples(width, height, 8, 6));

    private static byte[] Input(byte selector, byte[] file) => [selector, .. file];

    private static (FuzzVerdict Verdict, ContractSink? Sink) Evaluate(byte[] input, TimeSpan deadline)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(PngDecode, input, deadline);
        return (verdict, oracle.LastSink);
    }

    [Fact]
    public void Repair_mode_reaches_the_row_loop()
    {
        byte[] file = Rgba8(4, 4);
        int idat = FrameOffset(file, "IDAT");
        int length = (file[idat] << 24) | (file[idat + 1] << 16) | (file[idat + 2] << 8) | file[idat + 3];
        file[idat + 8 + (length / 2)] ^= 0x5A;

        var (_, repaired) = Evaluate(Input(3, file), FuzzOracle.ReplayDeadline);
        Assert.NotNull(repaired);
        Assert.True(repaired.BeginSeen);

        var (verdict, refused) = Evaluate(Input(0, file), FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.NotNull(refused);
        Assert.False(refused.BeginSeen);
    }

    [Fact]
    public void Modes_reach_bgra_and_region()
    {
        byte[] rgba = Rgba8(4, 4);
        var (bgra, bgraSink) = Evaluate(Input(4, rgba), FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Pass, bgra.Kind);
        Assert.NotNull(bgraSink);
        Assert.Null(bgraSink.Violation);
        Assert.Equal(PixelFormat.Bgra8, bgraSink.ChosenFormat);
        Assert.Equal(PixelFormat.Bgra8, bgraSink.Header?.Format);
        Assert.Equal(PixelFormat.Rgba8, Evaluate(Input(3, rgba), FuzzOracle.ReplayDeadline).Sink?.ChosenFormat);

        byte[] tall = Rgba8(8, 1024);
        var (region, regionSink) = Evaluate(Input(5, tall), FuzzOracle.ReplayDeadline);
        Assert.Equal(FuzzKind.Pass, region.Kind);
        Assert.NotNull(regionSink?.Header);
        Assert.Equal(new RectI(0, 0, 8, 1024), regionSink.Header.Extent);
        Assert.Equal(512, regionSink.RowsSeen[0]);
        Assert.Equal(1024, Evaluate(Input(3, tall), FuzzOracle.ReplayDeadline).Sink?.RowsSeen[0]);

        var (_, tinySink) = Evaluate(Input(5, Rgba8(1, 1)), FuzzOracle.ReplayDeadline);
        Assert.NotNull(tinySink?.Header);
        Assert.Equal(new RectI(0, 0, 1, 1), tinySink.Header.Extent);
        Assert.Equal(1, tinySink.RowsSeen[0]);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("over the ceiling")]
    [InlineData("at the ceiling")]
    public void Input_ceiling_returns_before_the_codec(string row)
    {
        byte[] input = row switch
        {
            "empty" => [],
            "over the ceiling" => Input(3, Padded(InputCeiling + 1)),
            "at the ceiling" => Input(3, Padded(InputCeiling)),
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };

        var (verdict, sink) = Evaluate(input, FuzzOracle.ReplayDeadline);

        if (row == "at the ceiling")
        {
            Assert.NotNull(sink);
            Assert.True(sink.BeginSeen);
            return;
        }
        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.Null(sink);
        Assert.Equal(0L, verdict.MaxRequestBytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Peak_inputs_pass_within_budget(bool interlaced)
    {
        var (file, rawBytes, imageDataBytes) = PeakFile(interlaced);
        Assert.True(file.Length < InputCeiling, $"{file.Length} bytes of file");
        Assert.True(imageDataBytes >= rawBytes / 1032, $"{imageDataBytes} bytes of image data for {rawBytes} raw");

        var (verdict, sink) = Evaluate(Input(3, file), FuzzOracle.TheoryDeadline);
        output.WriteLine(
            $"interlaced {interlaced}: MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );

        Assert.Equal(FuzzKind.Pass, verdict.Kind);
        Assert.Null(verdict.ExceptionType);
        Assert.NotNull(sink);
        Assert.Equal(256, sink.RowsSeen[0]);
        FuzzBudgets budgets = PngDecode.Budgets;
        Assert.Equal(33_554_432L, verdict.MaxRequestBytes);
        Assert.True(verdict.IdentifyBytes <= budgets.IdentifyBudget, $"identify {verdict.IdentifyBytes}");
        Assert.True(verdict.BufferBytes <= budgets.BufferBudget, $"buffer {verdict.BufferBytes}");
        Assert.True(verdict.HeapBytes <= budgets.HeapCeiling, $"heap {verdict.HeapBytes}");
    }

    [Fact]
    public void Registry_lists_every_target()
    {
        Assert.Equal(Ids, FuzzTargets.All.Select(t => t.Id));
        Assert.Null(FuzzTargets.Find("png"));

        FuzzTarget png = PngDecode;
        Assert.Equal(new FuzzBudgets(33_554_432, 134_217_728, 335_544_320, 805_306_368), png.Budgets);
        Assert.Equal("png-decode.dict", png.Dictionary);
        Assert.False(png.SelfTest);
        Assert.Equal(Prefixes, png.InstrumentPrefixes);

        foreach (FuzzTarget selfTest in FuzzTargets.All.Where(t => t.Id.StartsWith("self-test-", StringComparison.Ordinal)))
        {
            Assert.Equal(new FuzzBudgets(MiB, MiB, MiB, 16 * MiB), selfTest.Budgets);
            Assert.True(selfTest.SelfTest, selfTest.Id);
            Assert.Null(selfTest.Dictionary);
            Assert.Equal(Prefixes, selfTest.InstrumentPrefixes);
        }
    }

    [Theory]
    [InlineData("self-test-crash", FuzzKind.Crash)]
    [InlineData("self-test-overcap", FuzzKind.Overcap)]
    [InlineData("self-test-contract", FuzzKind.Contract)]
    [InlineData("self-test-hang", FuzzKind.Hang)]
    public void Self_test_targets_give_their_kind(string id, FuzzKind kind)
    {
        FuzzTarget target = FuzzTargets.Find(id) ?? throw new InvalidOperationException(id);
        using var oracle = new FuzzOracle();
        Assert.Equal(FuzzKind.Pass, oracle.Evaluate(target, ReadOnlyMemory<byte>.Empty, FuzzOracle.ReplayDeadline).Kind);

        if (kind != FuzzKind.Hang)
        {
            Assert.Equal(kind, oracle.Evaluate(target, new byte[] { 1 }, FuzzOracle.ReplayDeadline).Kind);
            return;
        }

        TimeSpan deadline = TimeSpan.FromMilliseconds(200);
        try
        {
            Assert.Equal(FuzzKind.Hang, oracle.Evaluate(target, new byte[] { 1 }, deadline).Kind);
            SelfTestTargets.ReleaseForTests();
            Assert.Equal(FuzzKind.Hang, oracle.Evaluate(target, new byte[] { 1 }, deadline).Kind);
        }
        finally
        {
            SelfTestTargets.ReleaseForTests();
        }
    }

    private static int FrameOffset(byte[] file, string type)
    {
        int pos = 8;
        while (pos + 12 <= file.Length)
        {
            int length = (file[pos] << 24) | (file[pos + 1] << 16) | (file[pos + 2] << 8) | file[pos + 3];
            if (System.Text.Encoding.ASCII.GetString(file, pos + 4, 4) == type)
                return pos;
            pos += 12 + length;
        }
        throw new InvalidOperationException($"no {type} frame");
    }

    private static byte[] Padded(int length)
    {
        byte[] valid = Rgba8(4, 4);
        var file = new byte[length];
        valid.CopyTo(file, 0);
        return file;
    }

    // A 16,384 x 256 RGBA 16-bit file at the pixel cap: rows repeat a 4,096-byte pseudo-random pattern, so the image
    // data stays under the input ceiling yet above the codec's deflate-ratio floor, and iCCP and XMP each inflate to
    // half the 16 MiB metadata cap, which they share, so together they reach it.
    private static (byte[] File, long RawBytes, int ImageDataBytes) PeakFile(bool interlaced)
    {
        const int width = 16_384;
        const int height = 256;
        var pattern = new byte[4096];
        uint state = 0x9E3779B9;
        for (int i = 0; i < pattern.Length; i++)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            pattern[i] = (byte)state;
        }

        using var raw = new MemoryStream();
        foreach (var (x0, y0, dx, dy) in interlaced ? Adam7 : OnePass)
        {
            int passWidth = (width - x0 + dx - 1) / dx;
            int passHeight = (height - y0 + dy - 1) / dy;
            int rowBytes = passWidth * 8;
            for (int y = 0; y < passHeight; y++)
            {
                raw.WriteByte(0);
                for (int i = 0; i < rowBytes; i += pattern.Length)
                    raw.Write(pattern, 0, Math.Min(pattern.Length, rowBytes - i));
            }
        }

        byte[] imageData = Zlib(raw.ToArray());
        byte[] metadata = Zlib(new byte[8 * MiB]);
        byte[] file = PngFixture.File(
            PngFixture.Ihdr(width, height, 16, 6, interlaced),
            PngFixture.Chunk("iCCP", [.. "icc"u8, 0, 0, .. metadata]),
            PngFixture.Chunk("iTXt", [.. "XML:com.adobe.xmp"u8, 0, 1, 0, 0, 0, .. metadata]),
            PngFixture.Chunk("IDAT", imageData),
            PngFixture.Iend()
        );
        return (file, raw.Length, imageData.Length);
    }

    private static byte[] Zlib(byte[] raw)
    {
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.SmallestSize, leaveOpen: true))
            zlib.Write(raw);
        return compressed.ToArray();
    }
}
