using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>What the files of Gemma 3 say about its layers, and what follows when they say nothing.</summary>
public sealed class Gemma3FamilyTests : IDisposable
{
    // All settings for texts in Google's own file of the model with 4 billion weights.
    private const string OfGoogle =
        """{"hidden_size":2560,"intermediate_size":10240,"model_type":"gemma3_text","num_hidden_layers":34,"rope_scaling":{"factor":8.0,"rope_type":"linear"},"sliding_window":1024}""";

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-gemma-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Both_kinds_of_files_describe_the_same_network()
    {
        using StoredModel wrapped = DecoderCorpus.Open(DecoderCorpus.PathOf("gemma3-wrapped", isGguf: false)),
            gguf = DecoderCorpus.Open(DecoderCorpus.PathOf("gemma3-wrapped", isGguf: true)),
            flat = DecoderCorpus.Open(DecoderCorpus.PathOf("gemma3", isGguf: false));

        foreach (StoredModel model in new[] { wrapped, gguf, flat })
        {
            LanguageSpec language = model.Spec.Language!;
            Assert.Equal((2, 12, HeadNorm.BeforeRotation), (language.KeyValueHeads, language.HeadWidth, language.HeadNorm));
            Assert.Equal((true, false, false), (language.NormsAfterParts, language.SeesBothSides, language.HasBiases));
            Assert.Equal([6, 6, 6, 6, 6, 0, 6], language.Layers.Select(layer => layer.Window));
            foreach (LayerSpec layer in language.Layers)
            {
                for (int i = 0; i < 6; i++)
                {
                    double expected = layer.Window > 0 ? Math.Pow(1e4, -i / 6.0) : Math.Pow(1e6, -i / 6.0) / 8;
                    Assert.Equal(1, layer.Frequencies[i] / expected, 1e-6);
                }
            }

            Assert.Equal(new StackSpec(7, 6, 64), model.Spec.Decoder);
            Assert.Equal(
                (Activation.GeluTanh, MathF.Sqrt(48), 128),
                (model.Spec.Activation, model.Spec.EmbeddingScale, model.Spec.Positions)
            );
        }

        Assert.Equal(1 / MathF.Sqrt(12), wrapped.Spec.Language!.AttentionScale);
        Assert.Equal(1 / MathF.Sqrt(12), gguf.Spec.Language!.AttentionScale);
        Assert.Equal(1 / MathF.Sqrt(20), flat.Spec.Language!.AttentionScale);
    }

    [Fact]
    public void What_Google_leaves_out_is_that_of_transformers()
    {
        using StoredModel model = OpenFolder(Wrap(OfGoogle));

        LanguageSpec language = model.Spec.Language!;
        Assert.Equal((4, 256, 1f / 16), (language.KeyValueHeads, language.HeadWidth, language.AttentionScale));
        Assert.Equal(new StackSpec(34, 8, 10_240), model.Spec.Decoder);
        Assert.Equal((2560, 262_208, 131_072), (model.Spec.Width, model.Spec.TokenRows, model.Spec.Positions));
        Assert.Equal((Activation.GeluTanh, 1e-6f), (model.Spec.Activation, model.Spec.Epsilon));
        Assert.Equal(
            Enumerable.Range(1, 34).Select(layer => layer % 6 == 0 ? 0 : 1024),
            language.Layers.Select(layer => layer.Window)
        );
        Assert.Equal((1f / 8, 1f), (language.Layers[5].Frequencies[0], language.Layers[0].Frequencies[0]));
        Assert.Equal(Math.Pow(1e4, -1 / 128.0), language.Layers[0].Frequencies[1], 1e-6);
        Assert.Equal(Math.Pow(1e6, -1 / 128.0) / 8, language.Layers[5].Frequencies[1], 1e-6);
    }

    [Theory]
    [InlineData(62, 168)]
    [InlineData(48, 128)]
    public void A_gguf_tells_the_largest_model_by_its_layers(uint layers, int width)
    {
        using StoredModel model = OpenGguf(5376, layers, 32, 128);

        Assert.Equal(1 / MathF.Sqrt(width), model.Spec.Language!.AttentionScale);
        Assert.Equal(Activation.GeluTanh, model.Spec.Activation);
    }

