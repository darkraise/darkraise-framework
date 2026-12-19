using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Heic;

// D13's floor over conformance/hevc: each D2 tool is used by a commit-gate stream that decodes, each D11 violation
// and D2 refusal has a stream, and the corpus stays under its byte cap. Only cases.json and source.json are read, so
// the test needs no LFS object.
public sealed class HevcCorpusFloorTests
{
    // D2's tools as cases.json counts them: patch 2's decision counts and what the headers switch on.
    private static readonly string[] Uses =
    [
        "pcm",
        "pcm-loop-filter-disabled",
        "bypass",
        "transform-skip",
        "sign-hiding",
        "intra-nxn",
        "cu-qp-delta",
        "chroma-qp-offset-pps",
        "chroma-qp-offset-slice",
        "scaling-list-default",
        "scaling-list-explicit",
        "scaling-list-prediction",
        "strong-intra-smoothing",
        "slices",
        "dependent-slices",
        "tiles",
        "tiles-explicit",
        "wavefront",
        "entry-points",
        "loop-filter-across-slices-off",
        "loop-filter-across-tiles-off",
        "deblocking",
        "strong-filter",
        "chroma-deblocking",
        "deblocking-pps-offsets",
        "deblocking-slice-override",
        "deblocking-disabled-pps",
        "deblocking-disabled-slice",
        "sao-band",
        "sao-edge",
        "conformance-window",
        "depth-luma-8",
        "depth-luma-10",
        "depth-chroma-8",
        "depth-chroma-10",
        "depth-mixed",
        "layout-420",
        "layout-400",
        "ctb-16",
        "ctb-32",
        "ctb-64",
    ];

    // D11's value ranges and counts, by the header element a malformed stream rewrites (HM's trace names).
    private static readonly string[] RewrittenElements =
    [
        "sps_seq_parameter_set_id",
        "pps_pic_parameter_set_id",
        "pps_seq_parameter_set_id",
        "slice_pic_parameter_set_id",
        "num_short_term_ref_pic_sets",
        "pic_width_in_luma_samples",
        "bit_depth_luma_minus8",
        "log2_max_pic_order_cnt_lsb_minus4",
        "log2_min_luma_coding_block_size_minus3",
        "log2_diff_max_min_luma_coding_block_size",
        "log2_min_luma_transform_block_size_minus2",
        "log2_diff_max_min_luma_transform_block_size",
        "max_transform_hierarchy_depth_intra",
        "pcm_sample_bit_depth_luma_minus1",
        "log2_min_pcm_luma_coding_block_size_minus3",
        "log2_diff_max_min_pcm_luma_coding_block_size",
        "conformance_window_flag",
        "scaling_list_delta_coef",
        "scaling_list_dc_coef_minus8",
        "scaling_list_pred_matrix_id_delta",
        "init_qp_minus26",
        "pps_cb_qp_offset",
        "pps_cr_qp_offset",
        "pps_beta_offset_div2",
        "pps_tc_offset_div2",
        "log2_parallel_merge_level_minus2",
        "num_tile_columns_minus1",
        "column_width_minus1",
        "slice_type",
        "slice_qp_delta",
        "slice_beta_offset_div2",
        "slice_tc_offset_div2",
        "slice_segment_address",
        "num_entry_point_offsets",
        "offset_len_minus1",
        "entry_point_offset_minus1",
        "payload_size",
    ];

    private static readonly string[] SliceDataFaults = ["early-end", "qp-delta", "escape-prefix", "coeff-range"];

    private static readonly string[] Stages = ["nal", "sps", "pps", "sei", "slice-header", "slice-data"];

    // D2's refusals: formats HM writes, and extension flags rewritten into a Main stream.
    private static readonly string[] UnsupportedClasses = ["layout-422", "layout-444", "depth-12", "range-extension"];

    private static readonly string[] UnsupportedExtensions =
    [
        "unsupported-multilayer",
        "unsupported-3d",
        "unsupported-scc",
        "unsupported-pps-range-extension",
    ];

