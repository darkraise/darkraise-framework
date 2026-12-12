using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

[Trait("Category", "Conformance")]
public sealed class AvifEncodeConformanceTests
{
    private const double MeanCeilingPercent = 5;
    private const double SourceCeilingPercent = 10;

    private static readonly string[] FloorSources = ["photo", "gradient", "graphic"];
    private static readonly int[] FloorSpeeds = [6, 9];
    private static readonly int[] FloorQualities = [30, 50, 70, 90];

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        AvifEncodeCorpus.CaseIds.Select(id => new TheoryDataRow<string>(id));

    [Theory]
    [MemberData(nameof(Cases))]
    public void File_and_reconstruction_hashes(string id)
    {
        JsonElement row = AvifEncodeCorpus.Case(id);
        string reference = $"references/{id}.json";
        AvifEncodeCorpus.SkipOrFail([.. AvifEncodeCorpus.Files(row), reference]);
        using var recorded = JsonDocument.Parse(File.ReadAllBytes(AvifEncodeCorpus.Path(reference)));
        JsonElement expected = recorded.RootElement;

        AvifRoundTripOutput encoded = AvifRoundTrip.EncodeCase(row, AvifEncodeCorpus.Root);

        Assert.Equal(expected.GetProperty("file_sha256").GetString(), Sha256(encoded.File));
        string reconstruction = Sha256(encoded.Y4m);
        Assert.Equal(expected.GetProperty("dav1d_sha256").GetString(), reconstruction);
        Assert.Equal(expected.GetProperty("aom_sha256").GetString(), reconstruction);
        bool recordedAlpha = expected.TryGetProperty("alpha_reconstruction_sha256", out _);
        Assert.Equal(recordedAlpha, encoded.AlphaY4m is not null);
        if (encoded.AlphaY4m is not null)
        {
            string alpha = Sha256(encoded.AlphaY4m);
            Assert.Equal(expected.GetProperty("dav1d_alpha_sha256").GetString(), alpha);
            Assert.Equal(expected.GetProperty("aom_alpha_sha256").GetString(), alpha);
        }
    }

    // Spec section 8 and A23: per source and speed, the Bjontegaard rate difference of our (bytes, 6:1:1 PSNR) points
    // against libaom's through avifenc, over qualities 30 to 90.
    [Fact]
    public void Quality_floor()
    {
        var curves = new List<(string Source, int Speed, double BdRate)>();
        foreach (int speed in FloorSpeeds)
        {
            foreach (string source in FloorSources)
            {
                var ours = new List<(double Bytes, double Psnr)>();
                var libaom = new List<(double Bytes, double Psnr)>();
                foreach (int quality in FloorQualities)
                {
                    string id = $"floor-{source}-q{quality}-s{speed}";
                    JsonElement row = AvifEncodeCorpus.Case(id);
                    string reference = $"references/{id}.json";
                    AvifEncodeCorpus.SkipOrFail([.. AvifEncodeCorpus.Files(row), reference]);
                    ours.Add(Measure(row));
                    using var recorded = JsonDocument.Parse(File.ReadAllBytes(AvifEncodeCorpus.Path(reference)));
                    JsonElement avifenc = recorded.RootElement.GetProperty("avifenc");
                    libaom.Add(
                        (
                            avifenc.GetProperty("bytes").GetInt32(),
                            Weighted(
                                avifenc.GetProperty("psnr_y").GetDouble(),
                                avifenc.GetProperty("psnr_cb").GetDouble(),
                                avifenc.GetProperty("psnr_cr").GetDouble()
                            )
                        )
                    );
                }
                curves.Add((source, speed, BdRatePercent(libaom, ours)));
            }
        }

        var report = new StringBuilder();
        bool failed = false;
        foreach (int speed in FloorSpeeds)
        {
            var atSpeed = curves.Where(c => c.Speed == speed).ToList();
            double mean = atSpeed.Average(c => c.BdRate);
            failed |= mean > MeanCeilingPercent || atSpeed.Any(c => c.BdRate > SourceCeilingPercent);
            report.Append(CultureInfo.InvariantCulture, $"speed {speed}: mean {mean:F2}%");
            foreach (var curve in atSpeed)
                report.Append(CultureInfo.InvariantCulture, $", {curve.Source} {curve.BdRate:F2}%");
            report.AppendLine();
        }
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        Assert.False(
            failed,
            $"BD-rate against avifenc above +{MeanCeilingPercent}% mean or +{SourceCeilingPercent}% per source:\n{report}"
        );
    }

    [Fact]
    public void Bd_rate_of_a_curve_against_itself_and_a_scaled_copy()
    {
        (double, double)[] curve = [(1000, 30), (2000, 34), (4000, 38), (8000, 42)];
        Assert.Equal(0, BdRatePercent(curve, curve), 9);
        (double, double)[] larger = [.. curve.Select(p => (p.Item1 * 1.1, p.Item2))];
        Assert.Equal(10, BdRatePercent(curve, larger), 9);
    }

