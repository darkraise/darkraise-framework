using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class Vp8LTransformTests
{
    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    private static WebPFrameRecord Frame(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return WebPChunkWalker.Walk(source, DecodeLimits.Default, CancellationToken.None).Frames[0];
    }

    // The VP8L payload of a corpus case's first frame (as much of it as the input holds), its sides and its cut flag.
    private static (byte[] Payload, int Width, int Height, bool CutOff) Bitstream(string id)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        WebPFrameRecord frame = Frame(file);
        Assert.True(frame.Lossless, $"{id} holds no VP8L bitstream");
        return (file.AsSpan((int)frame.ImageOffset, frame.ImageSize).ToArray(), frame.Width, frame.Height, frame.CutOff);
    }

    private static uint[] ReferenceArgb(string id)
    {
        PixelBuffer reference = PamFile.Read(Corpus($"references/{id}-0.pam"));
        var argb = new uint[reference.Width * reference.Height];
        for (int y = 0; y < reference.Height; y++)
        for (int x = 0; x < reference.Width; x++)
            argb[y * reference.Width + x] =
                ((uint)(reference.SampleAt(x, y, 3) >> 8) << 24)
                | ((uint)(reference.SampleAt(x, y, 0) >> 8) << 16)
                | ((uint)(reference.SampleAt(x, y, 1) >> 8) << 8)
                | (uint)(reference.SampleAt(x, y, 2) >> 8);
        return argb;
    }

    private static uint[] Decode(
        byte[] data,
        int width,
        int height,
        out int rows,
        bool cutOff = false,
        CancellationToken token = default
    )
    {
        var argb = new uint[width * height];
        long charged = 0;
        Vp8LDecoder.Decode(
            data,
            width,
            height,
            argb,
            Vp8LDecodeMode.Image,
            cutOff,
            DecodeLimits.Default,
            ref charged,
            token,
            out rows
        );
        return argb;
    }

    private static uint[] Decode(byte[] data, int width, int height)
    {
        uint[] argb = Decode(data, width, height, out int rows);
        Assert.Equal(height, rows);
        return argb;
    }

    private static void AssertImage(string id, uint[] expected, uint[] actual, int width)
    {
        for (int i = 0; i < expected.Length; i++)
            Assert.True(
                expected[i] == actual[i],
                $"{id} ({i % width}, {i / width}): 0x{actual[i]:x8}, expected 0x{expected[i]:x8}"
            );
    }

    public static TheoryData<string> LosslessCases()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
            if (
                (row.Id.StartsWith("lossless-", StringComparison.Ordinal) || row.Id.StartsWith("size-", StringComparison.Ordinal))
                && Frame(File.ReadAllBytes(Corpus(row.Input))).Lossless
            )
                data.Add(row.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(LosslessCases))]
    public void Every_lossless_case_decodes(string id)
    {
        (byte[] payload, int width, int height, _) = Bitstream(id);

        AssertImage(id, ReferenceArgb(id), Decode(payload, width, height), width);
    }

    // The residual pairs a two-symbol simple code chooses between, per channel; bit k of a pixel's pattern picks green
    // (k 0), red, blue, alpha (k 3), the order a literal's codes are read.
    private static readonly (int Low, int High)[] Residuals = [(0x20, 0xe0), (0x10, 0x90), (0x05, 0x7b), (0x01, 0xf0)];
    private static readonly int[] Patterns = [0xa, 0x3, 0x6, 0xf, 0x1, 0xc, 0x9, 0x4, 0x7, 0x2, 0xe, 0x5, 0xb, 0x0, 0xd, 0x8];

    private static uint ResidualOf(int pattern)
    {
        int Channel(int k) => ((pattern >> k) & 1) == 0 ? Residuals[k].Low : Residuals[k].High;
        return ((uint)Channel(3) << 24) | ((uint)Channel(1) << 16) | ((uint)Channel(0) << 8) | (uint)Channel(2);
    }

    // A 4x4 image with one predictor tile (transform bits 2) whose mode is the sub-image's green.
    private static byte[] PredictorImage(int mode)
    {
        var stream = new Vp8LTestStream()
            .Header(4, 4)
            .Bit(true)
            .Bits(0, 2)
            .Bits(0, 3)
            .Bit(false)
            .TrivialGroup(green: mode)
            .Bit(false)
            .Bit(false)
            .Bit(false)
            .SimpleCode(Residuals[0].Low, Residuals[0].High)
            .SimpleCode(Residuals[1].Low, Residuals[1].High)
            .SimpleCode(Residuals[2].Low, Residuals[2].High)
            .SimpleCode(Residuals[3].Low, Residuals[3].High)
            .SimpleCode(0);
        foreach (int pattern in Patterns)
            stream.Bits((uint)pattern, 4);
        return stream.ToArray();
    }

    private static int Channel(uint pixel, int shift) => (int)(pixel >> shift) & 0xff;

    private static uint PerChannel(Func<int, int> channel) =>
        ((uint)channel(24) << 24) | ((uint)channel(16) << 16) | ((uint)channel(8) << 8) | (uint)channel(0);

    private static uint Add(uint a, uint b) => PerChannel(s => (Channel(a, s) + Channel(b, s)) & 0xff);

    private static uint Average(uint a, uint b) => PerChannel(s => (Channel(a, s) + Channel(b, s)) / 2);

    // The predictors as the lossless format's specification (RFC 9649 §4.1) states them, channel by channel.
    private static uint Predict(int mode, uint l, uint t, uint tr, uint tl)
    {
        switch (mode)
        {
            case 0:
                return 0xff000000;
            case 1:
                return l;
            case 2:
                return t;
            case 3:
                return tr;
            case 4:
                return tl;
            case 5:
                return Average(Average(l, tr), t);
            case 6:
                return Average(l, tl);
            case 7:
                return Average(l, t);
            case 8:
                return Average(tl, t);
            case 9:
                return Average(t, tr);
            case 10:
                return Average(Average(l, tl), Average(t, tr));
            case 11:
            {
                int distanceToL = 0;
                int distanceToT = 0;
                foreach (int s in (int[])[24, 16, 8, 0])
                {
                    distanceToL += Math.Abs(Channel(t, s) - Channel(tl, s));
                    distanceToT += Math.Abs(Channel(l, s) - Channel(tl, s));
                }
                return distanceToL < distanceToT ? l : t;
            }
            case 12:
                return PerChannel(s => Math.Clamp(Channel(l, s) + Channel(t, s) - Channel(tl, s), 0, 255));
            default:
                uint average = Average(l, t);
                return PerChannel(s => Math.Clamp(Channel(average, s) + (Channel(average, s) - Channel(tl, s)) / 2, 0, 255));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    public void Each_predictor_mode(int mode)
    {
        const int Side = 4;
        var expected = new uint[Side * Side];
        for (int y = 0; y < Side; y++)
        {
            for (int x = 0; x < Side; x++)
            {
                int i = y * Side + x;
                uint prediction = (x, y) switch
                {
                    (0, 0) => 0xff000000,
                    (_, 0) => expected[i - 1],
                    (0, _) => expected[i - Side],
                    // The top-right of the last column is the current row's first pixel.
                    _ => Predict(
                        mode,
                        expected[i - 1],
                        expected[i - Side],
                        expected[x == Side - 1 ? y * Side : i - Side + 1],
                        expected[i - Side - 1]
                    ),
                };
                expected[i] = Add(ResidualOf(Patterns[i]), prediction);
            }
        }

        Assert.Equal(expected, Decode(PredictorImage(mode), Side, Side));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(16)]
    [InlineData(256)]
    public void Colour_indexing_bundling(int colours)
    {
        const int Width = 11;
        const int Height = 3;
        const uint Delta = 0x11233547;
        int bits =
            colours > 16 ? 0
            : colours > 4 ? 1
            : colours > 2 ? 2
            : 3;
        int perByte = 1 << bits;
        int bitsPerPixel = 8 >> bits;
        int packedWidth = (Width + perByte - 1) / perByte;
        int[] packed = [0x1b, 0xe4];
        var picks = new int[packedWidth * Height];
        for (int i = 0; i < picks.Length; i++)
            picks[i] = (i * 5 + 2) % 3 == 0 ? 1 : 0;

        // The palette is delta-coded: every sub-image pixel is Delta, so colour k is (k + 1) x Delta, channel by channel.
        var stream = new Vp8LTestStream()
            .Header(Width, Height)
            .Bit(true)
            .Bits(3, 2)
            .Bits((uint)(colours - 1), 8)
            .Bit(false)
            .TrivialGroup(green: 0x35, red: 0x23, blue: 0x47, alpha: 0x11)
            .Bit(false)
            .Bit(false)
            .Bit(false)
            .SimpleCode(packed[0], packed[1])
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(0);
        foreach (int pick in picks)
            stream.Bit(pick == 1);

        var expected = new uint[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int green = packed[picks[y * packedWidth + x / perByte]];
                int index = (green >> (x % perByte * bitsPerPixel)) & ((1 << bitsPerPixel) - 1);
                expected[y * Width + x] = PerChannel(s => (index + 1) * Channel(Delta, s) & 0xff);
            }
        }

        Assert.Equal(expected, Decode(stream.ToArray(), Width, Height));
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

    // Row (l)'s VP8L cuts take last_y from the record; warn-truncated-lossless's 16 is what
    // `webp_reference <case> <prefix> --incremental` (WebPIDecGetRGB) prints for it.
    public static TheoryData<string, int> CutCases()
    {
        var data = new TheoryData<string, int> { { "warn-truncated-lossless", 16 } };
        foreach (JsonProperty probe in RecordRow("l").GetProperty("lastY").EnumerateObject())
            if (probe.Name.Contains("vp8l", StringComparison.Ordinal))
                data.Add(probe.Name, probe.Value.GetInt32());
        return data;
    }

    [Theory]
    [MemberData(nameof(CutCases))]
    public void Cut_lossless_still_rows(string id, int lastY)
    {
        (byte[] payload, int width, int height, bool cut) = Bitstream(id);

        uint[] argb = Decode(payload, width, height, out int rows, cutOff: cut);

        Assert.Equal(lastY, rows);
        // The reference holds the rows below last_y and zeros past them.
        AssertImage(id, ReferenceArgb(id), argb, width);
        if (cut)
            Assert.Throws<MalformedFileException>(() => Decode(payload, width, height, out _));
        else
            // r17-l-still-vp8l-last loses only the RIFF pad byte after its odd-sized VP8L chunk.
            Assert.Equal(height, lastY);
    }

    // An ALPH method 1 stream of one row, with or without a 256-colour map whose colour k has green k + 1, whose
    // pixels are green 200 (bit 1) or 10 (bit 0); the data ends right before the last pixel's bit, which reads as 0.
    private static (byte[] Data, int Width) AlphaEndingAtLastPixel(bool indexed)
    {
        var stream = new Vp8LTestStream();
        if (indexed)
            stream.Bit(true).Bits(3, 2).Bits(255, 8).Bit(false).TrivialGroup(green: 1);
        stream.Bit(false).Bit(false).Bit(false).SimpleCode(10, 200).SimpleCode(0).SimpleCode(0).SimpleCode(0).SimpleCode(0);
        int width = 2;
        while ((stream.BitCount + width - 1) % 8 != 0 || stream.BitCount + width - 1 < 64)
            width++;
        for (int i = 0; i < width - 1; i++)
            stream.Bit(true);
        return (stream.ToArray(), width);
    }

    [Fact]
    public void AlphaGreen_end_after_the_last_pixel()
    {
        (byte[] indexed, int width) = AlphaEndingAtLastPixel(indexed: true);
        var argb = new uint[width];
        long charged = 0;

        Vp8LDecoder.Decode(
            indexed,
            width,
            1,
            argb,
            Vp8LDecodeMode.AlphaGreen,
            false,
            DecodeLimits.Default,
            ref charged,
            CancellationToken.None,
            out int rows
        );

        Assert.Equal(1, rows);
        Assert.Equal([.. Enumerable.Repeat(201, width - 1), 11], argb.Select(pixel => (int)(pixel >> 8) & 0xff));
        (byte[] plain, int plainWidth) = AlphaEndingAtLastPixel(indexed: false);
        Assert.Throws<MalformedFileException>(() =>
        {
            long spent = 0;
            Vp8LDecoder.Decode(
                plain,
                plainWidth,
                1,
                new uint[plainWidth],
                Vp8LDecodeMode.AlphaGreen,
                false,
                DecodeLimits.Default,
                ref spent,
                CancellationToken.None,
                out _
            );
        });
    }

    [Fact]
    public void Transform_cancellation()
    {
        // 4x64 with one predictor tile column (transform bits 2): a 1x16 sub-image of mode 1.
        byte[] data = new Vp8LTestStream()
            .Header(4, 64)
            .Bit(true)
            .Bits(0, 2)
            .Bits(0, 3)
            .Bit(false)
            .TrivialGroup(green: 1)
            .Bit(false)
            .Bit(false)
            .Bit(false)
            .TrivialGroup(green: 3)
            .ToArray();
        var checks = new List<(WebPCheckpoint Checkpoint, long Value)>();
        WebPCheckpoints.Hook = (checkpoint, value) => checks.Add((checkpoint, value));
        try
        {
            uint[] argb = Decode(data, 4, 64);
            // Every residual adds 3 to green: (0, 0) to black, row 0 to its left pixel, column 0 to its top one and mode 1 to the left.
            for (int y = 0; y < 64; y++)
            for (int x = 0; x < 4; x++)
                Assert.Equal(0xff000000u | ((uint)(3 * (x + y + 1) & 0xff) << 8), argb[y * 4 + x]);
            Assert.Equal([16L, 32, 48, 64], checks.Where(c => c.Checkpoint == WebPCheckpoint.Vp8LTransform).Select(c => c.Value));

            checks.Clear();
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => Decode(data, 4, 64, out _, token: cancelled.Token));
            Assert.Empty(checks);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
    }
}
