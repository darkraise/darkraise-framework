using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.JpegXl;

// D15's floor over conformance/jpeg-xl and conformance/jpeg-xl-full: each feature the plan asks the corpus to cover
// has a case, the suite's 27 level-10 cases are all present, every row is complete and has an area a phase decodes,
// synthetic limits follow D16, and the commit set stays under its cap. Only cases.json, source.json and the commit
// set's own files are read: the nightly files are fetched by generate.py.
public sealed class JxlCorpusFloorTests
{
    private static readonly string[] SuiteCases =
    [
        "alpha_nonpremultiplied",
        "alpha_premultiplied",
        "alpha_triangles",
        "animation_icos4d",
        "animation_newtons_cradle",
        "animation_spline",
        "bench_oriented_brg",
        "bicycles",
        "bike",
        "blendmodes",
        "cafe",
        "cmyk_layers",
        "delta_palette",
        "grayscale",
        "grayscale_jpeg",
        "grayscale_public_university",
        "lossless_pfm",
        "lz77_flower",
        "mul_no_extra_channels",
        "noise",
        "opsin_inverse",
        "patches",
        "patches_lossless",
        "progressive",
        "spot",
        "sunset_logo",
        "upsampling",
    ];

    private static readonly string[] Encodings =
    [
        "srgb",
        "display-p3",
        "rec2020",
        "custom",
        "linear",
        "gamma",
        "dci",
        "709",
        "pq",
        "hlg",
    ];

    // D15's generated features besides the encodings: HDR depths, sample types, channels, orientations, containers,
    // frames and filters, and the jbrd-* JPEG structures.
    private static readonly string[] Features =
    [
        "pq-10",
        "pq-12",
        "pq-16",
        "hlg-10",
        "hlg-12",
        "hlg-16",
        "float16",
        "float32",
        "depth",
        "thermal",
        "orientation-1",
        "orientation-2",
        "orientation-3",
        "orientation-4",
        "orientation-5",
        "orientation-6",
        "orientation-7",
        "orientation-8",
        "jxlp",
        "brob",
        "lf-frame",
        "modular-ycbcr",
        "upsampling-2",
        "upsampling-4",
        "upsampling-8",
        "crop-empty-canvas",
        "vardct-no-filters",
        "jbrd-baseline",
        "jbrd-progressive",
        "jbrd-restarts",
        "jbrd-444",
        "jbrd-422",
        "jbrd-420",
        "jbrd-grayscale",
        "jbrd-app",
        "jbrd-com",
        "jbrd-icc",
        "jbrd-icc-enumerated",
        "jbrd-exif",
        "jbrd-tail",
    ];

    private static readonly string[] MetadataKeys =
    [
        "intensity_target",
        "min_nits",
        "relative_to_max_display",
        "linear_below",
        "extra_channel_type",
        "bits_per_sample",
        "exp_bits_per_sample",
    ];

    private static IEnumerable<(JxlCorpus Corpus, JsonElement Row)> Rows =>
        JxlCorpus.Both.SelectMany(corpus => corpus.Cases.Select(row => (corpus, row)));

    [Fact]
    public void Each_feature_has_a_case()
    {
        var covered = Rows.SelectMany(entry => JxlCorpus.Features(entry.Row)).ToHashSet(StringComparer.Ordinal);
        string[] wanted = [.. Encodings.SelectMany(name => new[] { $"enc-{name}-lossless", $"enc-{name}-xyb" }), .. Features];
        string[] missing = wanted.Where(feature => !covered.Contains(feature)).ToArray();
        Assert.True(missing.Length == 0, $"no jpeg-xl case covers: {string.Join(", ", missing)}");
    }

    [Fact]
    public void Every_suite_case_is_in_the_nightly_set()
    {
        string[] suite = JxlCorpus
            .Nightly.Cases.Where(row => row.GetProperty("set").GetString() == "suite")
            .Select(JxlCorpus.Id)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(SuiteCases, suite);
        Assert.Equal(SuiteCases.Length, JxlCorpus.Nightly.Source.GetProperty("cases").GetInt32());
        Assert.All(JxlCorpus.Commit.Cases, row => Assert.NotEqual("suite", row.GetProperty("set").GetString()));
    }

