using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.Inference.Running;
using Darkraise.Tests.Inference.Encoders;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>Holds the language models against transformers, on the models of <c>tools/inference/golden.py</c>.</summary>
public sealed class DecoderFamilyTests : IDisposable
{
    private const float Tolerance = 1e-4f;
    private const int HunYuanContext = 262_144;

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-decoder-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    public static TheoryData<string, bool> Models =>
        new()
        {
            { "llama", false },
            { "llama", true },
            { "llama3", false },
            { "llama3", true },
            { "mistral", false },
            { "mistral", true },
            { "qwen2", false },
            { "qwen2", true },
            { "qwen3", false },
            { "qwen3", true },
            { "hunyuan", false },
            { "hunyuan", true },
            { "gemma3", false },
            { "gemma3-wrapped", false },
            { "gemma3-wrapped", true },
            { "qwen3_5", false },
            { "qwen3_5", true },
            { "qwen3_5-merged", true },
            { "qwen3_5-wrapped", false },
            { "qwen3_5-wrapped", true },
            { "qwen3_5-wrapped-merged", true },
        };

    [Theory]
    [MemberData(nameof(Models))]
    public void Every_network_gives_the_rows_of_the_reference(string id, bool isGguf)
    {
        JsonElement expected = DecoderCorpus.Model(id);
        JsonElement[] cases = [.. expected.List("cases")];
        using DecoderRunner model = new(DecoderCorpus.PathOf(id, isGguf));

        (float[][] Hidden, float[] Logits)[] results = model.Run([
            .. cases.Select((entry, slot) => new DecoderPiece(slot, 0, entry.Tokens())),
        ]);

        for (int i = 0; i < cases.Length; i++)
        {
            JsonElement[] hidden = [.. cases[i].List("hidden")];
            Assert.Equal(hidden.Length, results[i].Hidden.Length);
            for (int layer = 0; layer < hidden.Length; layer++)
                RequireNear(results[i].Hidden[layer], hidden[layer]);
            RequireNear(results[i].Logits, cases[i].GetProperty("logits"));
        }

        foreach (JsonElement control in expected.List("controls"))
        {
            (float[] wanted, int columns) = DecoderCorpus.Matrix(control.GetProperty("logits"));
            float distance = EncoderCorpus.Distance(results[0].Logits, wanted, columns);
            Assert.True(distance > 5 * Tolerance, $"{control.Text("term")} would not be noticed: {distance}");
        }
    }

    [Theory]
    [InlineData("llama3")]
    [InlineData("qwen3")]
    [InlineData("gemma3-wrapped")]
    [InlineData("qwen3_5-wrapped")]
    public void Pieces_of_a_sequence_give_what_all_of_it_gives(string id)
    {
        JsonElement[] cases = [.. DecoderCorpus.Model(id).List("cases")];
        int[] longer = cases[0].Tokens(),
            shorter = cases[1].Tokens();
        int half = longer.Length / 2;
        using DecoderRunner model = new(DecoderCorpus.PathOf(id, isGguf: true));

        List<float> ofLonger = [.. model.Run(new DecoderPiece(0, 0, longer[..half]))[0].Logits],
            ofShorter = [];
        for (int i = 0; i < Math.Max(half, shorter.Length); i++)
        {
            if (i >= half)
            {
                ofShorter.AddRange(model.Run(new DecoderPiece(2, i, [shorter[i]]))[0].Logits);
                continue;
            }

            DecoderPiece next = new(0, half + i, [longer[half + i]]);
            if (i < shorter.Length)
            {
                (float[][] Hidden, float[] Logits)[] both = model.Run(new DecoderPiece(2, i, [shorter[i]]), next);
                ofShorter.AddRange(both[0].Logits);
                ofLonger.AddRange(both[1].Logits);
            }
            else
            {
                ofLonger.AddRange(model.Run(next)[0].Logits);
            }
        }

        RequireNear([.. ofLonger], cases[0].GetProperty("logits"));
        RequireNear([.. ofShorter], cases[1].GetProperty("logits"));
    }

