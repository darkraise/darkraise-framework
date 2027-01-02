using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed partial class Vp8ReconstructionTests
{
    private const int Bps = Vp8Dsp.Bps;

    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    private static readonly Lazy<JsonDocument> YuvFixture = new(() =>
    {
        string fixturePath = Path.Combine("tests", "Darkraise.Tests", "Imaging", "Codecs", "WebP", "vp8-yuv.json");
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, fixturePath)))
            dir = Path.GetDirectoryName(dir);
        return JsonDocument.Parse(
            File.ReadAllBytes(
                Path.Combine(dir ?? throw new DirectoryNotFoundException("no tests folder above the tests"), fixturePath)
            )
        );
    });

    [GeneratedRegex(@"^lossy-(q(0|50|100)-m[0-6]|filter-.+)$")]
    private static partial Regex YuvCase();

    public static TheoryData<string> YuvCases()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
            if (YuvCase().IsMatch(row.Id))
                data.Add(row.Id);
        return data;
    }

    private static (byte[] Y, byte[] U, byte[] V, Vp8Decoder Decoder) Decode(byte[] data, bool cutOff = false)
    {
        long charged = 0;
        var decoder = new Vp8Decoder(data, cutOff, DecodeLimits.Default, ref charged);
        int width = decoder.Header.Width;
        int height = decoder.Header.Height;
        int uvWidth = (width + 1) / 2;
        int uvHeight = (height + 1) / 2;
        byte[] y = new byte[width * height];
        byte[] u = new byte[uvWidth * uvHeight];
        byte[] v = new byte[uvWidth * uvHeight];
        decoder.DecodeRows(y, width, u, v, uvWidth, CancellationToken.None);
        return (y, u, v, decoder);
    }

    // vp8-yuv.json: the SHA-256 of each plane webp_reference --dump-yuv writes (libwebp's WebPDecodeYUV, rows packed).
    [Theory]
    [MemberData(nameof(YuvCases))]
    public void Yuv_matches_libwebp(string id)
    {
        Assert.True(YuvFixture.Value.RootElement.TryGetProperty(id, out JsonElement expected), $"vp8-yuv.json has no {id}");
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        Assert.True(file.AsSpan(12, 4).SequenceEqual("VP8 "u8), $"{id} is not a simple-format VP8 still");

        var (y, u, v, decoder) = Decode(file[20..]);

        Assert.Equal(decoder.Header.Height, decoder.RowsAvailable);
        Assert.Equal(expected.GetProperty("ySha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(y)));
        Assert.Equal(expected.GetProperty("uSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(u)));
        Assert.Equal(expected.GetProperty("vSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(v)));
    }

    // A still cut after `length` bytes of the file: the luma rows libwebp's incremental decoder emits in YUV mode
    // (WebPIDecode with MODE_YUV, one WebPIAppend of the cut input, WebPIDecGetYUVA's last_y), measured with libwebp
    // 1.6.0 for every length of these three files, the bounds of each run kept here: the filter holds back 2 rows
    // (simple), 8 (complex) or none (lossy-q100-m6 has no filter). -1: libwebp gives no picture (partition 0 or the
    // token partitions incomplete), and the decoder refuses.
    [Theory]
    [InlineData("lossy-filter-simple-s0", 115, -1)]
    [InlineData("lossy-filter-simple-s0", 116, 0)]
    [InlineData("lossy-filter-simple-s0", 218, 0)]
    [InlineData("lossy-filter-simple-s0", 219, 14)]
    [InlineData("lossy-filter-simple-s0", 309, 14)]
    [InlineData("lossy-filter-simple-s0", 310, 30)]
    [InlineData("lossy-filter-simple-s0", 521, 30)]
    [InlineData("lossy-filter-simple-s0", 522, 48)]
    [InlineData("lossy-filter-strong-s2", 115, -1)]
    [InlineData("lossy-filter-strong-s2", 116, 0)]
    [InlineData("lossy-filter-strong-s2", 218, 0)]
    [InlineData("lossy-filter-strong-s2", 219, 8)]
    [InlineData("lossy-filter-strong-s2", 309, 8)]
    [InlineData("lossy-filter-strong-s2", 310, 24)]
    [InlineData("lossy-filter-strong-s2", 521, 24)]
    [InlineData("lossy-filter-strong-s2", 522, 48)]
    [InlineData("lossy-q100-m6", 233, -1)]
    [InlineData("lossy-q100-m6", 234, 0)]
    [InlineData("lossy-q100-m6", 516, 0)]
    [InlineData("lossy-q100-m6", 517, 16)]
    [InlineData("lossy-q100-m6", 797, 16)]
    [InlineData("lossy-q100-m6", 798, 32)]
    [InlineData("lossy-q100-m6", 1307, 32)]
    [InlineData("lossy-q100-m6", 1308, 48)]
    public void Cut_frame_rows_match_libwebp(string id, int length, int lastY)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        byte[] data = file[20..length];
        if (lastY < 0)
        {
            Assert.Throws<MalformedFileException>(() => Decode(data, cutOff: true));
            return;
        }
        var (_, _, _, decoder) = Decode(data, cutOff: length < file.Length);
        Assert.Equal(lastY, decoder.RowsAvailable);
    }

    // A key frame of 4 x 4 skipped 16x16 DC macroblocks, no filter: every check, and every sample 128 (the DC
    // predictors without top or left give 128, and every later block averages 128s).
    [Fact]
    public void Macroblock_row_cancellation()
    {
        byte[] data = SkippedFrame(64, 64);
        var checks = new List<(WebPCheckpoint, long)>();
        WebPCheckpoints.Hook = (checkpoint, value) => checks.Add((checkpoint, value));
        try
        {
            var (y, u, v, decoder) = Decode(data);
            Assert.Equal(
                new (WebPCheckpoint, long)[]
                {
                    (WebPCheckpoint.Vp8Row, 0L),
                    (WebPCheckpoint.Vp8Row, 1L),
                    (WebPCheckpoint.Vp8Row, 2L),
                    (WebPCheckpoint.Vp8Row, 3L),
                },
                checks
            );
            Assert.Equal(64, decoder.RowsAvailable);
            Assert.All(y, sample => Assert.Equal((byte)128, sample));
            Assert.All(u.Concat(v), sample => Assert.Equal((byte)128, sample));
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }

        long charged = 0;
        var cancelled = new Vp8Decoder(data, false, DecodeLimits.Default, ref charged);
        byte[] plane = new byte[64 * 64];
        Assert.Throws<OperationCanceledException>(() =>
            cancelled.DecodeRows(plane, 64, plane, plane, 32, new CancellationToken(canceled: true))
        );
        Assert.Equal(0, cancelled.RowsParsed);
    }

    private static byte[] SkippedFrame(int width, int height)
    {
        var partition0 = new System.Buffers.ArrayBufferWriter<byte>();
        var encoder = new Darkraise.IO.Compression.BoolEncoder(partition0);
        encoder.WriteLiteral(0, 2); // colour space, clamp type
        encoder.WriteLiteral(0, 1); // no segments
        encoder.WriteLiteral(0, 1 + 6 + 3 + 1); // filter: complex, level 0, sharpness 0, no deltas
        encoder.WriteLiteral(0, 2); // one token partition
        encoder.WriteLiteral(10, 7); // base quantiser
        encoder.WriteLiteral(0, 5); // no quantiser deltas
        encoder.WriteLiteral(0, 1); // update_proba
        foreach (byte update in Vp8Tables.CoefficientUpdateProbabilities)
            encoder.WriteBool(false, update);
        encoder.WriteLiteral(1, 1); // skip probability present
        encoder.WriteLiteral(128, 8);
        for (int mb = 0; mb < ((width + 15) >> 4) * ((height + 15) >> 4); mb++)
        {
            encoder.WriteBool(true, 128); // skipped
            encoder.WriteBool(true, 145); // 16x16
            encoder.WriteBool(false, 156);
            encoder.WriteBool(false, 163); // DC_PRED
            encoder.WriteBool(false, 142); // chroma DC_PRED
        }
        encoder.Flush();
        int size = partition0.WrittenCount;
        uint tag = ((uint)size << 5) | (1 << 4);
        byte[] header =
        [
            (byte)tag,
            (byte)(tag >> 8),
            (byte)(tag >> 16),
            0x9d,
            0x01,
            0x2a,
            (byte)width,
            (byte)(width >> 8),
            (byte)height,
            (byte)(height >> 8),
        ];
        return [.. header, .. partition0.WrittenSpan, 0, 0, 0, 0];
    }

    public static TheoryData<string, int> Kernels()
    {
        var data = new TheoryData<string, int>();
        for (int mode = 0; mode <= 6; mode++)
        {
            data.Add("luma16", mode);
            data.Add("chroma8", mode);
        }
        for (int mode = 0; mode <= 9; mode++)
            data.Add("luma4", mode);
        foreach (string filter in (string[])["simple-v", "simple-h", "simple-vi", "simple-hi"])
            data.Add(filter, 0);
        foreach (string filter in (string[])["v16", "h16", "v16i", "h16i", "v8", "h8", "v8i", "h8i"])
            data.Add("complex-" + filter, 0);
        return data;
    }

    // Each predictor and filter on seeded blocks, against RFC 6386's reference formulas (sections 12.2, 12.3 and 15),
    // written here independently of libwebp's arrangement.
    [Theory]
    [MemberData(nameof(Kernels))]
    public void Each_predictor_and_filter(string kernel, int mode)
    {
        bool filter =
            kernel.StartsWith("simple", StringComparison.Ordinal) || kernel.StartsWith("complex", StringComparison.Ordinal);
        int filtered = 0;
        for (int seed = 0; seed < 8; seed++)
        {
            if (filter)
                filtered += CheckFilter(kernel, seed) ? 1 : 0;
            else
                CheckPredictor(kernel, mode, seed);
        }
        // The seeded planes reach the filter: some seed changes pixels.
        if (filter)
            Assert.InRange(filtered, 1, 8);
    }

    private static void CheckPredictor(string kernel, int mode, int seed)
    {
        var random = new Random(seed * 31 + mode);
        byte[] buffer = new byte[Bps * 20];
        random.NextBytes(buffer);
        int dst = Bps + 8;
        int size =
            kernel == "luma16" ? 16
            : kernel == "chroma8" ? 8
            : 4;
        byte[] expected = (byte[])buffer.Clone();
        int[] left = new int[size];
        int[] above = new int[size == 4 ? 8 : size];
        for (int i = 0; i < size; i++)
            left[i] = buffer[dst - 1 + i * Bps];
        for (int i = 0; i < above.Length; i++)
            above[i] = buffer[dst - Bps + i];
        int corner = buffer[dst - Bps - 1];

        int[,] block = size == 4 ? RfcSubblock(mode, left, above, corner) : RfcMacroblock(mode, size, left, above, corner);
        for (int r = 0; r < size; r++)
        for (int c = 0; c < size; c++)
            expected[dst + r * Bps + c] = (byte)block[r, c];

        if (kernel == "luma16")
            Vp8Dsp.PredLuma16(mode, buffer, dst);
        else if (kernel == "chroma8")
            Vp8Dsp.PredChroma8(mode, buffer, dst);
        else
            Vp8Dsp.PredLuma4(mode, buffer, dst);
        Assert.Equal(expected, buffer);
    }

    private static int Clamp255(int v) => Math.Clamp(v, 0, 255);

    // Section 12.2: modes 0-3 DC, TM, V, H with both edges; 4 DC with only the left edge, 5 only the top, 6 neither.
    private static int[,] RfcMacroblock(int mode, int size, int[] left, int[] above, int corner)
    {
        var b = new int[size, size];
        int shift = size == 16 ? 4 : 3;
        for (int r = 0; r < size; r++)
        for (int c = 0; c < size; c++)
            b[r, c] = mode switch
            {
                0 => (left.Sum() + above.Sum() + (1 << shift)) >> (shift + 1),
                1 => Clamp255(left[r] + above[c] - corner),
                2 => above[c],
                3 => left[r],
                4 => (left.Sum() + (1 << (shift - 1))) >> shift,
                5 => (above.Sum() + (1 << (shift - 1))) >> shift,
                _ => 128,
            };
        return b;
    }

    private static int Avg2(int a, int b) => (a + b + 1) >> 1;

    private static int Avg3(int a, int b, int c) => (a + 2 * b + c + 2) >> 2;

    // Section 12.3, with the edge array E = L[3], L[2], L[1], L[0], P, A[0], A[1], A[2], A[3] and A[4..7] above right.
    // Modes in libwebp's order: B_DC, B_TM, B_VE, B_HE, B_RD, B_VR, B_LD, B_VL, B_HD, B_HU.
    private static int[,] RfcSubblock(int mode, int[] l, int[] a, int p)
    {
        int[] e = [l[3], l[2], l[1], l[0], p, a[0], a[1], a[2], a[3]];
        var b = new int[4, 4];
        switch (mode)
        {
            case 0:
            {
                int v = 4;
                for (int i = 0; i < 4; i++)
                    v += a[i] + l[i];
                v >>= 3;
                for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    b[r, c] = v;
                break;
            }
            case 1:
                for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    b[r, c] = Clamp255(l[r] + a[c] - p);
                break;
            case 2:
                for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    b[r, c] = Avg3(c == 0 ? p : a[c - 1], a[c], a[c + 1]);
                break;
            case 3:
            {
                int[] rows = [Avg3(p, l[0], l[1]), Avg3(l[0], l[1], l[2]), Avg3(l[1], l[2], l[3]), Avg3(l[2], l[3], l[3])];
                for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    b[r, c] = rows[r];
                break;
            }
            case 4:
                for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    b[r, c] = Avg3(e[3 - r + c], e[4 - r + c], e[5 - r + c]);
                break;
            case 5:
                b[3, 0] = Avg3(e[1], e[2], e[3]);
                b[2, 0] = Avg3(e[2], e[3], e[4]);
                b[3, 1] = b[1, 0] = Avg3(e[3], e[4], e[5]);
                b[2, 1] = b[0, 0] = Avg2(e[4], e[5]);
                b[3, 2] = b[1, 1] = Avg3(e[4], e[5], e[6]);
                b[2, 2] = b[0, 1] = Avg2(e[5], e[6]);
                b[3, 3] = b[1, 2] = Avg3(e[5], e[6], e[7]);
                b[2, 3] = b[0, 2] = Avg2(e[6], e[7]);
                b[1, 3] = Avg3(e[6], e[7], e[8]);
                b[0, 3] = Avg2(e[7], e[8]);
                break;
            case 6:
                for (int r = 0; r < 4; r++)
                for (int c = 0; c < 4; c++)
                    b[r, c] = r + c < 6 ? Avg3(a[r + c], a[r + c + 1], a[r + c + 2]) : Avg3(a[6], a[7], a[7]);
                break;
            case 7:
                b[0, 0] = Avg2(a[0], a[1]);
                b[1, 0] = Avg3(a[0], a[1], a[2]);
                b[2, 0] = b[0, 1] = Avg2(a[1], a[2]);
                b[1, 1] = b[3, 0] = Avg3(a[1], a[2], a[3]);
                b[2, 1] = b[0, 2] = Avg2(a[2], a[3]);
                b[3, 1] = b[1, 2] = Avg3(a[2], a[3], a[4]);
                b[2, 2] = b[0, 3] = Avg2(a[3], a[4]);
                b[3, 2] = b[1, 3] = Avg3(a[3], a[4], a[5]);
                b[2, 3] = Avg3(a[4], a[5], a[6]);
                b[3, 3] = Avg3(a[5], a[6], a[7]);
                break;
            case 8:
                b[3, 0] = Avg2(e[0], e[1]);
                b[3, 1] = Avg3(e[0], e[1], e[2]);
                b[2, 0] = b[3, 2] = Avg2(e[1], e[2]);
                b[2, 1] = b[3, 3] = Avg3(e[1], e[2], e[3]);
                b[2, 2] = b[1, 0] = Avg2(e[2], e[3]);
                b[2, 3] = b[1, 1] = Avg3(e[2], e[3], e[4]);
                b[1, 2] = b[0, 0] = Avg2(e[3], e[4]);
                b[1, 3] = b[0, 1] = Avg3(e[3], e[4], e[5]);
                b[0, 2] = Avg3(e[4], e[5], e[6]);
                b[0, 3] = Avg3(e[5], e[6], e[7]);
                break;
            default:
                b[0, 0] = Avg2(l[0], l[1]);
                b[0, 1] = Avg3(l[0], l[1], l[2]);
                b[0, 2] = b[1, 0] = Avg2(l[1], l[2]);
                b[0, 3] = b[1, 1] = Avg3(l[1], l[2], l[3]);
                b[1, 2] = b[2, 0] = Avg2(l[2], l[3]);
                b[1, 3] = b[2, 1] = Avg3(l[2], l[3], l[3]);
                b[2, 2] = b[2, 3] = b[3, 0] = b[3, 1] = b[3, 2] = b[3, 3] = l[3];
                break;
        }
        return b;
    }

    private const int FilterStride = 32;

    // A 32x32 plane of noisy steps every four rows and columns, so that some positions of each edge pass the
    // thresholds and some do not, in both directions.
    private static byte[] FilterPlane(Random random)
    {
        int[] rowSteps = new int[FilterStride / 4];
        int[] columnSteps = new int[FilterStride / 4];
        for (int i = 0; i < rowSteps.Length; i++)
        {
            rowSteps[i] = random.Next(-12, 13);
            columnSteps[i] = random.Next(-12, 13);
        }
        int level = random.Next(60, 196);
        byte[] plane = new byte[FilterStride * FilterStride];
        for (int r = 0; r < FilterStride; r++)
        for (int c = 0; c < FilterStride; c++)
            plane[r * FilterStride + c] = (byte)
                Math.Clamp(level + rowSteps[r / 4] + columnSteps[c / 4] + random.Next(-2, 3), 0, 255);
        return plane;
    }

    // Returns whether the filter changed any pixel.
    private static bool CheckFilter(string kernel, int seed)
    {
        var random = new Random(seed * 7919 + kernel.Length);
        byte[] plane = FilterPlane(random);
        byte[] expected = (byte[])plane.Clone();
        byte[] original = (byte[])plane.Clone();
        byte[] other = FilterPlane(new Random(seed));
        byte[] expectedOther = (byte[])other.Clone();
        int at = 8 * FilterStride + 8;
        int s = FilterStride;
        int thresh = random.Next(8, 40);
        int ithresh = random.Next(2, 10);
        int hev = random.Next(0, 3);

        switch (kernel)
        {
            case "simple-v":
                Vp8Dsp.SimpleVFilter16(plane, at, s, thresh);
                RfcEdge(expected, at, s, 1, 16, e => RfcSimple(e, thresh));
                break;
            case "simple-h":
                Vp8Dsp.SimpleHFilter16(plane, at, s, thresh);
                RfcEdge(expected, at, 1, s, 16, e => RfcSimple(e, thresh));
                break;
            case "simple-vi":
                Vp8Dsp.SimpleVFilter16i(plane, at, s, thresh);
                for (int k = 1; k <= 3; k++)
                    RfcEdge(expected, at + 4 * k * s, s, 1, 16, e => RfcSimple(e, thresh));
                break;
            case "simple-hi":
                Vp8Dsp.SimpleHFilter16i(plane, at, s, thresh);
                for (int k = 1; k <= 3; k++)
                    RfcEdge(expected, at + 4 * k, 1, s, 16, e => RfcSimple(e, thresh));
                break;
            case "complex-v16":
                Vp8Dsp.VFilter16(plane, at, s, thresh, ithresh, hev);
                RfcEdge(expected, at, s, 1, 16, e => RfcMacroblockEdge(e, thresh, ithresh, hev));
                break;
            case "complex-h16":
                Vp8Dsp.HFilter16(plane, at, s, thresh, ithresh, hev);
                RfcEdge(expected, at, 1, s, 16, e => RfcMacroblockEdge(e, thresh, ithresh, hev));
                break;
            case "complex-v16i":
                Vp8Dsp.VFilter16i(plane, at, s, thresh, ithresh, hev);
                for (int k = 1; k <= 3; k++)
                    RfcEdge(expected, at + 4 * k * s, s, 1, 16, e => RfcSubblockEdge(e, thresh, ithresh, hev));
                break;
            case "complex-h16i":
                Vp8Dsp.HFilter16i(plane, at, s, thresh, ithresh, hev);
                for (int k = 1; k <= 3; k++)
                    RfcEdge(expected, at + 4 * k, 1, s, 16, e => RfcSubblockEdge(e, thresh, ithresh, hev));
                break;
            case "complex-v8":
                Vp8Dsp.VFilter8(plane, other, at, s, thresh, ithresh, hev);
                RfcEdge(expected, at, s, 1, 8, e => RfcMacroblockEdge(e, thresh, ithresh, hev));
                RfcEdge(expectedOther, at, s, 1, 8, e => RfcMacroblockEdge(e, thresh, ithresh, hev));
                break;
            case "complex-h8":
                Vp8Dsp.HFilter8(plane, other, at, s, thresh, ithresh, hev);
                RfcEdge(expected, at, 1, s, 8, e => RfcMacroblockEdge(e, thresh, ithresh, hev));
                RfcEdge(expectedOther, at, 1, s, 8, e => RfcMacroblockEdge(e, thresh, ithresh, hev));
                break;
            case "complex-v8i":
                Vp8Dsp.VFilter8i(plane, other, at, s, thresh, ithresh, hev);
                RfcEdge(expected, at + 4 * s, s, 1, 8, e => RfcSubblockEdge(e, thresh, ithresh, hev));
                RfcEdge(expectedOther, at + 4 * s, s, 1, 8, e => RfcSubblockEdge(e, thresh, ithresh, hev));
                break;
            default:
                Vp8Dsp.HFilter8i(plane, other, at, s, thresh, ithresh, hev);
                RfcEdge(expected, at + 4, 1, s, 8, e => RfcSubblockEdge(e, thresh, ithresh, hev));
                RfcEdge(expectedOther, at + 4, 1, s, 8, e => RfcSubblockEdge(e, thresh, ithresh, hev));
                break;
        }
        Assert.Equal(expectedOther, other);
        Assert.Equal(expected, plane);
        return !plane.AsSpan().SequenceEqual(original);
    }

    // Applies a segment filter to each of count positions along an edge: e holds p3, p2, p1, p0, q0, q1, q2, q3.
    private static void RfcEdge(byte[] plane, int at, int across, int along, int count, Action<int[]> filter)
    {
        int[] e = new int[8];
        for (int i = 0; i < count; i++)
        {
            int pos = at + i * along;
            for (int k = 0; k < 8; k++)
                e[k] = plane[pos + (k - 4) * across];
            filter(e);
            for (int k = 0; k < 8; k++)
                plane[pos + (k - 4) * across] = (byte)e[k];
        }
    }

    private static int C(int v) => Math.Clamp(v, -128, 127);

    private static int U2S(int v) => v - 128;

    private static int S2U(int v) => C(v) + 128;

    // common_adjust: moves p0 and q0 together; returns the q0 adjustment.
    private static int CommonAdjust(bool useOuterTaps, int[] e)
    {
        int p1 = U2S(e[2]);
        int p0 = U2S(e[3]);
        int q0 = U2S(e[4]);
        int q1 = U2S(e[5]);
        int a = C((useOuterTaps ? C(p1 - q1) : 0) + 3 * (q0 - p0));
        int b = C(a + 3) >> 3;
        a = C(a + 4) >> 3;
        e[4] = S2U(q0 - a);
        e[3] = S2U(p0 + b);
        return a;
    }

    private static void RfcSimple(int[] e, int edgeLimit)
    {
        if (Math.Abs(e[3] - e[4]) * 2 + (Math.Abs(e[2] - e[5]) >> 1) <= edgeLimit)
            CommonAdjust(true, e);
    }

    private static bool FilterYes(int[] e, int interior, int edge) =>
        Math.Abs(e[3] - e[4]) * 2 + (Math.Abs(e[2] - e[5]) >> 1) <= edge
        && Math.Abs(e[0] - e[1]) <= interior
        && Math.Abs(e[1] - e[2]) <= interior
        && Math.Abs(e[2] - e[3]) <= interior
        && Math.Abs(e[7] - e[6]) <= interior
        && Math.Abs(e[6] - e[5]) <= interior
        && Math.Abs(e[5] - e[4]) <= interior;

    private static bool HighEdgeVariance(int[] e, int threshold) =>
        Math.Abs(e[2] - e[3]) > threshold || Math.Abs(e[5] - e[4]) > threshold;

    private static void RfcSubblockEdge(int[] e, int edge, int interior, int hevThreshold)
    {
        if (!FilterYes(e, interior, edge))
            return;
        bool hv = HighEdgeVariance(e, hevThreshold);
        int p1 = U2S(e[2]);
        int q1 = U2S(e[5]);
        int a = (CommonAdjust(hv, e) + 1) >> 1;
        if (!hv)
        {
            e[5] = S2U(q1 - a);
            e[2] = S2U(p1 + a);
        }
    }

    private static void RfcMacroblockEdge(int[] e, int edge, int interior, int hevThreshold)
    {
        if (!FilterYes(e, interior, edge))
            return;
        if (HighEdgeVariance(e, hevThreshold))
        {
            CommonAdjust(true, e);
            return;
        }
        int p2 = U2S(e[1]);
        int p1 = U2S(e[2]);
        int p0 = U2S(e[3]);
        int q0 = U2S(e[4]);
        int q1 = U2S(e[5]);
        int q2 = U2S(e[6]);
        int w = C(C(p1 - q1) + 3 * (q0 - p0));
        int a = C((27 * w + 63) >> 7);
        e[4] = S2U(q0 - a);
        e[3] = S2U(p0 + a);
        a = C((18 * w + 63) >> 7);
        e[5] = S2U(q1 - a);
        e[2] = S2U(p1 + a);
        a = C((9 * w + 63) >> 7);
        e[6] = S2U(q2 - a);
        e[1] = S2U(p2 + a);
    }
}
