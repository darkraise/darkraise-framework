using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Tiff;

// The floor of conformance/tiff (D16): a case for every row of D3, every compression of D6 to D9, every layout, each
// predictor of D7, each depth, each refusal of D15, D3 and D10, and the damage D2, D8 and D9 recover from. A group
// names what a case exercises; tiff_generate.py sets them.
public sealed class TiffCorpusFloorTests
{
    private static readonly string[] Decoded =
    [
        "d3-gray-1-8",
        "d3-rgb-1-8",
        "d3-cmyk-1-8",
        "d3-gray-9-16",
        "d3-rgb-9-16",
        "d3-cmyk-9-16",
        "d3-uint-17-32",
        "d3-signed",
        "d3-float16",
        "d3-float24",
        "d3-float32",
        "d3-palette",
        "d3-ycbcr",
        "d3-jpeg-ycbcr",
        "d3-jpeg-12",
        "d3-cielab-8",
        "d3-cielab-16",
        "d3-icclab-8",
        "d3-icclab-16",
        "d3-white-is-zero",
        "alpha-straight",
        "alpha-premultiplied",
        "alpha-unspecified",
        "alpha-dropped",
        "compression-none",
        "compression-packbits",
        "compression-lzw",
        "compression-lzw-old",
        "compression-deflate-8",
        "compression-deflate-32946",
        "compression-jpeg",
        "compression-ccitt-rle",
        "compression-g3-1d",
        "compression-g3-2d",
        "compression-g3-eol-aligned",
        "compression-g3-no-eol",
        "compression-g4",
        "layout-single-strip",
        "layout-strips",
        "layout-tiles",
        "layout-chunky",
        "layout-planar",
        "order-le",
        "order-be",
        "bigtiff",
        "multi-page",
        "fill-order-2",
        "predictor-2-8",
        "predictor-2-16",
        "predictor-2-32",
        "predictor-3-16",
        "predictor-3-24",
        "predictor-3-32",
        "predictor-ignored",
        "ycbcr-1x1",
        "ycbcr-1x2",
        "ycbcr-2x1",
        "ycbcr-2x2",
        "ycbcr-4x1",
        "ycbcr-4x2",
        "ycbcr-4x4",
        "ycbcr-1x4",
        "ycbcr-2x4",
        "derived-byte-counts",
        "orientation",
        "damage-fax-line",
        "damage-fax-cut",
        "damage-jpeg-last-strip",
        "damage-jpeg-small-frame",
        "damage-jpeg-cut",
        "damage-directory",
        .. Enumerable.Range(1, 32).Select(bits => $"depth-{bits}"),
    ];

    private static readonly string[] Refused =
    [
        .. new[]
        {
            "old-jpeg",
            "ccitt-rle-w",
            "thunderscan",
            "next",
            "pixarlog",
            "sgilog",
            "jbig",
            "jpeg2000",
            "lzma",
            "zstd",
            "webp",
            "lerc",
            "jpegxl",
        }.Select(name => $"refuse-compression-{name}"),
        .. new[] { "logl", "logluv", "itulab", "cfa", "linearraw" }.Select(name => $"refuse-photometric-{name}"),
        "refuse-64-bit",
        "refuse-complex-int",
        "refuse-complex-float",
        "refuse-inkset",
        "refuse-bits-per-channel",
        "refuse-float-cmyk",
        "refuse-planar-subsampled-ycbcr",
        "refuse-predictor",
        "refuse-jpeg-malformed",
        "refuse-cut-segment",
    ];

    private static readonly string[] SegmentCompressions =
    [
        "compression-none",
        "compression-packbits",
        "compression-lzw",
        "compression-deflate-8",
        "compression-deflate-32946",
        "compression-jpeg",
    ];

    private static readonly string[] FaxCompressions =
    [
        "compression-ccitt-rle",
        "compression-g3-1d",
        "compression-g3-2d",
        "compression-g4",
    ];

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => Load(TiffCorpus.Commit));

    private static ConformanceManifest Load(string set) => ConformanceManifest.Load(TiffCorpus.PathOf(set, "manifest.json"));

    private static bool Has(string outcome, params string[] groups) =>
        Manifest.Value.Cases.Any(c => c.Outcome == outcome && groups.All(g => c.Groups?.Contains(g) == true));

    [Fact]
    public void Every_decoded_class_has_a_case()
    {
        string[] missing = [.. Decoded.Where(group => !Has("decode", group))];
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_compression_has_a_case_in_every_layout()
    {
        string[][] pairs =
        [
            .. SegmentCompressions.SelectMany(compression =>
                new[] { "layout-strips", "layout-tiles" }.SelectMany(segments =>
                    new[] { "layout-chunky", "layout-planar" }.Select(planes => new[] { compression, segments, planes })
                )
            ),
            .. FaxCompressions.SelectMany(compression =>
                new[] { "layout-strips", "layout-tiles" }.Select(segments => new[] { compression, segments })
            ),
        ];
        Assert.Empty(pairs.Where(pair => !Has("decode", pair)).Select(pair => string.Join(" + ", pair)));
    }

    [Fact]
    public void Planar_YCbCr_has_a_case_in_JPEG_and_without_it()
    {
        Assert.True(Has("decode", "d3-ycbcr", "layout-planar", "ycbcr-1x1"));
        Assert.True(Has("decode", "d3-ycbcr", "layout-planar", "compression-jpeg"));
    }

    [Fact]
    public void Every_refusal_has_a_case()
    {
        string[] missing = [.. Refused.Where(group => !Has("refuse", group))];
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_decode_row_names_its_pixel_format_and_the_tolerance_is_zero()
    {
        ConformanceCase[] cases = [.. Manifest.Value.Cases, .. Load(TiffCorpus.Nightly).Cases];
        Assert.Empty(cases.Where(c => c.Outcome == "decode" && c.PixelFormat is null).Select(c => c.Id));
        var tolerances = ToleranceTable.Load(VerificationAssets.Path("tolerances.json"));
        var row = tolerances.For("conformance", "tiff", BitDepth.Sixteen);
        Assert.Equal((0d, 0d), (row.MaxPerChannelDelta, row.MeanDelta ?? 0d));
    }
}
