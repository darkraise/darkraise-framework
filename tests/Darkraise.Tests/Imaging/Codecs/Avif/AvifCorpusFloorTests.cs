using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// D12's floor over the committed cases.json files: each case class it names has a case, each D3 tool is used by a
// commit-gate case, and the commit set stays under its byte cap. Only cases.json and source.json are read, so the
// test needs no LFS object.
public sealed class AvifCorpusFloorTests
{
    private static readonly string[] Tools =
    [
        "cfl",
        "filter-intra",
        "restoration-wiener",
        "restoration-sgrproj",
        "cdef",
        "delta-q",
        "delta-lf",
        "quantizer-matrix",
        "film-grain",
        "intrabc",
        "palette",
        "lossless",
        "sb128",
        "segmentation",
        "superres",
        "tiles",
        "tile-groups",
    ];

    private static readonly string[] Depths = ["depth-8", "depth-10", "depth-12"];

    // Each entry is the classes one avif-decode case must carry together.
    private static readonly string[][] AvifDecodeClasses =
    [
        ["layout", "layout-400"],
        ["layout", "layout-422"],
        ["layout", "layout-444"],
        ["palette", "layout-400"],
        ["palette", "layout-422"],
        ["palette", "layout-444"],
        ["alpha", "alpha-full"],
        ["alpha", "alpha-limited"],
        ["alpha", "alpha-premultiplied"],
        ["alpha", "alpha-depth-mismatch"],
        ["alpha", "alpha-inherits-transforms"],
        ["alpha", "alpha-other-transforms"],
        ["grid", "grid-alpha"],
        ["grid", "grid-overhang"],
        ["grid", "grid-repeated-dimg"],
        ["grid", "grid-shared-tile"],
        ["grid", "transform-on-tile"],
        ["iden"],
        ["iden", "transform-on-iden-source"],
        ["transform", "clap"],
        ["transform", "irot"],
        ["transform", "imir"],
        ["transform", "clap", "irot", "imir"],
        ["transform", "transform-wrong-order"],
        ["sequence", "brand-avis"],
        ["sequence", "brand-avif"],
        ["sequence", "brand-mif1"],
        ["sequence", "sequence-intra", "alpha"],
        ["sequence", "sequence-loop"],
        ["sequence", "sequence-inter"],
        ["malformed"],
        ["unsupported"],
        ["limit"],
        ["external"],
    ];

    // libavif's files D12 names, by case id.
    private static readonly string[] NamedFiles =
    [
        "libavif-sofa_grid1x5_420_reversed_dimg_order",
        "libavif-color_grid_alpha_nogrid",
        "libavif-abc_color_irot_alpha_NOirot",
        "libavif-clap_irot_imir_non_essential",
        "libavif-clop_irot_imor",
    ];

    private static readonly string[][] StreamClasses =
    [
        ["sequence", "layout-400"],
        ["sequence", "layout-420"],
        ["sequence", "layout-422"],
        ["sequence", "layout-444"],
        ["hidden-frame", "intra-only"],
        ["show-existing"],
        ["key-after-hidden"],
        ["frame-cap", "limit"],
        ["loop-filter-deltas"],
        ["segment-features"],
        ["item"],
    ];

    // D3's tools as cases.json counts them: blocks from libaom-inspect, frames from av1_headers.py.
    private static readonly string[] Uses =
    [
        "palette-luma",
        "palette-chroma",
        "intrabc",
        "cfl",
        "filter-intra",
        "skip",
        "delta-q",
        "delta-lf",
        "segment",
        "restoration-wiener",
        "restoration-sgrproj",
        "tx-all-zero",
        "tx-DCT_DCT",
        "tx-ADST_DCT",
        "tx-DCT_ADST",
        "tx-ADST_ADST",
        "tx-FLIPADST_DCT",
        "tx-DCT_FLIPADST",
        "tx-FLIPADST_FLIPADST",
        "tx-ADST_FLIPADST",
        "tx-FLIPADST_ADST",
        "tx-IDTX",
        "tx-V_DCT",
        "tx-H_DCT",
        "tx-V_ADST",
        "tx-H_ADST",
        "tx-V_FLIPADST",
        "tx-H_FLIPADST",
        "sb64",
        "sb128",
        "superres",
        "film-grain",
        "quantizer-matrix",
        "lossless",
        "tiles",
        "tile-groups",
        "cdef",
        "segmentation",
        "segment-feature-alt-q",
        "segment-feature-alt-lf",
        "delta-q-present",
        "delta-lf-present",
        "loop-filter-deltas",
        "screen-content",
        "key-frame",
        "intra-only",
        "hidden",
        "show-existing",
        "depth-8",
        "depth-10",
        "depth-12",
        "layout-400",
        "layout-420",
        "layout-422",
        "layout-444",
        "profile-0",
        "profile-1",
        "profile-2",
    ];

