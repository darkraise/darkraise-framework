using System.Globalization;
using System.Runtime.InteropServices;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;

namespace Darkraise.Tests.Inference.Files;

/// <summary>
/// The tiny models of the corpus, which PyTorch and CTranslate2's converter wrote, and the published models when
/// <c>DARKRAISE_INFERENCE_MODELS</c> names the folder of <c>tools/inference/models.py</c>.
/// </summary>
public sealed class MarianFilesTests
{
    private const string Corpus = "tests/assets/verification/conformance/inference/cases/marian/";

    [Theory]
    [InlineData("base", 2, 2, true)]
    [InlineData("markers", 3, 2, false)]
    public void All_forms_of_a_model_give_the_same_tensors(string model, int encoders, int decoders, bool hasPositions)
    {
        using ModelFolder torch = Open(RepositoryFiles.Path(Corpus + model)),
            float32 = Open(RepositoryFiles.Path(Corpus + model + "/float32")),
            int8 = Open(RepositoryFiles.Path(Corpus + model + "/int8"));
        Assert.IsType<PyTorchContainer>(torch.Weights);
        IReadOnlyDictionary<string, WeightEntry> floats = float32.Weights.Weights,
            integers = int8.Weights.Weights;
        Assert.Equal(floats.Keys.Order(StringComparer.Ordinal), integers.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(
            Assert.IsType<Ct2Container>(float32.Weights).Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            Assert.IsType<Ct2Container>(int8.Weights).Attributes.OrderBy(pair => pair.Key, StringComparer.Ordinal)
        );

        HashSet<string> compared = [];
        foreach ((string name, string[] parts) in Names(encoders, decoders))
        {
            if (!hasPositions && name.EndsWith("encodings", StringComparison.Ordinal))
                continue;
            WeightEntry entry = floats[name];
            float[] expected = Floats(float32.Weights, entry);
            // The converter leaves out the last row of the vocabulary.
            float[] actual =
            [
                .. parts.SelectMany(part => Floats(torch.Weights, torch.Weights.Weights[part])).Take(expected.Length),
            ];
            Assert.True(expected.AsSpan().SequenceEqual(actual), $"{name} differs between model.bin and pytorch_model.bin");

            WeightEntry quantized = integers[name];
            Assert.Equal(entry.Shape, quantized.Shape);
            if (quantized.Type == TensorType.I8Row)
                RequireRounded(name, expected, int8.Weights, quantized);
            else
                Assert.True(expected.AsSpan().SequenceEqual(Floats(int8.Weights, quantized)), $"{name} differs in int8");
            compared.Add(name);
        }

        Assert.Equal(
            floats
                .Keys.Where(name => hasPositions || !name.EndsWith("encodings", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal),
            compared.Order(StringComparer.Ordinal)
        );
        Assert.Equal(integers["decoder/embeddings/weight"].Offset, integers["decoder/projection/weight"].Offset);
    }

    [Fact]
    [Trait("Category", "ModelFiles")]
    public void The_translator_for_Space_Rangers_is_read_whole()
    {
        using ModelFolder folder = Open(PublishedModel("srhd-translation"));
        Ct2Container container = Assert.IsType<Ct2Container>(folder.Weights);

        int aliases = container.Weights.Count - container.Weights.Values.DistinctBy(entry => entry.Offset).Count();
        int scales = container.Weights.Values.Where(entry => entry.Scales is not null).DistinctBy(entry => entry.Offset).Count();
        Assert.Equal(3, aliases);
        Assert.Equal(278, container.Weights.Count - aliases + scales + container.Attributes.Count);
        Assert.Equal(container.Weights["decoder/embeddings/weight"], container.Weights["decoder/projection/weight"]);
        Assert.Equal([62_779, 512], container.Weights["decoder/embeddings/weight"].Shape);
        Assert.Equal((8.0, 2.0), (container.Attributes["encoder/num_heads"], container.Attributes["encoder/activation"]));
        Assert.Equal(22.627417f, container.Attributes["encoder/scale_embeddings"]);
        Assert.Equal(
            Names(6, 6).Select(pair => pair.Name).Order(StringComparer.Ordinal),
            container.Weights.Keys.Order(StringComparer.Ordinal)
        );
        Assert.NotNull(folder.ReadFile("shared_vocabulary.json"));
    }

    [Fact]
    [Trait("Category", "ModelFiles")]
    public void The_base_model_has_the_names_of_transformers()
    {
        using ModelFolder folder = Open(PublishedModel("opus-mt-ru-en"));
        PyTorchContainer container = Assert.IsType<PyTorchContainer>(folder.Weights);

        Assert.Equal([62_518, 512], container.Weights["model.shared.weight"].Shape);
        foreach (string name in Names(6, 6).SelectMany(pair => pair.Parts).Distinct())
        {
            WeightEntry entry = container.Weights[name];
            Assert.Equal(TensorType.F32, entry.Type);
            Assert.True(Floats(container, entry).All(value => Math.Abs(value) < 1000), $"{name} has wild numbers");
        }

        // Rows of sines and cosines, which would not come out of a wrong place.
        float[] positions = Floats(container, container.Weights["model.encoder.embed_positions.weight"]);
        Assert.Equal(Math.Sin(1), positions[512], 1e-6);
        Assert.Equal(Math.Cos(1), positions[512 + 256], 1e-6);
    }

    /// <summary>The names of CTranslate2 with the tensors of transformers that are joined, row under row, for each.</summary>
    private static IEnumerable<(string Name, string[] Parts)> Names(int encoders, int decoders)
    {
        yield return ("encoder/embeddings_0/weight", ["model.shared.weight"]);
        yield return ("decoder/embeddings/weight", ["model.shared.weight"]);
        yield return ("decoder/projection/weight", ["model.shared.weight"]);
        yield return ("decoder/projection/bias", ["final_logits_bias"]);
        yield return ("encoder/position_encodings/encodings", ["model.encoder.embed_positions.weight"]);
        yield return ("decoder/position_encodings/encodings", ["model.decoder.embed_positions.weight"]);
        foreach ((string stack, int layers) in new[] { ("encoder", encoders), ("decoder", decoders) })
        {
            for (int i = 0; i < layers; i++)
            {
                string layer = string.Create(CultureInfo.InvariantCulture, $"{stack}/layer_{i}/"),
                    source = string.Create(CultureInfo.InvariantCulture, $"model.{stack}.layers.{i}.");
                foreach (string kind in new[] { "weight", "bias" })
                {
                    yield return (
                        $"{layer}self_attention/linear_0/{kind}",
                        [
                            $"{source}self_attn.q_proj.{kind}",
                            $"{source}self_attn.k_proj.{kind}",
                            $"{source}self_attn.v_proj.{kind}",
                        ]
                    );
                    yield return ($"{layer}self_attention/linear_1/{kind}", [$"{source}self_attn.out_proj.{kind}"]);
                    yield return ($"{layer}ffn/linear_0/{kind}", [$"{source}fc1.{kind}"]);
                    yield return ($"{layer}ffn/linear_1/{kind}", [$"{source}fc2.{kind}"]);
                    string norm = kind == "weight" ? "gamma" : "beta";
                    yield return ($"{layer}self_attention/layer_norm/{norm}", [$"{source}self_attn_layer_norm.{kind}"]);
                    yield return ($"{layer}ffn/layer_norm/{norm}", [$"{source}final_layer_norm.{kind}"]);
                    if (stack == "encoder")
                        continue;
                    yield return ($"{layer}attention/linear_0/{kind}", [$"{source}encoder_attn.q_proj.{kind}"]);
                    yield return (
                        $"{layer}attention/linear_1/{kind}",
                        [$"{source}encoder_attn.k_proj.{kind}", $"{source}encoder_attn.v_proj.{kind}"]
                    );
                    yield return ($"{layer}attention/linear_2/{kind}", [$"{source}encoder_attn.out_proj.{kind}"]);
                    yield return ($"{layer}attention/layer_norm/{norm}", [$"{source}encoder_attn_layer_norm.{kind}"]);
                }
            }
        }
    }

    private static void RequireRounded(string name, float[] expected, IWeightContainer container, WeightEntry entry)
    {
        ReadOnlySpan<sbyte> values = MemoryMarshal.Cast<byte, sbyte>(container.Slice(entry, 0, (int)entry.Length));
        float[] scales = Floats(container, entry.Scales!);
        int columns = entry.Shape[1];
        for (int i = 0; i < values.Length; i++)
        {
            float scaled = expected[i] * scales[i / columns];
            Assert.True(Math.Abs(scaled - values[i]) <= 0.5f + 1e-4f, $"{name} has {values[i]} at {i}, expected {scaled}");
        }
    }

    private static float[] Floats(IWeightContainer container, WeightEntry entry)
    {
        // The numbers of a file are not aligned.
        byte[] bytes = container.Slice(entry, 0, (int)entry.Length).ToArray();
        return entry.Type == TensorType.F32
            ? MemoryMarshal.Cast<byte, float>(bytes).ToArray()
            : Array.ConvertAll(MemoryMarshal.Cast<byte, Half>(bytes).ToArray(), value => (float)value);
    }

    private static string PublishedModel(string name)
    {
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        return Path.Combine(folder, name);
    }

    private static ModelFolder Open(string path) =>
        ModelFolder.Open(path, InferenceLimits.Default, TestContext.Current.CancellationToken);
}
