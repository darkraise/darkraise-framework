using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Architectures;

public sealed class StoredModelTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-model-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("base", false, 48, 2, 4, 88)]
    [InlineData("markers", true, 40, 3, 2, 72)]
    public void Both_kinds_of_files_describe_the_same_network(
        string id,
        bool isSwish,
        int width,
        int encoders,
        int heads,
        int feedForward
    )
    {
        using StoredModel torch = MarianCorpus.Open(MarianCorpus.Folder(id, "")),
            floats = MarianCorpus.Open(MarianCorpus.Folder(id, "float32")),
            bytes = MarianCorpus.Open(MarianCorpus.Folder(id, "int8"));

        Assert.Equal(
            new TransformerSpec
            {
                Architecture = "marian",
                Width = width,
                Encoder = new StackSpec(encoders, heads, feedForward),
                Decoder = new StackSpec(2, heads, feedForward),
                Activation = isSwish ? Activation.Swish : Activation.Relu,
                Epsilon = 1e-5f,
                TokenRows = MarianCorpus.Model(id).GetProperty("outputSize").GetInt32(),
                EmbeddingScale = MathF.Sqrt(width),
                Positions = 128,
            },
            floats.Spec
        );
        Assert.Equal(floats.Spec, bytes.Spec);
        // The converter leaves out the last row.
        Assert.Equal(floats.Spec with { TokenRows = floats.Spec.TokenRows + 1 }, torch.Spec);

        Assert.Equal((encoders + 2, 128, false), (bytes.Info.LayerCount, bytes.Info.ContextLength, bytes.Info.HasChatTemplate));
        Assert.Equal(("int8", "marian", "I8Row, F32"), (bytes.Info.Name, bytes.Info.Architecture, bytes.Info.WeightTypes));
        Assert.Equal(floats.Info.Parameters, bytes.Info.Parameters);
    }

    [Fact]
    public void Positions_that_no_file_has_are_those_that_CTranslate2_has_stored()
    {
        using StoredModel torch = MarianCorpus.Open(MarianCorpus.Folder("markers", "")),
            floats = MarianCorpus.Open(MarianCorpus.Folder("markers", "float32"));

        float[] expected = Read(floats, "dec.position_embd.weight"),
            actual = Read(torch, "dec.position_embd.weight");

        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++)
            Assert.Equal(expected[i], actual[i], 1e-6f);
    }

    [Fact]
    public void Weights_that_a_file_ties_are_loaded_once()
    {
        using StoredModel model = MarianCorpus.Open(MarianCorpus.Folder("base", "int8"));

        WeightSet whole = model.Weights(WeightForm.AsStored, null),
            some = model.Weights(WeightForm.AsStored, [5, 2]);

        Assert.Equal(whole.Requests["enc.token_embd.weight"], whole.Requests["output.weight"]);
        Assert.Equal(new WeightRequest("output.weight", TensorType.I8Row, 2, 48), some.Requests["output.weight"]);
        Assert.Equal(new WeightRequest("output.bias", TensorType.F32, 1, 2), some.Requests["output.bias"]);
        Assert.Equal(whole.Sources.Count + 1, some.Sources.Count);

        IWeightSource table = SourceOf(whole, "enc.token_embd.weight"),
            chosen = SourceOf(some, "output.weight");
        byte[] row = new byte[48],
            rows = new byte[2 * 48];
        float[] scales = new float[2];
        table.ReadRows(2, row);
        chosen.ReadRows(0, rows);
        Assert.Equal(row, rows[48..]);
        table.ReadScales(2, scales.AsSpan(0, 1));
        chosen.ReadScales(1, scales.AsSpan(1));
        Assert.Equal(scales[0], scales[1]);
    }

    [Fact]
    public void Matrices_can_become_bytes_or_floats()
    {
        using StoredModel floats = MarianCorpus.Open(MarianCorpus.Folder("markers", "float32")),
            bytes = MarianCorpus.Open(MarianCorpus.Folder("markers", "int8"));
        const string name = "dec.blk.1.cross_attn_kv.weight";

        WeightSet made = floats.Weights(WeightForm.Bytes, null),
            stored = bytes.Weights(WeightForm.AsStored, null);
        Assert.Equal(stored.Requests[name], made.Requests[name]);
        Assert.Equal(TensorType.F32, made.Requests["dec.blk.1.attn_norm.weight"].Type);
        Assert.Equal(TensorType.F32, made.Requests["dec.position_embd.weight"].Type);
        byte[] expected = new byte[80 * 40],
            actual = new byte[80 * 40];
        SourceOf(stored, name).ReadRows(0, expected);
        SourceOf(made, name).ReadRows(0, actual);
        Assert.Equal(expected, actual);
        // The 40 columns are no whole number of blocks.
        Assert.Equal(made.Requests[name], floats.Weights(WeightForm.Blocks, null).Requests[name]);

        float[] exact = Read(floats, name),
            rounded = Read(bytes, name, WeightForm.Floats);
        for (int i = 0; i < exact.Length; i++)
            Assert.Equal(exact[i], rounded[i], exact.AsSpan(i / 40 * 40, 40).ToArray().Max(Math.Abs) / 127 * 0.51f);
    }

    [Theory]
    [InlineData(
        "model_type",
        "\"t5\"",
        "The model is a 't5'. Supported are 'bert', 'gemma3_text', 'hunyuan_v1_dense', 'llama', 'marian', 'mistral', 'qwen2', 'qwen3', 'qwen3_5_text', 'roberta' and 'xlm-roberta'."
    )]
    [InlineData("activation_function", "\"tanh\"", "The model has the activation 'tanh', which is not supported.")]
    [InlineData("normalize_before", "true", "The Marian model has norms before its layers, which is not supported.")]
    [InlineData("normalize_embedding", "true", "The Marian model has a norm after its embedding, which is not supported.")]
    [InlineData(
        "static_position_embeddings",
        "false",
        "The Marian model has positions that were learned, which is not supported."
    )]
    [InlineData("decoder_vocab_size", "77", "The Marian model has a vocabulary for each language, which is not supported.")]
    [InlineData(
        "decoder_start_token_id",
        "0",
        "The Marian model has a decoder that starts with a token of its vocabulary, which is not supported."
    )]
    public void A_setting_that_is_not_supported_is_named(string name, string value, string message)
    {
        WriteTorch(name, value);

        Assert.Equal(message, Assert.Throws<UnsupportedFormatException>(OpenFolder).Message);
    }

    [Theory]
    [InlineData("model_type", "3", "The config.json of the model has no model_type.")]
    [InlineData("d_model", "null", "The config.json of the model has no d_model that is a whole number above zero.")]
    [InlineData("encoder_layers", "2.5", "The config.json of the model has no encoder_layers that is a whole number above zero.")]
    [InlineData("encoder_layers", "3", "The model has no weight 'model.encoder.layers.2.self_attn.q_proj.weight'.")]
    [InlineData("scale_embedding", "4", "The config.json of the model has a scale_embedding that is neither true nor false.")]
    [InlineData("encoder_attention_heads", "5", "The model has 48 columns, which 5 heads cannot share.")]
    [InlineData(
        "decoder_ffn_dim",
        "87",
        "The weight 'model.decoder.layers.0.fc1.weight' of the model is [88, 48], but 'dec.blk.0.ffn_up.weight' of its network has 87 x 48."
    )]
    [InlineData(
        "max_position_embeddings",
        "129",
        "The weight 'model.encoder.embed_positions.weight' of the model is [128, 48], but 'enc.position_embd.weight' of its network has 129 x 48."
    )]
    public void A_setting_that_cannot_be_is_named(string name, string value, string message)
    {
        WriteTorch(name, value);

        Assert.Equal(message, Assert.Throws<MalformedFileException>(ReadFolder).Message);
    }

    [Theory]
    [InlineData("encoder_layers", "513")]
    [InlineData("d_model", "65537")]
    [InlineData("vocab_size", "1e300")]
    public void A_size_over_a_limit_is_refused(string name, string value)
    {
        WriteTorch(name, value);

        Assert.Throws<InferenceLimitExceededException>(ReadFolder);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"model_type\": \"marian\"")]
    [InlineData("{\"model_type\": \"\\ud800\"}")]
    public void A_damaged_config_is_refused(string json)
    {
        WriteTorch(null, null);
        File.WriteAllText(Path.Combine(_folder, "config.json"), json);

        Assert.Throws<MalformedFileException>(OpenFolder);
    }

    [Fact]
    public void A_model_of_transformers_needs_its_config()
    {
        WriteTorch(null, null);
        File.Delete(Path.Combine(_folder, "config.json"));

        Assert.Contains("config.json", Assert.Throws<FileNotFoundException>(OpenFolder).Message);
    }

    [Fact]
    public void A_model_of_CTranslate2_needs_no_config()
    {
        new TinyCt2Model().Write(_folder);

        using StoredModel model = MarianCorpus.Open(_folder);

        Assert.Equal((1, 2, 6), (model.Spec.Encoder!.Layers, model.Spec.Decoder!.Heads, model.Spec.Decoder.FeedForward));
        Assert.Equal((2f, 1e-5f), (model.Spec.EmbeddingScale, model.Spec.Epsilon));
        Assert.Equal(TinyCt2Model.Tokens, model.Spec.TokenRows);
        Assert.NotEmpty(model.Weights(WeightForm.AsStored, null).Sources);
    }

    [Fact]
    public void A_scale_of_one_is_a_number_and_a_flag_means_the_root_of_the_width()
    {
        Assert.Equal(1, ReadScale((model, name) => model.SetNumber(name, 1)));
        Assert.Equal(MathF.Sqrt(TinyCt2Model.Width), ReadScale((model, name) => model.SetFlag(name, true)));
        Assert.Equal(1, ReadScale((model, name) => model.SetFlag(name, false)));

        float ReadScale(Action<TinyCt2Model, string> set)
        {
            TinyCt2Model model = new();
            set(model, "encoder/scale_embeddings");
            set(model, "decoder/scale_embeddings");
            model.Write(_folder);
            using StoredModel stored = MarianCorpus.Open(_folder);
            return stored.Spec.EmbeddingScale;
        }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("true", false)]
    [InlineData("false", true)]
    public void A_matrix_for_the_output_alone_is_used_when_it_is_not_tied(string? isTied, bool isUsed)
    {
        WriteTorch(isTied is null ? null : "tie_word_embeddings", isTied);
        List<(string, string, int[], byte[])> weights = [];
        int rows,
            columns;
        using (ModelFolder folder = ModelFolder.Open(_folder, InferenceLimits.Default, TestContext.Current.CancellationToken))
        {
            foreach ((string name, WeightEntry entry) in folder.Weights.Weights.Where(weight => weight.Value.Length > 0))
            {
                Assert.Equal(TensorType.F32, entry.Type);
                weights.Add((name, "F32", [.. entry.Shape], folder.Weights.Slice(entry, 0, (int)entry.Length).ToArray()));
            }

            IReadOnlyList<int> table = folder.Weights.Weights["model.shared.weight"].Shape;
            (rows, columns) = (table[0], table[1]);
        }

        weights.RemoveAll(weight => weight.Item1 == "lm_head.weight");
        float[] own = [.. Enumerable.Range(0, rows * columns).Select(i => (float)i)];
        weights.Add(("lm_head.weight", "F32", [rows, columns], Ct2File.Floats(own)));
        File.Delete(Path.Combine(_folder, "pytorch_model.bin"));
        File.WriteAllBytes(Path.Combine(_folder, "model.safetensors"), SafetensorsFile.Write([.. weights]));

        using StoredModel model = MarianCorpus.Open(_folder);

        float[] output = Read(model, "output.weight"),
            tokens = Read(model, "dec.token_embd.weight");
        Assert.Equal(isUsed ? own : tokens, output);
        Assert.NotEqual(own, tokens);
    }

    [Fact]
    public void An_output_that_is_not_there_is_the_token_table()
    {
        WriteTorch("tie_word_embeddings", "false");

        using StoredModel model = MarianCorpus.Open(_folder);

        Assert.Equal(Read(model, "dec.token_embd.weight"), Read(model, "output.weight"));
    }

    [Theory]
    [InlineData(
        "encoder/pre_norm",
        1,
        "The encoder and the decoder of the CTranslate2 model differ in 'pre_norm', which is not supported."
    )]
    [InlineData("decoder/alibi", 1, "The CTranslate2 model has the setting 'decoder/alibi' = 1, which is not supported.")]
    [InlineData(
        "decoder/start_from_zero_embedding",
        0,
        "The Marian model has a decoder that starts with a token of its vocabulary, which is not supported."
    )]
    public void A_setting_of_CTranslate2_that_is_not_supported_is_named(string name, float value, string message)
    {
        TinyCt2Model model = new();
        model.SetNumber(name, value);
        model.Write(_folder);

        Assert.Equal(message, Assert.Throws<UnsupportedFormatException>(OpenFolder).Message);
    }

    [Fact]
    public void A_file_of_CTranslate2_for_another_network_is_refused()
    {
        TinyCt2Model more = new();
        more.Set("decoder/layer_norm/gamma", TinyCt2Model.Width);
        more.Write(_folder);
        Assert.Contains("'decoder/layer_norm/gamma'", Assert.Throws<UnsupportedFormatException>(OpenFolder).Message);

        TinyCt2Model less = new();
        less.Remove("decoder/layer_0/attention/linear_2/bias");
        less.Write(_folder);
        Assert.Contains("'decoder/layer_0/attention/linear_2/bias'", Assert.Throws<MalformedFileException>(ReadFolder).Message);

        TinyCt2Model empty = new();
        empty.Remove("encoder/layer_0/self_attention/linear_0/weight");
        empty.Write(_folder);
        Assert.Contains("encoder_layers", Assert.Throws<MalformedFileException>(OpenFolder).Message);
    }

    private void OpenFolder() => MarianCorpus.Open(_folder).Dispose();

    private void ReadFolder()
    {
        using StoredModel model = MarianCorpus.Open(_folder);
        model.Weights(WeightForm.AsStored, null);
    }

    private void WriteTorch(string? setting, string? value)
    {
        string source = MarianCorpus.Folder("base", "");
        File.Copy(Path.Combine(source, "pytorch_model.bin"), Path.Combine(_folder, "pytorch_model.bin"));
        JsonObject config = JsonNode.Parse(File.ReadAllBytes(Path.Combine(source, "config.json")))!.AsObject();
        if (setting is not null)
            config[setting] = JsonNode.Parse(value!);
        using FileStream file = File.Create(Path.Combine(_folder, "config.json"));
        using Utf8JsonWriter writer = new(file);
        config.WriteTo(writer);
    }

    private static IWeightSource SourceOf(WeightSet weights, string name) =>
        weights.Sources.Single(weight => weight.Request == weights.Requests[name]).Source;

    private static float[] Read(StoredModel model, string name, WeightForm form = WeightForm.AsStored)
    {
        WeightSet weights = model.Weights(form, null);
        WeightRequest request = weights.Requests[name];
        Assert.Equal(TensorType.F32, request.Type);
        byte[] bytes = new byte[request.Bytes];
        SourceOf(weights, name).ReadRows(0, bytes);
        return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(bytes).ToArray();
    }
}