    [Fact]
    public void Each_avif_decode_class_has_a_case()
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        var classes = corpus.Cases.Select(AvifCorpus.Classes).ToArray();
        string[][] wanted =
        [
            .. Tools.SelectMany(tool => Depths.Select(depth => (string[])["tool", tool, depth])),
            .. ((string[])["layout-400", "layout-422", "layout-444"]).SelectMany(layout =>
                Depths.Select(depth => (string[])["layout", layout, depth])
            ),
            .. AvifDecodeClasses,
        ];
        string[] missing = wanted
            .Where(set => !classes.Any(c => set.All(c.Contains)))
            .Select(set => string.Join(" ", set))
            .ToArray();
        Assert.True(missing.Length == 0, $"avif-decode has no case of: {string.Join("; ", missing)}");

        var ids = corpus.Cases.Select(c => c.GetProperty("id").GetString()).ToHashSet(StringComparer.Ordinal);
        Assert.All(NamedFiles, id => Assert.Contains(id, ids));
    }

    [Fact]
    public void Each_av1_streams_class_has_a_case()
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        var classes = corpus.Cases.Select(AvifCorpus.Classes).ToArray();
        string[][] wanted = [.. Depths.Select(depth => (string[])["sequence", depth]), .. StreamClasses];
        string[] missing = wanted
            .Where(set => !classes.Any(c => set.All(c.Contains)))
            .Select(set => string.Join(" ", set))
            .ToArray();
        Assert.True(missing.Length == 0, $"av1-streams has no case of: {string.Join("; ", missing)}");
    }

    [Fact]
    public void Each_tool_is_used_by_a_commit_case()
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (string name in AvifCorpus.CommitCorpora)
        {
            using var corpus = AvifCorpus.Load(name);
            foreach (JsonElement row in corpus.Cases)
            {
                AddUses(row, used);
                if (row.TryGetProperty("payloads", out JsonElement payloads))
                    foreach (JsonElement payload in payloads.EnumerateArray())
                        AddUses(payload, used);
            }
        }
        string[] unused = Uses.Where(tool => !used.Contains(tool)).ToArray();
        Assert.True(unused.Length == 0, $"no commit-gate case uses: {string.Join(", ", unused)}");
    }

    [Fact]
    public void Commit_set_stays_under_its_caps()
    {
        using var decode = AvifCorpus.Load("avif-decode");
        long byteCap = decode.Source.GetProperty("byteCap").GetInt64();
        long fileCap = decode.Source.GetProperty("fileCap").GetInt64();
        long total = 0;
        foreach (string name in AvifCorpus.CommitCorpora)
        {
            using var corpus = AvifCorpus.Load(name);
            foreach (JsonElement row in corpus.Cases)
            {
                long bytes = row.GetProperty("bytes").GetInt64();
                total += bytes;
                if (AvifCorpus.Classes(row).Contains("external"))
                    Assert.True(bytes <= fileCap, $"{row.GetProperty("id")} is {bytes} bytes, above the {fileCap} cap");
            }
        }
        Assert.True(total <= byteCap, $"the commit set is {total} bytes, above the {byteCap} cap");
    }

    private static void AddUses(JsonElement holder, HashSet<string> used)
    {
        if (!holder.TryGetProperty("uses", out JsonElement uses))
            return;
        foreach (JsonProperty use in uses.EnumerateObject())
            if (use.Value.GetInt64() > 0)
                used.Add(use.Name);
    }
}

/// <summary>One AVIF decode corpus directory: its <c>source.json</c> and <c>cases.json</c> rows.</summary>
internal sealed class AvifCorpus : IDisposable
{
    public static readonly string[] CommitCorpora = ["avif-decode", "av1-streams"];

    private readonly JsonDocument _source;
    private readonly JsonDocument _cases;

    private AvifCorpus(string directory, JsonDocument source, JsonDocument cases)
    {
        Directory = directory;
        _source = source;
        _cases = cases;
    }

    public string Directory { get; }
    public JsonElement Source => _source.RootElement;
    public IEnumerable<JsonElement> Cases => _cases.RootElement.GetProperty("cases").EnumerateArray();

    public static AvifCorpus Load(string name)
    {
        string directory = VerificationAssets.Path(Path.Combine("conformance", name));
        return new AvifCorpus(
            directory,
            JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "source.json"))),
            JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "cases.json")))
        );
    }

    public static HashSet<string> Classes(JsonElement row) =>
        row.GetProperty("classes").EnumerateArray().Select(c => c.GetString()!).ToHashSet(StringComparer.Ordinal);

    public void Dispose()
    {
        _source.Dispose();
        _cases.Dispose();
    }
}