    [Fact]
    public void The_layers_with_a_window_can_be_counted_or_listed()
    {
        const string key = "gemma3.attention.sliding_window_pattern";
        byte[] window = GgufFile.Item("gemma3.attention.sliding_window", 512),
            ofWindowed = GgufFile.Item("gemma3.rope.freq_base_swa", GgufFile.Fp32, BitConverter.GetBytes(100f));
        int[] expected = [512, 512, 0, 512, 512, 0, 512];
        using StoredModel counted = OpenGguf(8, 7, 2, 4, window, ofWindowed, GgufFile.Item(key, 3)),
            listed = OpenGguf(8, 7, 2, 4, window, ofWindowed, GgufFile.List(key, GgufFile.Bool, 7, [1, 1, 0, 1, 1, 0, 1])),
            usual = OpenGguf(8, 7, 2, 4, window),
            full = OpenGguf(8, 7, 2, 4, GgufFile.Item("gemma3.attention.sliding_window", 0));

        foreach (StoredModel model in new[] { counted, listed })
        {
            IReadOnlyList<LayerSpec> layers = model.Spec.Language!.Layers;
            Assert.Equal(expected, layers.Select(layer => layer.Window));
            Assert.Equal([1f, 0.1f], layers[0].Frequencies);
            Assert.Equal([1f, 0.001f], layers[2].Frequencies);
        }

        Assert.Equal([512, 512, 512, 512, 512, 0, 512], usual.Spec.Language!.Layers.Select(layer => layer.Window));
        Assert.All(full.Spec.Language!.Layers, layer => Assert.Equal((0, 0.001f), (layer.Window, layer.Frequencies[1])));
        Assert.Contains(
            "7 layers and the kinds of 6",
            Assert
                .Throws<MalformedFileException>(() =>
                    OpenGguf(8, 7, 2, 4, window, GgufFile.List(key, GgufFile.Bool, 6, [1, 1, 0, 1, 1, 0]))
                )
                .Message
        );
    }

    [Fact]
    public void A_scaling_beside_an_entry_for_each_kind_of_layer_is_for_the_full_ones()
    {
        string settings = With(
            OfGoogle,
            "rope_parameters",
            """{"full_attention":{"rope_type":"default","rope_theta":100},"sliding_attention":{"rope_type":"default","rope_theta":10}}"""
        );
        using StoredModel model = OpenFolder(Wrap(settings));

        IReadOnlyList<LayerSpec> layers = model.Spec.Language!.Layers;
        Assert.Equal((1f / 8, 1f), (layers[5].Frequencies[0], layers[0].Frequencies[0]));
        Assert.Equal(Math.Pow(100, -1 / 128.0) / 8, layers[5].Frequencies[1], 1e-6);
        Assert.Equal(Math.Pow(10, -1 / 128.0), layers[0].Frequencies[1], 1e-6);
    }