    [Theory]
    [MemberData(nameof(Models))]
    public void Rows_of_8_bits_and_a_cache_of_16_give_the_same_next_tokens(string id, bool isGguf)
    {
        using DecoderRunner model = new(DecoderCorpus.PathOf(id, isGguf), WeightForm.Bytes, TensorType.F16);
        JsonElement entry = DecoderCorpus.Model(id).List("cases").First();
        (float[] wanted, int columns) = DecoderCorpus.Matrix(entry.GetProperty("logits"));

        float[] actual = model.Run(new DecoderPiece(1, 0, entry.Tokens()))[0].Logits;

        int compared = 0;
        for (int row = 0; row < wanted.Length; row += columns)
        {
            float[] logits = wanted[row..(row + columns)];
            float[] ordered = [.. logits.OrderDescending()];
            // Between tokens that are nearly as likely the rounding decides.
            if (ordered[0] - ordered[1] <= 1)
                continue;
            compared++;
            Assert.Equal(Probabilities.IndexOfLargest(logits), Probabilities.IndexOfLargest(actual.AsSpan(row, columns)));
        }

        Assert.True(compared >= 5);
    }

    [Theory]
    [InlineData("llama", "llama", 12, nameof(HeadNorm.None), false, 128)]
    [InlineData("llama3", "llama", 12, nameof(HeadNorm.None), false, 128)]
    [InlineData("qwen2", "qwen2", 8, nameof(HeadNorm.None), true, 128)]
    [InlineData("qwen3", "qwen3", 12, nameof(HeadNorm.BeforeRotation), false, 128)]
    [InlineData("hunyuan", "hunyuan_v1_dense", 12, nameof(HeadNorm.AfterRotation), false, HunYuanContext)]
    public void Both_kinds_of_files_describe_the_same_network(
        string id,
        string architecture,
        int headWidth,
        string norm,
        bool hasBiases,
        int context
    )
    {
        using StoredModel folder = DecoderCorpus.Open(DecoderCorpus.PathOf(id, isGguf: false)),
            gguf = DecoderCorpus.Open(DecoderCorpus.PathOf(id, isGguf: true));

        LanguageSpec language = folder.Spec.Language!,
            other = gguf.Spec.Language!;
        Assert.Equal((2, headWidth, norm), (language.KeyValueHeads, language.HeadWidth, language.HeadNorm.ToString()));
        Assert.Equal(hasBiases, language.HasBiases);
        foreach ((LayerSpec layer, LayerSpec same) in language.Layers.Zip(other.Layers, (layer, same) => (layer, same)))
        {
            Assert.Equal((0, 0, headWidth / 2), (layer.Window, same.Window, layer.Frequencies.Count));
            for (int i = 0; i < layer.Frequencies.Count; i++)
                Assert.Equal(1, same.Frequencies[i] / layer.Frequencies[i], 1e-6f);
        }

        Assert.Equal((3, 3), (language.Layers.Count, other.Layers.Count));
        Assert.Equal(1 / MathF.Sqrt(headWidth), language.AttentionScale);
        Assert.Equal(folder.Spec with { Language = language with { Layers = other.Layers } }, gguf.Spec);

        Assert.Null(folder.Spec.Encoder);
        Assert.Equal(new StackSpec(3, 6, 64), folder.Spec.Decoder);
        Assert.Equal((48, 96, context), (folder.Spec.Width, folder.Spec.TokenRows, folder.Spec.Positions));
        Assert.Equal((Activation.Swish, 1e-5f, 1f), (folder.Spec.Activation, folder.Spec.Epsilon, folder.Spec.EmbeddingScale));
        Assert.Equal((architecture, 3, context), (gguf.Info.Architecture, gguf.Info.LayerCount, gguf.Info.ContextLength));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_token_table_that_is_the_output_too_is_loaded_once(bool isGguf)
    {
        using StoredModel tied = DecoderCorpus.Open(DecoderCorpus.PathOf("llama3", isGguf)),
            free = DecoderCorpus.Open(DecoderCorpus.PathOf("llama", isGguf));

        WeightSet one = tied.Weights(WeightForm.AsStored, outputTokens: null),
            two = free.Weights(WeightForm.AsStored, outputTokens: null);

        Assert.Equal(one.Requests["dec.token_embd.weight"], one.Requests["output.weight"]);
        Assert.Equal(TensorType.BF16, one.Requests["output.weight"].Type);
        Assert.Equal(new WeightRequest("output.weight", TensorType.F32, 96, 48), two.Requests["output.weight"]);
        Assert.Equal(one.Sources.Count + 1, two.Sources.Count);
    }

    [Fact]
    public void Nothing_but_language_models_is_taken_for_one()
    {
        using StoredModel language = DecoderCorpus.Open(DecoderCorpus.PathOf("qwen3", isGguf: false)),
            translator = MarianCorpus.Open(MarianCorpus.Folder("base", "int8"));

        language.RequireLanguage();
        translator.Require(head: null);
        foreach (HeadKind? head in new HeadKind?[] { null, HeadKind.Text })
        {
            Assert.Equal(
                "The model 'qwen3' continues texts. It is loaded with LanguageModel.",
                Assert.Throws<UnsupportedFormatException>(() => language.Require(head)).Message
            );
        }

        Assert.Contains("MarianTranslator", Assert.Throws<UnsupportedFormatException>(translator.RequireLanguage).Message);
    }

    [Theory]
    [InlineData("architectures", "[\"LlamaForSequenceClassification\"]", "The model is a 'LlamaForSequenceClassification'.")]
    [InlineData("attention_bias", "true", "biases in its attention")]
    [InlineData("mlp_bias", "true", "biases behind its attention")]
    [InlineData("hidden_act", "\"tanh\"", "the activation 'tanh'")]
    [InlineData("num_key_value_heads", "4", "6 heads, which cannot share 4 of keys")]
    [InlineData("num_key_value_heads", "3", "The weight 'model.layers.0.self_attn.k_proj.weight' of the model is [24, 48]")]
    [InlineData("head_dim", "11", "11 columns, which are no pairs")]
    [InlineData("head_dim", "65536", "65536 columns are allowed")]
    [InlineData("num_hidden_layers", "4", "no weight 'model.layers.3.self_attn.q_proj.weight'")]
    [InlineData("rope_theta", "0", "rotary positions that are no numbers")]
    [InlineData("rope_theta", "\"large\"", "rope_theta that is not a number")]
    [InlineData("partial_rotary_factor", "0.5", "heads that are turned in part")]
    [InlineData("rope_scaling", "{\"type\":\"linear\",\"factor\":2}", "rotary positions of the type 'linear'")]
    [InlineData("rope_scaling", "{\"factor\":4}", "rotary positions with a factor of no type")]
    [InlineData("rope_scaling", "{\"rope_type\":\"yarn\",\"factor\":4}", "rotary positions of the type 'yarn'")]
    [InlineData("rope_scaling", "{\"rope_type\":\"dynamic\",\"alpha\":2}", "rotary positions of the type 'dynamic'")]
    [InlineData("rope_scaling", "{\"rope_type\":\"llama3\",\"factor\":8}", "the type 'llama3' without a low_freq_factor")]
    [InlineData("rope_parameters", "{\"full_attention\":{\"rope_theta\":10}}", "positions that differ from layer to layer")]
    public void A_setting_that_does_not_fit_is_named(string name, string value, string message)
    {
        CopyWith("llama", (name, value));

        FileFormatException e = Assert.ThrowsAny<FileFormatException>(() => ReadWeights(_folder));

        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Settings_that_a_file_leaves_out_are_those_of_transformers()
    {
        CopyWith("llama", ("num_key_value_heads", "6"), ("head_dim", null), ("rms_norm_eps", null), ("rope_theta", null));

        using StoredModel model = DecoderCorpus.Open(_folder);

        LanguageSpec language = model.Spec.Language!;
        Assert.Equal((6, 8, 1e-6f), (language.KeyValueHeads, language.HeadWidth, model.Spec.Epsilon));
        Assert.Equal([1f, 0.1f, 0.01f, 0.001f], language.Layers[0].Frequencies);
    }

    [Theory]
    [InlineData("mistral", "{\"sliding_window\":64}", 64)]
    [InlineData("mistral", "{\"sliding_window\":4096}", 128)]
    [InlineData("qwen2", "{\"sliding_window\":64}", 128)]
    [InlineData("qwen2", "{\"sliding_window\":64,\"use_sliding_window\":true,\"max_window_layers\":2,\"layer_types\":null}", 64)]
    [InlineData("qwen2", "{\"sliding_window\":64,\"use_sliding_window\":true,\"max_window_layers\":3,\"layer_types\":null}", 128)]
    [InlineData(
        "qwen3",
        "{\"sliding_window\":64,\"use_sliding_window\":true,\"max_window_layers\":3,\"layer_types\":[\"full_attention\",\"sliding_attention\",\"full_attention\"]}",
        64
    )]
    [InlineData(
        "qwen3",
        "{\"sliding_window\":64,\"use_sliding_window\":true,\"max_window_layers\":0,\"layer_types\":[\"full_attention\",\"full_attention\",\"full_attention\"]}",
        128
    )]
    public void A_text_is_no_longer_than_the_window_of_a_token(string id, string settings, int expected)
    {
        CopyWith(id, [.. JsonNode.Parse(settings)!.AsObject().Select(entry => (entry.Key, entry.Value?.ToJsonString()))]);

        using StoredModel model = DecoderCorpus.Open(_folder);

        Assert.Equal(expected, model.Spec.Positions);
    }

    public static TheoryData<string, string, Action<List<byte[]>>> StrangeGgufs =>
        new()
        {
            { "no architecture", "does not say what its model is", items => items.RemoveAt(0) },
            {
                "another family",
                "is a 'gemma2'. Supported in this form are 'gemma-embedding', 'gemma3', 'hunyuan-dense', 'llama', 'qwen2', 'qwen3' and 'qwen35'.",
                items => items[0] = GgufFile.Item("general.architecture", "gemma2")
            },
            { "experts", "mixture of experts", items => items.Add(GgufFile.Item("llama.expert_count", 8)) },
            {
                "layers that differ",
                "layers that differ in 'llama.attention.head_count_kv'",
                items => items.Add(GgufFile.List("llama.attention.head_count_kv", GgufFile.U32, 2, [1, 0, 0, 0], [2, 0, 0, 0]))
            },
            {
                "values of another width",
                "a attention.value_length of 6",
                items => items.Add(GgufFile.Item("llama.attention.value_length", 6))
            },
            {
                "heads that are turned in part",
                "a rope.dimension_count of 2",
                items => items.Add(GgufFile.Item("llama.rope.dimension_count", 2))
            },
            {
                "a scale",
                "rotary positions of the type 'linear'",
                items => items.Add(GgufFile.Item("llama.rope.scaling.factor", GgufFile.Fp32, BitConverter.GetBytes(4f)))
            },
            {
                "another scale",
                "rotary positions of the type 'yarn'",
                items => items.Add(GgufFile.Item("llama.rope.scaling.type", "yarn"))
            },
            { "no width", "The GGUF model has no hidden_size", items => items.RemoveAt(1) },
        };

    [Theory]
    [MemberData(nameof(StrangeGgufs))]
    public void A_gguf_that_is_not_supported_is_named(string what, string message, Action<List<byte[]>> change)
    {
        Assert.NotEmpty(what);
        List<byte[]> items = PlainItems();
        change(items);

        FileFormatException e = Assert.ThrowsAny<FileFormatException>(() => DecoderCorpus.Open(WriteGguf(items)).Dispose());

        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void A_gguf_can_leave_out_what_follows_from_the_rest()
    {
        using StoredModel model = DecoderCorpus.Open(WriteGguf(PlainItems()));

        Assert.Equal((4, 8, 32), (model.Spec.Language!.HeadWidth, model.Spec.TokenRows, model.Spec.Positions));
        Assert.Equal(2, model.Spec.Language.KeyValueHeads);
        Assert.Equal([1f, 0.01f], model.Spec.Language.Layers[0].Frequencies);
    }

    [Fact]
    public void Divisors_of_another_count_are_refused()
    {
        string path = WriteGguf(PlainItems(), ("rope_freqs.weight", GgufFile.F32, [3], new byte[12]));
        Assert.Contains("3 divisors", Assert.Throws<MalformedFileException>(() => DecoderCorpus.Open(path)).Message);

        // Nothing can be divided by zero.
        path = WriteGguf(PlainItems(), ("rope_freqs.weight", GgufFile.F32, [2], new byte[8]));
        Assert.Contains("no numbers", Assert.Throws<MalformedFileException>(() => DecoderCorpus.Open(path)).Message);
    }

    [Fact]
    public void Rows_in_another_order_are_put_back()
    {
        NameMap names = new(
            new Dictionary<string, string[]> { ["dec.blk.N.attn_q.weight"] = ["q"], ["dec.blk.N.attn_v.weight"] = ["v"] },
            new Dictionary<string, RowChoice> { ["dec.blk.N.attn_q.weight"] = RowChoice.Paired(12, heads: 2) }
        );

        RowChoice paired = names.RowsOf("dec.blk.11.attn_q.weight")!;
        Assert.Equal(12, paired.Stored);
        Assert.Equal([0, 2, 4, 1, 3, 5, 6, 8, 10, 7, 9, 11], paired.Rows);
        Assert.Null(names.RowsOf("dec.blk.11.attn_v.weight"));

        RowChoice first = RowChoice.HalfOfHeads(heads: 2, ofHead: 3, isSecond: false),
            second = RowChoice.HalfOfHeads(heads: 2, ofHead: 3, isSecond: true),
            part = RowChoice.Part(stored: 7, first: 4, count: 3);
        Assert.Equal((12, 12, 7), (first.Stored, second.Stored, part.Stored));
        Assert.Equal([0, 1, 2, 6, 7, 8], first.Rows);
        Assert.Equal([3, 4, 5, 9, 10, 11], second.Rows);
        Assert.Equal([4, 5, 6], part.Rows);
    }

    // Two heads of four columns.
    private static List<byte[]> PlainItems() =>
        [
            GgufFile.Item("general.architecture", "llama"),
            GgufFile.Item("llama.embedding_length", 8),
            GgufFile.Item("llama.feed_forward_length", 8),
            GgufFile.Item("llama.block_count", 1),
            GgufFile.Item("llama.attention.head_count", 2),
            GgufFile.Item("llama.context_length", 32),
        ];

    private string WriteGguf(List<byte[]> items, params (string Name, uint Type, ulong[] Sizes, byte[] Data)[] weights)
    {
        string path = Path.Combine(_folder, "model.gguf");
        File.WriteAllBytes(
            path,
            GgufFile.Write([.. items], [("token_embd.weight", GgufFile.F32, [8, 8], new byte[256]), .. weights])
        );
        return path;
    }

    private void CopyWith(string id, params (string Name, string? Value)[] settings)
    {
        string source = DecoderCorpus.PathOf(id, isGguf: false);
        File.Copy(Path.Combine(source, "model.safetensors"), Path.Combine(_folder, "model.safetensors"));
        JsonObject config = JsonNode.Parse(File.ReadAllBytes(Path.Combine(source, "config.json")))!.AsObject();
        foreach ((string name, string? value) in settings)
        {
            config.Remove(name);
            if (value is not null)
                config[name] = JsonNode.Parse(value);
        }

        File.WriteAllText(Path.Combine(_folder, "config.json"), config.ToJsonString());
    }

    private static void ReadWeights(string path)
    {
        using StoredModel model = DecoderCorpus.Open(path);
        model.Weights(WeightForm.AsStored, outputTokens: null);
    }

    private static void RequireNear(float[] actual, JsonElement expected)
    {
        (float[] wanted, int columns) = DecoderCorpus.Matrix(expected);
        Assert.InRange(EncoderCorpus.Distance(actual, wanted, columns), 0, Tolerance);
    }
}
