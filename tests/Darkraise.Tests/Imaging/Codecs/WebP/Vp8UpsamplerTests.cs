using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class Vp8UpsamplerTests
{
    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    private static WebPFrameRecord Frame(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return WebPChunkWalker.Walk(source, DecodeLimits.Default, CancellationToken.None).Frames[0];
    }

    // A still's VP8 data as libwebp's WebPDecode hands it over (from the payload to the end of the input), its sides and
    // its cut flag.
    private static (byte[] Data, int Width, int Height, bool CutOff) Bitstream(string id)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        WebPFrameRecord frame = Frame(file);
        Assert.False(frame.Lossless, $"{id} holds no VP8 bitstream");
        return (file[(int)frame.ImageOffset..], frame.Width, frame.Height, frame.CutOff);
    }

    private static byte[] Decode(byte[] data, int width, int height, bool cutOff, out int rows)
    {
        long charged = 0;
        var decoder = new Vp8Decoder(data, cutOff, DecodeLimits.Default, ref charged);
        byte[] rgba = new byte[4 * width * height];
        decoder.DecodeRgba(rgba, 4 * width, CancellationToken.None);
        rows = decoder.RowsAvailable;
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

    private static bool IsPlainLossyStill(string input)
    {
        WebPFrameRecord frame = Frame(File.ReadAllBytes(Corpus(input)));
        return !frame.Lossless && frame.AlphaSize == 0 && frame.AnmfOffset < 0;
    }

    public static TheoryData<string> LossyCases()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
            if (
                (row.Id.StartsWith("lossy-", StringComparison.Ordinal) || row.Id.StartsWith("size-", StringComparison.Ordinal))
                && IsPlainLossyStill(row.Input)
            )
                data.Add(row.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(LossyCases))]
    public void Every_lossy_case_decodes(string id)
    {
        (byte[] data, int width, int height, _) = Bitstream(id);

        byte[] rgba = Decode(data, width, height, cutOff: false, out int rows);

        Assert.Equal(height, rows);
        AssertImage(id, Reference(id), rgba, width);
    }

    public static TheoryData<string> OddSizeCases()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
            if (row.Id.StartsWith("size-", StringComparison.Ordinal) && IsPlainLossyStill(row.Input))
                data.Add(row.Id);
        return data;
    }

    // size-<w>x<h>, sides 1 to 17: the last column and the last row, where the upsampler mirrors or replicates chroma.
    [Theory]
    [MemberData(nameof(OddSizeCases))]
    public void Odd_sizes(string id)
    {
        (byte[] data, int width, int height, _) = Bitstream(id);
        byte[] expected = Reference(id);

        byte[] rgba = Decode(data, width, height, cutOff: false, out _);

        for (int y = 0; y < height; y++)
            Assert.Equal(
                expected.AsSpan(4 * (y * width + width - 1), 4).ToArray(),
                rgba.AsSpan(4 * (y * width + width - 1), 4).ToArray()
            );
        Assert.Equal(expected.AsSpan(4 * (height - 1) * width).ToArray(), rgba.AsSpan(4 * (height - 1) * width).ToArray());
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

    // Row (l)'s VP8 cuts take last_y from the record; warn-truncated-lossy's 23 is what
    // `webp_reference <case> <prefix> --incremental` (WebPIDecGetRGB) prints for it.
    public static TheoryData<string, int> CutCases()
    {
        var data = new TheoryData<string, int> { { "warn-truncated-lossy", 23 } };
        foreach (JsonProperty probe in RecordRow("l").GetProperty("lastY").EnumerateObject())
            if (probe.Name.Contains("-vp8-", StringComparison.Ordinal))
                data.Add(probe.Name, probe.Value.GetInt32());
        return data;
    }

    [Theory]
    [MemberData(nameof(CutCases))]
    public void Cut_lossy_still_rows(string id, int lastY)
    {
        (byte[] data, int width, int height, bool cut) = Bitstream(id);
        bool alph = Frame(File.ReadAllBytes(Corpus($"cases/{id}.webp"))).AlphaSize > 0;

        byte[] rgba = Decode(data, width, height, cutOff: cut, out int rows);

        Assert.Equal(lastY, rows);
        // The reference holds the rows below last_y and zeros past them. Row (l)'s probes carry ALPH, whose alpha
        // ALPH decoding gives (Task 13): their colour channels are compared.
        byte[] expected = Reference(id);
        if (alph)
            for (int i = 3; i < expected.Length; i += 4)
                rgba[i] = expected[i];
        AssertImage(id, expected, rgba, width);
        if (lastY < height)
        {
            Assert.True(cut);
            Assert.Throws<MalformedFileException>(() => Decode(data, width, height, cutOff: false, out _));
        }
    }

    // The YUV planes DecodeRgba sizes are charged against the limit before they are allocated.
    [Fact]
    public void Yuv_planes_are_charged()
    {
        (byte[] data, int width, int height, _) = Bitstream("lossy-q50-m4");
        Vp8FrameHeader header = Vp8Decoder.ReadHeader(data);
        long working = Vp8Decoder.WorkingBytes(header.MacroblockWidth, header.FilterType);
        long planes = (long)width * height + 2L * ((width + 1) / 2) * ((height + 1) / 2);

        long charged = 0;
        var exact = new Vp8Decoder(
            data,
            false,
            DecodeLimits.Default with
            {
                MaxDecompressedBytes = working + planes,
            },
            ref charged
        );
        Assert.Equal(planes, exact.YuvPlaneBytes);
        exact.DecodeRgba(new byte[4 * width * height], 4 * width, CancellationToken.None);

        charged = 0;
        var over = new Vp8Decoder(
            data,
            false,
            DecodeLimits.Default with
            {
                MaxDecompressedBytes = working + planes - 1,
            },
            ref charged
        );
        Assert.Throws<ImageLimitExceededException>(() =>
            over.DecodeRgba(new byte[4 * width * height], 4 * width, CancellationToken.None)
        );
        Assert.Equal(0, over.RowsParsed);
    }
}