    [Fact]
    public void A_window_is_needed_only_by_a_layer_that_has_one()
    {
        string settings = With(OfGoogle, "sliding_window", "null");
        Assert.Contains("has no sliding_window", Assert.Throws<MalformedFileException>(() => OpenFolder(Wrap(settings))).Message);

        string kinds = $"[{string.Join(',', Enumerable.Repeat("\"full_attention\"", 34))}]";
        using StoredModel model = OpenFolder(Wrap(With(settings, "layer_types", kinds)));

        Assert.All(model.Spec.Language!.Layers, layer => Assert.Equal((0, 1f / 8), (layer.Window, layer.Frequencies[0])));
    }

    [Theory]
    [InlineData("final_logit_softcapping", "30", "a final_logit_softcapping")]
    [InlineData("attn_logit_softcapping", "50", "a attn_logit_softcapping")]
    [InlineData("hidden_activation", "\"tanh\"", "the activation 'tanh'")]
    [InlineData("layer_types", "[\"full_attention\"]", "has 34 layers and the kinds of 1")]
    [InlineData("layer_types", "[\"full_attention\",null]", "layer_types that is no list of texts")]
    [InlineData("layer_types", "[0,0]", "layer_types that is no list of texts")]
    [InlineData("layer_types", "{\"0\":1}", "layer_types that is no list of texts")]
    [InlineData("sliding_window", "0", "sliding_window")]
    [InlineData("sliding_window", "[512]", "sliding_window")]
    [InlineData("sliding_window_pattern", "0", "sliding_window_pattern")]
    [InlineData("query_pre_attn_scalar", "0", "query_pre_attn_scalar")]
    [InlineData("rope_scaling", "{\"type\":\"linear\"}", "the type 'linear' without a factor")]
    [InlineData("rope_scaling", "{\"type\":\"linear\",\"factor\":0}", "factor")]
    [InlineData("rope_scaling", "{\"rope_type\":\"yarn\",\"factor\":8}", "the type 'yarn'")]
    [InlineData("rope_scaling", "{\"rope_type\":\"linear\",\"factor\":8,\"extra\":{}}", "rotary positions for 'extra'")]
    [InlineData("rope_parameters", "{\"global\":{\"rope_type\":\"linear\",\"factor\":8}}", "rotary positions for 'global'")]
    [InlineData("rope_parameters", "{\"full_attention\":{\"rope_type\":{}}}", "an object in the entry of a layer")]
    public void A_setting_that_does_not_fit_is_named(string name, string value, string message) =>
        Assert.Contains(
            message,
            Assert.ThrowsAny<FileFormatException>(() => OpenFolder(Wrap(With(OfGoogle, name, value)))).Message
        );

    [Fact]
    public void Another_kind_of_layer_is_refused()
    {
        string kinds = $"[{string.Join(',', Enumerable.Repeat("\"chunked_attention\"", 34))}]";

        Assert.Contains(
            "a layer of the kind 'chunked_attention'",
            Assert.Throws<UnsupportedFormatException>(() => OpenFolder(Wrap(With(OfGoogle, "layer_types", kinds)))).Message
        );
    }

    [Fact]
    public void A_model_that_sees_what_follows_continues_no_text()
    {
        using StoredModel model = OpenFolder(Wrap(With(OfGoogle, "use_bidirectional_attention", "true")));

        Assert.True(model.Spec.Language!.SeesBothSides);
        Assert.Contains("cannot continue a text", Assert.Throws<UnsupportedFormatException>(model.RequireLanguage).Message);
    }

    [Fact]
    public void The_part_for_texts_has_to_be_there() =>
        Assert.Contains(
            "has no text_config",
            Assert.Throws<MalformedFileException>(() => OpenFolder("""{"model_type":"gemma3","text_config":7}""")).Message
        );

    [Fact]
    public void A_name_in_a_file_does_not_make_the_layers_differ()
    {
        using StoredModel model = OpenFolder(
            Wrap(With(OfGoogle, "rope_scaling", """{"rope_type":"linear","factor":8,"differ":true}"""))
        );

        Assert.Equal(1f / 8, model.Spec.Language!.Layers[5].Frequencies[0]);
    }

    private static string With(string settings, string name, string value)
    {
        JsonObject changed = JsonNode.Parse(settings)!.AsObject();
        changed[name] = JsonNode.Parse(value);
        return changed.ToJsonString();
    }

    private static string Wrap(string text) =>
        $$"""{"architectures":["Gemma3ForConditionalGeneration"],"model_type":"gemma3","text_config":{{text}}}""";

    private StoredModel OpenFolder(string config)
    {
        File.WriteAllText(Path.Combine(_folder, "config.json"), config);
        File.WriteAllBytes(
            Path.Combine(_folder, "model.safetensors"),
            SafetensorsFile.Write(("a", "F32", [1], BitConverter.GetBytes(1f)))
        );
        return DecoderCorpus.Open(_folder);
    }

    private StoredModel OpenGguf(uint width, uint layers, uint heads, uint headWidth, params byte[][] others)
    {
        string path = Path.Combine(_folder, Path.GetRandomFileName() + ".gguf");
        File.WriteAllBytes(
            path,
            GgufFile.Write(
                [
                    GgufFile.Item("general.architecture", "gemma3"),
                    GgufFile.Item("gemma3.embedding_length", width),
                    GgufFile.Item("gemma3.feed_forward_length", 8),
                    GgufFile.Item("gemma3.block_count", layers),
                    GgufFile.Item("gemma3.attention.head_count", heads),
                    GgufFile.Item("gemma3.attention.key_length", headWidth),
                    GgufFile.Item("gemma3.attention.value_length", headWidth),
                    GgufFile.Item("gemma3.context_length", 1024),
                    GgufFile.Item("gemma3.rope.freq_base", GgufFile.Fp32, BitConverter.GetBytes(1e6f)),
                    .. others,
                ],
                ("token_embd.weight", GgufFile.F32, [width, 1], new byte[4 * width])
            )
        );
        return DecoderCorpus.Open(path);
    }
}