    [Fact]
    public void Each_area_has_a_case()
    {
        foreach (string area in JxlCorpus.Areas)
            Assert.True(JxlCorpus.InArea(area).Any(), $"no jpeg-xl case has area {area}");
        Assert.Equal(JxlCorpus.Areas, JxlCorpus.Commit.Source.GetProperty("areas").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public void Rows_are_complete()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach ((JxlCorpus corpus, JsonElement row) in Rows)
        {
            string id = JxlCorpus.Id(row);
            Assert.True(ids.Add(id), $"two jpeg-xl cases are named {id}");
            Assert.Contains(row.GetProperty("area").GetString()!, JxlCorpus.Areas);
            if (row.TryGetProperty("pixelArea", out JsonElement pixels))
                Assert.Contains(pixels.GetString()!, JxlCorpus.Areas);
            Assert.NotEmpty(JxlCorpus.Features(row));
            Assert.False(string.IsNullOrEmpty(row.GetProperty("licence").GetString()), $"{id} has no licence");

            var names = row.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("name").GetString()!).ToList();
            Assert.Contains("input.jxl", names);
            Assert.Contains("reference_image.npy", names);
            Assert.Contains("reference.icc", names);
            foreach (JsonElement file in row.GetProperty("files").EnumerateArray())
            {
                Assert.Equal(64, file.GetProperty("sha256").GetString()!.Length);
                Assert.True(file.GetProperty("bytes").GetInt64() > 0, $"{id}/{file.GetProperty("name")} is empty");
                Assert.Equal(corpus.IsMaterialized, file.TryGetProperty("fetch", out _));
            }

            bool rebuilds = row.TryGetProperty("reconstructedJpeg", out JsonElement jpeg) && jpeg.GetBoolean();
            Assert.Equal(rebuilds, names.Contains("reconstructed.jpg"));
            Assert.Equal(rebuilds, row.TryGetProperty("pixelArea", out _));
            Assert.Equal(rebuilds, row.GetProperty("area").GetString() == "jbrd");
            bool originalIcc = row.TryGetProperty("originalIcc", out JsonElement icc) && icc.GetBoolean();
            Assert.Equal(originalIcc, names.Contains("original.icc"));

            JsonElement frames = row.GetProperty("frames");
            Assert.True(frames.GetArrayLength() > 0, $"{id} has no frames");
            foreach (JsonElement frame in frames.EnumerateArray())
            {
                Assert.True(frame.GetProperty("rms_error").GetDouble() >= 0);
                Assert.True(frame.GetProperty("peak_error").GetDouble() >= 0);
            }

            JsonElement metadata = row.GetProperty("metadata");
            Assert.Equal(
                MetadataKeys.Order(StringComparer.Ordinal),
                metadata.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)
            );
            int channels = metadata.GetProperty("extra_channel_type").GetArrayLength() + 1;
            Assert.Equal(channels, metadata.GetProperty("bits_per_sample").GetArrayLength());
            Assert.Equal(channels, metadata.GetProperty("exp_bits_per_sample").GetArrayLength());
        }
    }

    // D16: a synthetic lossless case matches exactly; a lossy one takes the tightest limit the suite states for its
    // mode, which source.json records with the case it comes from, unless the owner loosened a VarDCT row's area
    // (areaLimits).
    [Fact]
    public void Synthetic_limits_follow_the_suite()
    {
        JsonElement limits = JxlCorpus.Commit.Source.GetProperty("limits");
        Assert.Equal(limits.GetRawText(), JxlCorpus.Nightly.Source.GetProperty("limits").GetRawText());
        JsonElement areaLimits = JxlCorpus.Commit.Source.GetProperty("areaLimits");
        Assert.Equal(areaLimits.GetRawText(), JxlCorpus.Nightly.Source.GetProperty("areaLimits").GetRawText());
        var suite = JxlCorpus.Nightly.Cases.ToDictionary(JxlCorpus.Id);
        foreach (string mode in new[] { "vardct", "jpeg" })
        {
            JsonElement limit = limits.GetProperty(mode);
            JsonElement from = suite[limit.GetProperty("from").GetString()!];
            Assert.Equal(mode, from.GetProperty("mode").GetString());
            double rms = limit.GetProperty("rms_error").GetDouble();
            double peak = limit.GetProperty("peak_error").GetDouble();
            foreach (JsonElement row in suite.Values.Where(row => row.GetProperty("mode").GetString() == mode))
            foreach (JsonElement frame in row.GetProperty("frames").EnumerateArray())
            {
                Assert.True(
                    frame.GetProperty("rms_error").GetDouble() >= rms,
                    $"{JxlCorpus.Id(row)} is tighter than {mode}'s limit"
                );
                Assert.True(
                    frame.GetProperty("peak_error").GetDouble() >= peak,
                    $"{JxlCorpus.Id(row)} is tighter than {mode}'s limit"
                );
            }
        }

        foreach (JsonElement row in JxlCorpus.Commit.Cases)
        {
            string mode = row.GetProperty("mode").GetString()!;
            JsonElement limit = limits.GetProperty(mode);
            if (mode == "vardct" && areaLimits.TryGetProperty(row.GetProperty("area").GetString()!, out JsonElement area))
            {
                Assert.True(area.GetProperty("rms_error").GetDouble() >= limit.GetProperty("rms_error").GetDouble());
                Assert.True(area.GetProperty("peak_error").GetDouble() >= limit.GetProperty("peak_error").GetDouble());
                limit = area;
            }

            foreach (JsonElement frame in row.GetProperty("frames").EnumerateArray())
            {
                Assert.Equal(limit.GetProperty("rms_error").GetDouble(), frame.GetProperty("rms_error").GetDouble());
                Assert.Equal(limit.GetProperty("peak_error").GetDouble(), frame.GetProperty("peak_error").GetDouble());
            }
        }
    }

    [Fact]
    public void Commit_set_stays_under_its_cap()
    {
        JsonElement source = JxlCorpus.Commit.Source;
        long total = JxlCorpus
            .Commit.Cases.SelectMany(row => row.GetProperty("files").EnumerateArray())
            .Sum(f => f.GetProperty("bytes").GetInt64());
        Assert.Equal(source.GetProperty("bytes").GetInt64(), total);
        long cap = source.GetProperty("byteCap").GetInt64();
        Assert.True(total <= cap, $"conformance/jpeg-xl is {total} bytes, above its {cap}-byte cap");
    }

    // The commit set's files are its rows' bytes, and each reference holds a frame per row frame.
    [Fact]
    public void Commit_references_match_their_rows()
    {
        foreach (JsonElement row in JxlCorpus.Commit.Cases)
        {
            foreach (JsonElement file in row.GetProperty("files").EnumerateArray())
                Assert.NotNull(JxlCorpus.Commit.Read(row, file.GetProperty("name").GetString()!).Data);
            NpyArray reference = NpyReader.Read(JxlCorpus.Commit.Read(row, "reference_image.npy").Data!);
            Assert.Equal(4, reference.Shape.Count);
            Assert.Equal(row.GetProperty("frames").GetArrayLength(), reference.Shape[0]);
            int extra = row.GetProperty("metadata").GetProperty("extra_channel_type").GetArrayLength();
            Assert.Contains(reference.Shape[3] - extra, new[] { 1, 3 });
        }
    }
}
