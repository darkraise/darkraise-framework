using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class WebPAlphaDecoderTests
{
    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    private static WebPFrameRecord Frame(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return WebPChunkWalker.Walk(source, DecodeLimits.Default, CancellationToken.None).Frames[0];
    }

    private static byte[] Plane(byte[] alph, int width, int height, bool cutOff, out int rows, CancellationToken ct = default)
    {
        byte[] plane = new byte[width * height];
        long charged = 0;
        WebPAlphaDecoder.Decode(alph, width, height, plane, cutOff, DecodeLimits.Default, ref charged, ct, out rows);
        return plane;
    }

    // A lossy still as the decode will assemble it: VP8 colour (the bytes from its payload to the end of the input, as
    // WebPDecode hands them over), then the ALPH plane merged into the rows the colour emitted.
    private static byte[] DecodeLossyStill(byte[] file, WebPFrameRecord frame, out int rows)
    {
        long charged = 0;
        var vp8 = new Vp8Decoder(file.AsMemory((int)frame.ImageOffset), frame.CutOff, DecodeLimits.Default, ref charged);
        byte[] rgba = new byte[4 * frame.Width * frame.Height];
        vp8.DecodeRgba(rgba, 4 * frame.Width, CancellationToken.None);
        rows = vp8.RowsAvailable;

        byte[] plane = new byte[frame.Width * frame.Height];
        WebPAlphaDecoder.Decode(
            file.AsSpan((int)frame.AlphaOffset, frame.AlphaSize),
            frame.Width,
            frame.Height,
            plane,
            frame.CutOff,
            DecodeLimits.Default,
            ref charged,
            CancellationToken.None,
            out int alphaRows
        );
        Assert.Equal(frame.Height, alphaRows);
        WebPAlphaDecoder.Merge(plane, frame.Width, rows, rgba, 4 * frame.Width);
        return rgba;
    }

    private static byte[] Reference(string id)
    {
        PixelBuffer reference = PamFile.Read(Corpus($"references/{id}-0.pam"));
        byte[] rgba = new byte[4 * reference.Width * reference.Height];
        for (int y = 0; y < reference.Height; y++)
        for (int x = 0; x < reference.Width; x++)
        for (int c = 0; c < 4; c++)
            rgba[4 * (y * reference.Width + x) + c] = (byte)(reference.SampleAt(x, y, c) >> 8);
        return rgba;
    }

    private static void AssertImage(string id, byte[] expected, byte[] actual, int width)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            if (expected[i] != actual[i])
                Assert.Fail(
                    $"{id}: pixel ({i / 4 % width}, {i / 4 / width}) channel {i % 4} is {actual[i]}, libwebp {expected[i]}"
                );
    }

    private static JsonElement RecordRow(string row)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "tools", "conformance", "webp_ruling17.json")))
            dir = Path.GetDirectoryName(dir);
        string path = Path.Combine(
            dir ?? throw new DirectoryNotFoundException("no tools/conformance above the tests"),
            "tools",
            "conformance",
            "webp_ruling17.json"
        );
        using JsonDocument record = JsonDocument.Parse(File.ReadAllText(path));
        return record.RootElement.GetProperty(row).Clone();
    }

    // The same 4x3 deltas through each filter. Horizontal starts each row from the byte above its first byte (0 on row
    // 0); vertical and gradient filter row 0 horizontally. Gradient row 2 clips its prediction twice: 111 + 231 - 11 =
    // 331 to 255 at x = 1, and 26 + 37 - 228 = -165 to 0 at x = 3.
    public static TheoryData<int, byte[]> Filters() =>
        new()
        {
            { 0, [10, 20, 250, 5, 1, 200, 3, 60, 100, 0, 30, 255] },
            { 1, [10, 30, 24, 29, 11, 211, 214, 18, 111, 111, 141, 140] },
            { 2, [10, 30, 24, 29, 11, 230, 27, 89, 111, 230, 57, 88] },
            { 3, [10, 30, 24, 29, 11, 231, 228, 37, 111, 255, 26, 255] },
        };

    [Theory]
    [MemberData(nameof(Filters))]
    public void Each_filter_hand_computed(int filter, byte[] expected)
    {
        byte[] alph = [(byte)(filter << 2), 10, 20, 250, 5, 1, 200, 3, 60, 100, 0, 30, 255];

        byte[] plane = Plane(alph, 4, 3, cutOff: false, out int rows);

        Assert.Equal(3, rows);
        Assert.Equal(expected, plane);
    }

    public static TheoryData<string> AlphaCases()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
            if (row.Id.StartsWith("alpha-", StringComparison.Ordinal))
                data.Add(row.Id);
        return data;
    }

    // alpha-c<0|1>-f<none|h|v|grad> and alpha-levels: methods 0 and 1, each filter, and pre-processing 1.
    [Theory]
    [MemberData(nameof(AlphaCases))]
    public void Every_alpha_case_decodes(string id)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        WebPFrameRecord frame = Frame(file);
        Assert.True(frame.AlphaSize > 0 && !frame.Lossless, $"{id} holds no ALPH beside VP8");

        byte[] rgba = DecodeLossyStill(file, frame, out int rows);

        Assert.Equal(frame.Height, rows);
        AssertImage(id, Reference(id), rgba, frame.Width);
    }

    // Row (l)'s VP8 cuts carry a complete ALPH chunk: the alpha of the rows the cut colour emitted, zeros past them.
    public static TheoryData<string, int> CutCases()
    {
        var data = new TheoryData<string, int>();
        foreach (JsonProperty probe in RecordRow("l").GetProperty("lastY").EnumerateObject())
            if (probe.Name.Contains("-vp8-", StringComparison.Ordinal))
                data.Add(probe.Name, probe.Value.GetInt32());
        return data;
    }

    [Theory]
    [MemberData(nameof(CutCases))]
    public void Cut_lossy_still_alpha(string id, int lastY)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        WebPFrameRecord frame = Frame(file);
        Assert.True(frame.AlphaSize > 0, $"{id} holds no ALPH");

        byte[] rgba = DecodeLossyStill(file, frame, out int rows);

        Assert.Equal(lastY, rows);
        AssertImage(id, Reference(id), rgba, frame.Width);
    }

    public static TheoryData<string, bool> RowGProbes()
    {
        JsonElement row = RecordRow("g");
        JsonElement outcomes = row.GetProperty("outcomes");
        var data = new TheoryData<string, bool>();
        foreach (JsonElement probe in row.GetProperty("probes").EnumerateArray())
        {
            string id = probe.GetString()!;
            data.Add(id, outcomes.GetProperty(id).GetProperty("exit").GetInt32() == 0);
        }
        return data;
    }

    // Row (g): ALPH beside VP8L is ignored and the VP8L alpha decodes; method 2 or 3, pre-processing 3 or reserved bits 3
    // fail ALPHInit, and libwebp refuses the file.
    [Theory]
    [MemberData(nameof(RowGProbes))]
    public void Row_g_record(string id, bool decodes)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        WebPFrameRecord frame = Frame(file);

        if (decodes)
        {
            Assert.True(frame.Lossless);
            Assert.Equal(-1, frame.AlphaOffset);
            Assert.Equal(0, frame.AlphaSize);
            uint[] argb = new uint[frame.Width * frame.Height];
            long charged = 0;
            Vp8LDecoder.Decode(
                file.AsSpan((int)frame.ImageOffset, frame.ImageSize),
                frame.Width,
                frame.Height,
                argb,
                Vp8LDecodeMode.Image,
                false,
                DecodeLimits.Default,
                ref charged,
                CancellationToken.None,
                out _
            );
            byte[] rgba = new byte[4 * argb.Length];
            for (int i = 0; i < argb.Length; i++)
            {
                rgba[4 * i] = (byte)(argb[i] >> 16);
                rgba[4 * i + 1] = (byte)(argb[i] >> 8);
                rgba[4 * i + 2] = (byte)argb[i];
                rgba[4 * i + 3] = (byte)(argb[i] >> 24);
            }
            AssertImage(id, Reference(id), rgba, frame.Width);
            return;
        }

        Assert.False(frame.Lossless);
        byte[] alph = file.AsSpan((int)frame.AlphaOffset, frame.AlphaSize).ToArray();
        Assert.Throws<MalformedFileException>(() => Plane(alph, frame.Width, frame.Height, cutOff: false, out _));
        Assert.Equal(new byte[frame.Width * frame.Height], Plane(alph, frame.Width, frame.Height, cutOff: true, out int rows));
        Assert.Equal(0, rows);
    }

    // A 600-row plane is checked after rows 256 and 512, and a cancelled token stops it at the first check.
    [Fact]
    public void Unfilter_cancellation()
    {
        byte[] alph = new byte[1 + 2 * 600];
        alph[0] = 1 << 2;
        var checks = new List<long>();
        WebPCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == WebPCheckpoint.AlphaRows)
                checks.Add(value);
        };
        try
        {
            Plane(alph, 2, 600, cutOff: false, out _);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }

        Assert.Equal([256, 512], checks);
        Assert.Throws<OperationCanceledException>(() => Plane(alph, 2, 600, false, out _, new CancellationToken(canceled: true)));
    }

    // Method 0 needs width x height bytes after the header; method 1's ARGB buffer is charged before it is allocated; each
    // call counts one ALPH decoder.
    [Fact]
    public void Short_data_and_charge()
    {
        Assert.Throws<MalformedFileException>(() => Plane([0], 1, 1, cutOff: false, out _));
        Assert.Throws<MalformedFileException>(() => Plane([0, 1, 2, 3], 2, 2, cutOff: false, out _));
        Assert.Equal(new byte[4], Plane([0, 1, 2, 3], 2, 2, cutOff: true, out int rows));
        Assert.Equal(0, rows);

        byte[] file = File.ReadAllBytes(Corpus("cases/alpha-c1-fnone.webp"));
        WebPFrameRecord frame = Frame(file);
        byte[] alph = file.AsSpan((int)frame.AlphaOffset, frame.AlphaSize).ToArray();
        long argbBytes = 4L * frame.Width * frame.Height;
        long charged = 0;
        Assert.Throws<ImageLimitExceededException>(() =>
            WebPAlphaDecoder.Decode(
                alph,
                frame.Width,
                frame.Height,
                new byte[frame.Width * frame.Height],
                false,
                DecodeLimits.Default with
                {
                    MaxDecompressedBytes = argbBytes - 1,
                },
                ref charged,
                CancellationToken.None,
                out _
            )
        );
        Assert.Equal(0, charged);

        int before = WebPCodec.BitstreamDecodersCreated;
        Plane([0, 9], 1, 1, cutOff: false, out _);
        Assert.Equal(before + 1, WebPCodec.BitstreamDecodersCreated);
    }
}