    // The tools the syntax trace must show (hevc-vectors/syntax-trace.json traces the rows marked "trace").
    private static readonly string[] TracedTools =
    [
        "pcm",
        "bypass",
        "transform-skip",
        "sao-band",
        "sao-edge",
        "cu-qp-delta",
        "sign-hiding",
        "slices",
    ];

    private static readonly string[] Groups = ["unfiltered", "filtered", "structure", "malformed", "unsupported"];

    [Fact]
    public void Each_tool_is_used_by_a_stream_that_decodes()
    {
        using var corpus = HevcCorpus.Load();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement row in corpus.Cases.Where(HevcCorpus.Decodes))
            used.UnionWith(HevcCorpus.Uses(row));
        string[] unused = Uses.Where(tool => !used.Contains(tool)).ToArray();
        Assert.True(unused.Length == 0, $"no decoding hevc case uses: {string.Join(", ", unused)}");
    }

    [Fact]
    public void Each_group_and_stage_has_a_case()
    {
        using var corpus = HevcCorpus.Load();
        var groups = corpus.Cases.Select(row => row.GetProperty("group").GetString()!).ToHashSet(StringComparer.Ordinal);
        Assert.All(Groups, group => Assert.Contains(group, groups));
        var stages = corpus
            .Cases.Where(row => !HevcCorpus.Decodes(row))
            .Select(row => row.GetProperty("expected").GetProperty("stage").GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        Assert.All(Stages, stage => Assert.Contains(stage, stages));
    }

    [Fact]
    public void Each_malformed_value_and_count_has_a_case()
    {
        using var corpus = HevcCorpus.Load();
        var rewritten = new HashSet<string>(StringComparer.Ordinal);
        var sliceData = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement row in corpus.Cases.Where(row => row.GetProperty("group").GetString() == "malformed"))
        {
            Assert.Equal("MalformedFileException", row.GetProperty("expected").GetProperty("exception").GetString());
            JsonElement fault = row.GetProperty("fault");
            if (fault.ValueKind == JsonValueKind.Array)
                foreach (JsonElement edit in fault.EnumerateArray())
                    rewritten.Add(edit.GetProperty("name").GetString()!);
            else if (fault.TryGetProperty("malformedSliceData", out JsonElement kind))
                sliceData.Add(kind.GetString()!);
        }
        string[] missing = RewrittenElements.Where(name => !rewritten.Contains(name)).ToArray();
        Assert.True(missing.Length == 0, $"no malformed hevc case rewrites: {string.Join(", ", missing)}");
        Assert.All(SliceDataFaults, kind => Assert.Contains(kind, sliceData));
    }

    [Fact]
    public void Each_refused_format_has_a_case()
    {
        using var corpus = HevcCorpus.Load();
        JsonElement[] unsupported = corpus.Cases.Where(row => row.GetProperty("group").GetString() == "unsupported").ToArray();
        Assert.All(
            unsupported,
            row => Assert.Equal("UnsupportedFormatException", row.GetProperty("expected").GetProperty("exception").GetString())
        );
        var classes = unsupported.SelectMany(HevcCorpus.Classes).ToHashSet(StringComparer.Ordinal);
        Assert.All(UnsupportedClasses, name => Assert.Contains(name, classes));
        var ids = unsupported.Select(row => row.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        Assert.All(UnsupportedExtensions, id => Assert.Contains(id, ids));
    }

    [Fact]
    public void Traced_streams_cover_the_chosen_tools()
    {
        using var corpus = HevcCorpus.Load();
        JsonElement[] traced = corpus.Cases.Where(row => row.TryGetProperty("trace", out _)).ToArray();
        Assert.All(traced, row => Assert.True(HevcCorpus.Decodes(row) && row.GetProperty("trace").GetInt32() > 0));
        var used = traced.SelectMany(HevcCorpus.Uses).ToHashSet(StringComparer.Ordinal);
        string[] missing = TracedTools.Where(tool => !used.Contains(tool)).ToArray();
        Assert.True(missing.Length == 0, $"no traced hevc case uses: {string.Join(", ", missing)}");
    }

    [Fact]
    public void Rows_are_complete()
    {
        using var corpus = HevcCorpus.Load();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonElement row in corpus.Cases)
        {
            string id = row.GetProperty("id").GetString()!;
            Assert.True(ids.Add(id), $"two hevc cases are named {id}");
            Assert.Equal($"cases/{id}.hevc", row.GetProperty("file").GetString());
            Assert.Equal(64, row.GetProperty("sha256").GetString()!.Length);
            Assert.True(row.GetProperty("bytes").GetInt64() > 0, $"hevc case {id} is empty");
            Assert.Contains(row.GetProperty("licence").GetString()!, corpus.Licences);
            if (!HevcCorpus.Decodes(row))
                continue;
            JsonElement pictures = row.GetProperty("pictures");
            Assert.Equal(row.GetProperty("expected").GetProperty("pictures").GetInt32(), pictures.GetArrayLength());
            foreach (JsonElement picture in pictures.EnumerateArray())
            {
                JsonElement hash = picture.GetProperty("hash");
                Assert.Equal("md5", hash.GetProperty("type").GetString());
                int planes = picture.GetProperty("layout").GetString() == "400" ? 1 : 3;
                Assert.Equal(planes + 1, hash.EnumerateObject().Count());
                Assert.Equal(planes + 2, picture.GetProperty("output").EnumerateObject().Count());
            }
        }
        foreach (JsonElement row in corpus.Cases.Where(row => row.TryGetProperty("base", out _)))
            Assert.Contains(row.GetProperty("base").GetString()!, ids);
    }

    [Fact]
    public void Corpus_stays_under_its_cap()
    {
        using var corpus = HevcCorpus.Load();
        long total = corpus.Cases.Sum(row => row.GetProperty("bytes").GetInt64());
        Assert.Equal(corpus.Source.GetProperty("bytes").GetInt64(), total);
        long cap = corpus.Source.GetProperty("byteCap").GetInt64();
        Assert.True(total <= cap, $"conformance/hevc is {total} bytes, above its {cap}-byte cap");
    }
}

