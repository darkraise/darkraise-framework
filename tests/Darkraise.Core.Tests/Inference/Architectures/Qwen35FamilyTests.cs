using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>What the files of Qwen3.5 say about its layers, and what follows when they say nothing.</summary>
public sealed class Qwen35FamilyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-qwen35-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("qwen3_5", 2, 12, 6)]
    [InlineData("qwen3_5-wrapped", 4, 16, 4)]
    public void All_kinds_of_files_describe_the_same_network(string id, int valueHeads, int headWidth, int turned)
    {
        using StoredModel folder = DecoderCorpus.Open(DecoderCorpus.PathOf(id, isGguf: false)),
            separate = DecoderCorpus.Open(DecoderCorpus.PathOf(id, isGguf: true)),
            merged = DecoderCorpus.Open(DecoderCorpus.PathOf(id + "-merged", isGguf: true));

        foreach (StoredModel model in new[] { folder, separate, merged })
        {
            LanguageSpec language = model.Spec.Language!;
            Assert.Equal(
                (1, headWidth, HeadNorm.BeforeRotation),
                (language.KeyValueHeads, language.HeadWidth, language.HeadNorm)
            );
            Assert.Equal((true, false, false), (language.HasGate, language.NormsAfterParts, language.HasBiases));
            Assert.Equal(1 / MathF.Sqrt(headWidth), language.AttentionScale);
            HeadSharing sharing = model == folder ? HeadSharing.Neighbours : HeadSharing.Alternating;
            Assert.Equal(new RecurrentSpec(2, valueHeads, 8, 4, sharing), language.Recurrent);
            Assert.Equal(
                [LayerKind.Recurrent, LayerKind.Recurrent, LayerKind.Recurrent, LayerKind.Attention],
                language.Layers.Select(layer => layer.Kind)
            );
            Assert.Equal([0, 0, 0, turned / 2], language.Layers.Select(layer => layer.Frequencies.Count));
            for (int i = 0; i < turned / 2; i++)
                Assert.Equal(1, language.Layers[3].Frequencies[i] / Math.Pow(1e4, -2.0 * i / turned), 1e-6);
            Assert.Equal(new StackSpec(4, 3, 40), model.Spec.Decoder);
            Assert.Equal((32, 96, 128), (model.Spec.Width, model.Spec.TokenRows, model.Spec.Positions));
            Assert.Equal((Activation.Swish, 1e-5f), (model.Spec.Activation, model.Spec.Epsilon));
            Assert.Equal(("qwen3_5_text", 4), (model.Info.Architecture, model.Info.LayerCount));
            model.RequireLanguage();
        }
    }

    [Fact]
    public void What_a_file_leaves_out_is_that_of_transformers()
    {
        using StoredModel model = OpenFolder("""{"model_type":"qwen3_5","text_config":{}}""");

        LanguageSpec language = model.Spec.Language!;
        Assert.Equal((4, 256), (language.KeyValueHeads, language.HeadWidth));
        Assert.Equal(new RecurrentSpec(16, 32, 128, 4, HeadSharing.Neighbours), language.Recurrent);
        Assert.Equal(new StackSpec(32, 16, 12_288), model.Spec.Decoder);
        Assert.Equal((4096, 248_320, 32_768), (model.Spec.Width, model.Spec.TokenRows, model.Spec.Positions));
        Assert.Equal((Activation.Swish, 1e-6f), (model.Spec.Activation, model.Spec.Epsilon));
        Assert.Equal(
            Enumerable.Range(1, 32).Select(layer => layer % 4 == 0 ? 32 : 0),
            language.Layers.Select(layer => layer.Frequencies.Count)
        );
        Assert.Equal(Math.Pow(1e4, -1 / 32.0), language.Layers[3].Frequencies[1], 1e-6);
    }

    [Theory]
    [InlineData("layer_types", """["full_attention"]""", "has 4 layers and the kinds of 1")]
    [InlineData("layer_types", "[1,1,1,1]", "layer_types that is no list of texts")]
    [InlineData("layer_types", """["full_attention","full_attention","full_attention","mamba"]""", "a layer of the kind 'mamba'")]
    [InlineData(
        "layer_types",
        """["linear_attention","linear_attention","linear_attention","linear_attention"]""",
        "no layer with attention"
    )]
    [InlineData("full_attention_interval", "5", "no layer with attention")]
    [InlineData("full_attention_interval", "0", "full_attention_interval")]
    [InlineData("hidden_act", "\"tanh\"", "the activation 'tanh'")]
    [InlineData("attention_bias", "true", "biases in its attention")]
    [InlineData("head_dim", "6", "turns 1.5 of the 6 columns")]
    [InlineData("rope_parameters", """{"partial_rotary_factor":1.5}""", "turns 384 of the 256 columns")]
    [InlineData("rope_parameters", """{"partial_rotary_factor":0}""", "turns 0 of the 256 columns")]
    [InlineData("rope_parameters", """{"rope_type":"yarn","factor":4}""", "the type 'yarn'")]
    [InlineData("linear_conv_kernel_dim", "1", "look at one token alone")]
    [InlineData("linear_conv_kernel_dim", "17", "16 are allowed")]
    [InlineData("linear_num_value_heads", "24", "16 heads of keys and 24 of values")]
    [InlineData("linear_value_head_dim", "64", "heads of different widths")]
    [InlineData("linear_key_head_dim", "6", "heads of different widths")]
    [InlineData("linear_key_head_dim", "260", "256 are allowed")]
    [InlineData("linear_num_value_heads", "1600", "208896 columns")]
    [InlineData("linear_num_key_heads", "70000", "65536 are allowed")]
    public void A_setting_that_does_not_fit_is_named(string name, string value, string message)
    {
        JsonObject text = new() { ["num_hidden_layers"] = 4 };
        text[name] = JsonNode.Parse(value);
        JsonObject config = new() { ["model_type"] = "qwen3_5", ["text_config"] = text };

        Assert.Contains(
            message,
            Assert.ThrowsAny<FileFormatException>(() => OpenFolder(config.ToJsonString()).Dispose()).Message
        );
    }

    [Fact]
    public void A_convolution_has_a_row_for_each_channel()
    {
        string source = DecoderCorpus.PathOf("qwen3_5", isGguf: false);
        File.Copy(Path.Combine(source, "config.json"), Path.Combine(_folder, "config.json"));
        byte[] content = File.ReadAllBytes(Path.Combine(source, "model.safetensors"));
        int length = BitConverter.ToInt32(content);
        JsonObject header = JsonNode.Parse(content.AsSpan(8, length))!.AsObject();
        string name = header
            .First(entry => entry.Key.EndsWith("layers.0.linear_attn.conv1d.weight", StringComparison.Ordinal))
            .Key;
        JsonObject weight = header[name]!.AsObject();
        int rows = (int)weight["shape"]![0]!,
            start = (int)weight["data_offsets"]![0]!,
            bytes = (int)weight["data_offsets"]![1]! - start;
        header["unused"] = weight.DeepClone();
        weight["shape"]![0] = 2 * rows;
        weight["data_offsets"] = new JsonArray(content.Length - 8 - length, content.Length - 8 - length + 2 * bytes);
        File.WriteAllBytes(
            Path.Combine(_folder, "model.safetensors"),
            SafetensorsFile.Raw(header.ToJsonString(), [.. content[(8 + length)..], .. new byte[2 * bytes]])
        );
        using StoredModel model = DecoderCorpus.Open(_folder);

        Assert.Contains(
            $"The weight '{name}' of the model is [{2 * rows}, 1, 4]",
            Assert.Throws<MalformedFileException>(() => model.Weights(WeightForm.AsStored, outputTokens: null)).Message
        );
    }

    [Theory]
    [InlineData("""{"linear_key_head_dim":6,"linear_value_head_dim":6}""", "of 6 columns each")]
    [InlineData(
        """{"linear_key_head_dim":256,"linear_value_head_dim":256,"linear_num_key_heads":1,"linear_num_value_heads":250}""",
        null
    )]
    [InlineData(
        """{"linear_key_head_dim":256,"linear_value_head_dim":256,"linear_num_key_heads":1,"linear_num_value_heads":254}""",
        null
    )]
    [InlineData(
        """{"linear_key_head_dim":256,"linear_value_head_dim":256,"linear_num_key_heads":1,"linear_num_value_heads":255}""",
        "65792 columns"
    )]
    public void Recurrent_layers_have_limits(string settings, string? message)
    {
        string config = $$"""{"model_type":"qwen3_5","text_config":{{settings}}}""";
        if (message is null)
            OpenFolder(config).Dispose();
        else
            Assert.Contains(message, Assert.ThrowsAny<FileFormatException>(() => OpenFolder(config).Dispose()).Message);
    }

    [Fact]
    public void A_gguf_can_have_blocks_behind_its_layers()
    {
        byte[] extra = GgufFile.Item("qwen35.nextn_predict_layers", 2);
        using StoredModel counted = OpenGguf(6, extra),
            listed = OpenGguf(6, extra, Kinds(1, 0, 1, 0, 0, 0)),
            usual = OpenGguf(4);

        Assert.Equal([0, 0, 0, 1], counted.Spec.Language!.Layers.Select(layer => layer.Frequencies.Count));
        Assert.Equal([0, 1, 0, 1], listed.Spec.Language!.Layers.Select(layer => layer.Frequencies.Count));
        Assert.Equal([0, 0, 0, 1], usual.Spec.Language!.Layers.Select(layer => layer.Frequencies.Count));
        Assert.Equal(4, counted.Spec.Decoder!.Layers);
    }

    [Theory]
    [InlineData("the kinds of 4", 5u, 1u, new byte[] { 1, 1, 1, 0 })]
    [InlineData("num_hidden_layers", 4u, 4u, new byte[] { 1, 1, 1, 0 })]
    [InlineData("num_hidden_layers", 4u, 5u, new byte[] { 1, 1, 1, 0 })]
    [InlineData("num_hidden_layers", 4u, uint.MaxValue, new byte[] { 1, 1, 1, 0 })]
    public void Blocks_that_do_not_fit_are_named(string message, uint blocks, uint extra, byte[] kinds) =>
        Assert.Contains(
            message,
            Assert
                .Throws<MalformedFileException>(() =>
                    OpenGguf(blocks, GgufFile.Item("qwen35.nextn_predict_layers", extra), Kinds(kinds)).Dispose()
                )
                .Message
        );

    [Theory]
    [InlineData("qwen35.ssm.inner_size", 24, "heads of different widths")]
    [InlineData("qwen35.rope.dimension_count", 3, "turns 3 of the 8 columns")]
    [InlineData("qwen35.attention.value_length", 4, "a attention.value_length of 4")]
    public void A_size_of_a_gguf_that_does_not_fit_is_named(string key, uint value, string message) =>
        Assert.Contains(
            message,
            Assert.ThrowsAny<FileFormatException>(() => OpenGguf(4, GgufFile.Item(key, value)).Dispose()).Message
        );

    private static byte[] Kinds(params byte[] areRecurrent) =>
        GgufFile.List("qwen35.attention.recurrent_layers", GgufFile.Bool, (ulong)areRecurrent.Length, areRecurrent);

    private StoredModel OpenFolder(string config)
    {
        File.WriteAllText(Path.Combine(_folder, "config.json"), config);
        File.WriteAllBytes(
            Path.Combine(_folder, "model.safetensors"),
            SafetensorsFile.Write(("a", "F32", [1], BitConverter.GetBytes(1f)))
        );
        return DecoderCorpus.Open(_folder);
    }

    // The items that are given replace those of the same size.
    private StoredModel OpenGguf(uint blocks, params byte[][] others)
    {
        string path = Path.Combine(_folder, Path.GetRandomFileName() + ".gguf");
        Dictionary<string, byte[]> items = new()
        {
            ["qwen35.embedding_length"] = GgufFile.Item("qwen35.embedding_length", 8),
            ["qwen35.feed_forward_length"] = GgufFile.Item("qwen35.feed_forward_length", 8),
            ["qwen35.block_count"] = GgufFile.Item("qwen35.block_count", blocks),
            ["qwen35.attention.head_count"] = GgufFile.Item("qwen35.attention.head_count", 1),
            ["qwen35.attention.key_length"] = GgufFile.Item("qwen35.attention.key_length", 8),
            ["qwen35.attention.value_length"] = GgufFile.Item("qwen35.attention.value_length", 8),
            ["qwen35.context_length"] = GgufFile.Item("qwen35.context_length", 64),
            ["qwen35.rope.dimension_count"] = GgufFile.Item("qwen35.rope.dimension_count", 2),
            ["qwen35.ssm.conv_kernel"] = GgufFile.Item("qwen35.ssm.conv_kernel", 4),
            ["qwen35.ssm.state_size"] = GgufFile.Item("qwen35.ssm.state_size", 4),
            ["qwen35.ssm.group_count"] = GgufFile.Item("qwen35.ssm.group_count", 2),
            ["qwen35.ssm.time_step_rank"] = GgufFile.Item("qwen35.ssm.time_step_rank", 2),
            ["qwen35.ssm.inner_size"] = GgufFile.Item("qwen35.ssm.inner_size", 8),
        };
        foreach (byte[] other in others)
        {
            string name = System.Text.Encoding.ASCII.GetString(other, 8, other[0]);
            items[name] = other;
        }

        File.WriteAllBytes(
            path,
            GgufFile.Write(
                [GgufFile.Item("general.architecture", "qwen35"), .. items.Values],
                ("token_embd.weight", GgufFile.F32, [8, 1], new byte[32])
            )
        );
        return DecoderCorpus.Open(path);
    }
}