    // Our file's size and the 6:1:1 PSNR of our reconstruction against the source in the coded Y'CbCr, which
    // AvifColourInput converts as libavif does for avifenc.
    private static (double Bytes, double Psnr) Measure(JsonElement row)
    {
        string file = AvifEncodeCorpus.Files(row).Single();
        using Darkraise.Imaging.Pixels.PixelBuffer buffer = AvifRoundTrip.ReadSource(AvifEncodeCorpus.Path(file));
        AvifEncoderOptions options = AvifRoundTrip.CaseOptions(row);
        Av1Picture source = AvifColourInput.ToPicture(buffer, options).Colour;
        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(buffer)], options, CancellationToken.None);
        Av1Picture reconstruction = result.Colour[0];
        return (
            result.File.Length,
            Weighted(Psnr(source.Y, reconstruction.Y), Psnr(source.U!, reconstruction.U!), Psnr(source.V!, reconstruction.V!))
        );
    }

    private static double Weighted(double y, double cb, double cr) => (6 * y + cb + cr) / 8;

    // avif_reference's plane_psnr over the source plane's samples (100 when equal or above).
    private static double Psnr(Av1Plane source, Av1Plane reconstruction)
    {
        double sum = 0;
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                double d = source.Samples[y * source.Width + x] - reconstruction.Samples[y * reconstruction.Width + x];
                sum += d * d;
            }
        }
        if (sum == 0)
            return 100;
        double peak = (1 << source.BitDepth) - 1;
        return Math.Min(100, 10 * Math.Log10(peak * peak * source.Width * source.Height / sum));
    }

    // Bjontegaard's rate difference of test against anchor in percent: each curve's log rate as the cubic through its
    // points in PSNR, the mean difference over the PSNR range both cover.
    private static double BdRatePercent(
        IReadOnlyList<(double Bytes, double Psnr)> anchor,
        IReadOnlyList<(double Bytes, double Psnr)> test
    )
    {
        double low = Math.Max(anchor.Min(p => p.Psnr), test.Min(p => p.Psnr));
        double high = Math.Min(anchor.Max(p => p.Psnr), test.Max(p => p.Psnr));
        Assert.True(high > low, "the two curves cover no common PSNR range");
        double[] a = Cubic(anchor);
        double[] t = Cubic(test);
        double meanDifference = (Integral(t, low, high) - Integral(a, low, high)) / (high - low);
        return (Math.Exp(meanDifference) - 1) * 100;
    }

    // The cubic through four (PSNR, log bytes) points, coefficients from the constant term up.
    private static double[] Cubic(IReadOnlyList<(double Bytes, double Psnr)> points)
    {
        Assert.Equal(4, points.Count);
        var m = new double[4, 5];
        for (int i = 0; i < 4; i++)
        {
            for (int k = 0; k < 4; k++)
                m[i, k] = Math.Pow(points[i].Psnr, k);
            m[i, 4] = Math.Log(points[i].Bytes);
        }
        for (int col = 0; col < 4; col++)
        {
            int pivot = Enumerable.Range(col, 4 - col).MaxBy(r => Math.Abs(m[r, col]));
            for (int k = 0; k < 5; k++)
                (m[col, k], m[pivot, k]) = (m[pivot, k], m[col, k]);
            Assert.True(m[col, col] != 0, "two points share a PSNR");
            for (int r = 0; r < 4; r++)
            {
                if (r == col)
                    continue;
                double f = m[r, col] / m[col, col];
                for (int k = col; k < 5; k++)
                    m[r, k] -= f * m[col, k];
            }
        }
        return [.. Enumerable.Range(0, 4).Select(i => m[i, 4] / m[i, i])];
    }

    private static double Integral(double[] c, double low, double high)
    {
        double Primitive(double x) => c[0] * x + c[1] * x * x / 2 + c[2] * x * x * x / 3 + c[3] * x * x * x * x / 4;
        return Primitive(high) - Primitive(low);
    }

    private static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

// The AVIF encoder's corpus (conformance/avif-encode): encode.json and source.json in git, sources/ and references/ in LFS.
internal static class AvifEncodeCorpus
{
    private const string AssetId = "conformance.avif-encode";

    private static readonly Lazy<JsonDocument> s_manifest = new(() => JsonDocument.Parse(File.ReadAllBytes(Path("encode.json"))));

    public static string Root => VerificationAssets.Path(System.IO.Path.Combine("conformance", "avif-encode"));

    public static IEnumerable<string> CaseIds =>
        File.Exists(Path("encode.json"))
            ? s_manifest.Value.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("id").GetString()!)
            : ["(corpus not generated)"];

    public static JsonElement Case(string id)
    {
        SkipOrFail("encode.json");
        return s_manifest
            .Value.RootElement.GetProperty("cases")
            .EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == id);
    }

    public static string[] Files(JsonElement row) => [.. row.GetProperty("files").EnumerateArray().Select(f => f.GetString()!)];

    public static string Path(string relative) => System.IO.Path.Combine(Root, relative);

    // Skips a row whose gate is not selected or whose files are not fetched, and fails it when its gate was asked for.
    public static void SkipOrFail(params string[] files)
    {
        AssetGate gate = VerificationAssets.Locate().Register.ById(AssetId).Gate;
        ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
        if (gates is ConformanceGates.Unknown unknown)
            Assert.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(gate))
            Assert.Skip($"gate {ConformanceGates.GateName(gate)} not selected");
        foreach (string file in files)
        {
            string path = Path(file);
            string? missing =
                !File.Exists(path) ? $"corpus not generated: {file}"
                : IsPointer(path) ? $"LFS object not fetched: {file}"
                : null;
            if (missing is null)
                continue;
            if (gates is ConformanceGates.Only)
                Assert.Fail(missing);
            Assert.Skip(missing);
        }
    }

    private static bool IsPointer(string path)
    {
        Span<byte> head = stackalloc byte[24];
        using FileStream stream = File.OpenRead(path);
        int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return head[..read].StartsWith("version https://git-lfs"u8);
    }
}