/// <summary>The HEVC stream corpus <c>conformance/hevc</c>: its <c>source.json</c> and <c>cases.json</c> rows.</summary>
internal sealed class HevcCorpus : IDisposable
{
    private readonly JsonDocument _source;
    private readonly JsonDocument _cases;

    private HevcCorpus(string directory, JsonDocument source, JsonDocument cases)
    {
        Directory = directory;
        _source = source;
        _cases = cases;
    }

    public string Directory { get; }
    public JsonElement Source => _source.RootElement;
    public IEnumerable<JsonElement> Cases => _cases.RootElement.GetProperty("cases").EnumerateArray();
    public IEnumerable<string> Licences => Source.GetProperty("licences").EnumerateObject().Select(p => p.Name);

    public static HevcCorpus Load()
    {
        string directory = VerificationAssets.Path(Path.Combine("conformance", "hevc"));
        return new HevcCorpus(
            directory,
            JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "source.json"))),
            JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "cases.json")))
        );
    }

    public static bool Decodes(JsonElement row) => row.GetProperty("expected").GetProperty("outcome").GetString() == "decode";

    public static IEnumerable<string> Classes(JsonElement row) =>
        row.GetProperty("classes").EnumerateArray().Select(c => c.GetString()!);

    // The tools a row uses: the names of its non-zero use counts.
    public static IEnumerable<string> Uses(JsonElement row) =>
        row.TryGetProperty("uses", out JsonElement uses)
            ? uses.EnumerateObject().Where(use => use.Value.GetInt64() > 0).Select(use => use.Name)
            : [];

    public void Dispose()
    {
        _source.Dispose();
        _cases.Dispose();
    }
}
