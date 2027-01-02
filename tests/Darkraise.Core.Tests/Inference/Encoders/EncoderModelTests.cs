using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Encoders;

/// <summary>Holds the networks against transformers and onnxruntime, on the models of <c>tools/inference/golden.py</c>.</summary>
public sealed class EncoderModelTests : IDisposable
{
    private const float Tolerance = 1e-4f;

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-encoder-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("bert-words")]
    [InlineData("bert-texts")]
    [InlineData("xlm-roberta-words")]
    [InlineData("xlm-roberta-texts")]
    [InlineData("gector")]
    public void Every_network_gives_the_logits_of_the_reference(string id)
    {
        JsonElement expected = EncoderCorpus.Model(id);
        using EncoderModel model = EncoderCorpus.Load(EncoderCorpus.Folder(id));
        JsonElement[] cases = [.. expected.List("cases")];
        EncoderRequest[] requests = [.. cases.Select(entry => ToRequest(model, entry.Tokens()))];

        // All of them together, and each for itself.
        EncoderResult?[] results = model.Run(requests, TestContext.Current.CancellationToken);
        for (int i = 0; i < cases.Length; i++)
        {
            RequireNear(results[i]!, cases[i]);
            RequireNear(model.Run([requests[i]], TestContext.Current.CancellationToken)[0]!, cases[i]);
        }

        if (!expected.TryGetProperty("controls", out JsonElement controls))
            return;
        Assert.Equal(4, controls.GetArrayLength());
        foreach (JsonElement control in controls.EnumerateArray())
        {
            (float[] wanted, int columns) = control.Rows("logits");
            float distance = EncoderCorpus.Distance(results[0]!.Labels, wanted, columns);
            Assert.True(distance > 5 * Tolerance, $"{control.Text("term")} would not be noticed: {distance}");
        }
    }

    [Fact]
    public void Chosen_tokens_come_in_their_order()
    {
        using EncoderModel model = EncoderCorpus.Load(EncoderCorpus.Folder("bert-words"));
        JsonElement entry = EncoderCorpus.Model("bert-words").List("cases").First();
        (float[] all, int columns) = entry.Rows("logits");

        EncoderResult result = model.Run([new EncoderRequest(entry.Tokens(), [3, 0, 3])], TestContext.Current.CancellationToken)[
            0
        ]!;

        float[] wanted = [.. new[] { 3, 0, 3 }.SelectMany(row => all.Skip(row * columns).Take(columns))];
        Assert.InRange(EncoderCorpus.Distance(result.Labels, wanted, columns), 0, Tolerance);
    }

    [Fact]
    public void Roberta_is_the_same_network_as_its_successor()
    {
        EncoderCorpus.CopyWith("xlm-roberta-texts", _folder, ("model_type", "\"roberta\""));
        using EncoderModel model = EncoderCorpus.Load(_folder);

        Assert.Equal("roberta", model.Info.Architecture);
        JsonElement entry = EncoderCorpus.Model("xlm-roberta-texts").List("cases").First();
        RequireNear(model.Run([ToRequest(model, entry.Tokens())], TestContext.Current.CancellationToken)[0]!, entry);
    }

    [Fact]
    public void Rows_of_8_bits_give_the_same_labels()
    {
        using EncoderModel model = EncoderCorpus.Load(EncoderCorpus.Folder("gector"), quantizes: true);
        foreach (JsonElement entry in EncoderCorpus.Model("gector").List("cases"))
        {
            (float[] wanted, int columns) = entry.Rows("logits");
            float[] actual = model.Run([ToRequest(model, entry.Tokens())], TestContext.Current.CancellationToken)[0]!.Labels;

            // The last token ends the text, and its label was not trained.
            for (int row = 0; row < wanted.Length - columns; row += columns)
            {
                float[] logits = wanted[row..(row + columns)];
                float[] ordered = [.. logits.OrderDescending()];
                // Between labels that are nearly as likely the rounding decides.
                if (ordered[0] - ordered[1] > 1)
                    Assert.Equal(Probabilities.IndexOfLargest(logits), Probabilities.IndexOfLargest(actual.AsSpan(row, columns)));
            }
        }
    }

    [Fact]
    public void The_files_describe_the_networks()
    {
        using EncoderModel texts = EncoderCorpus.Load(EncoderCorpus.Folder("xlm-roberta-texts")),
            edits = EncoderCorpus.Load(EncoderCorpus.Folder("gector"));

        Assert.Equal(new StackSpec(2, 4, 64), texts.Spec.Encoder);
        Assert.Equal((64, 2, 1e-5f), (texts.Spec.Positions, texts.Spec.FirstPosition, texts.Spec.Epsilon));
        Assert.Equal(HeadKind.Text, texts.Head.Kind);
        Assert.Equal(["calm", "angry", "glad"], texts.Head.Labels);
        Assert.Equal(("xlm-roberta", 2, 64), (texts.Info.Architecture, texts.Info.LayerCount, texts.Info.ContextLength));

        Assert.Equal(new StackSpec(2, 4, 64), edits.Spec.Encoder);
        Assert.Equal((64, 0, 1e-12f), (edits.Spec.Positions, edits.Spec.FirstPosition, edits.Spec.Epsilon));
        Assert.Equal((HeadKind.Edits, 9), (edits.Head.Kind, edits.Head.Labels.Count));
        Assert.Equal(("bert", "F32"), (edits.Info.Architecture, edits.Info.WeightTypes));
    }

    [Fact]
    public void A_weight_without_numbers_hides_no_other()
    {
        EncoderCorpus.CopyWith("bert-texts", _folder);
        string file = Path.Combine(_folder, "model.safetensors");
        byte[] content = File.ReadAllBytes(file);
        int length = (int)BitConverter.ToInt64(content);
        string header = Encoding.UTF8.GetString(content, 8, length);
        File.WriteAllBytes(
            file,
            SafetensorsFile.Raw($"{{{SafetensorsFile.Weight("none", "F32", [0], 0, 0)},{header[1..]}", content[(8 + length)..])
        );

        using EncoderModel whole = EncoderCorpus.Load(EncoderCorpus.Folder("bert-texts")),
            more = EncoderCorpus.Load(_folder);

        Assert.Equal((whole.Info.Parameters, whole.Info.WeightTypes), (more.Info.Parameters, more.Info.WeightTypes));
    }

    [Fact]
    public async Task A_text_whose_numbers_are_none_fails_alone()
    {
        EncoderCorpus.CopyWith("bert-words", _folder);
        int[] tokens = EncoderCorpus.Model("bert-words").List("cases").First().Tokens();
        int damaged = Enumerable.Range(10, 50).Except(tokens).First();
        string file = Path.Combine(_folder, "model.safetensors");
        byte[] content = File.ReadAllBytes(file);
        int header = BitConverter.ToInt32(content);
        using (JsonDocument weights = JsonDocument.Parse(content.AsMemory(8, header)))
        {
            // Only their sum is too large: the token at that place.
            Fill("bert.embeddings.word_embeddings.weight", damaged);
            Fill("bert.embeddings.position_embeddings.weight", tokens.Length - 1);

            void Fill(string name, int row)
            {
                JsonElement table = weights.RootElement.GetProperty(name);
                int rowBytes = table.GetProperty("shape")[1].GetInt32() * sizeof(float),
                    place = 8 + header + table.GetProperty("data_offsets")[0].GetInt32() + row * rowBytes;
                MemoryMarshal.Cast<byte, float>(content.AsSpan(place, rowBytes)).Fill(float.MaxValue);
            }
        }

        File.WriteAllBytes(file, content);
        EncoderModel model = EncoderCorpus.Load(_folder);
        EncoderRequest good = ToRequest(model, tokens),
            bad = ToRequest(model, [.. tokens[..^1], damaged, tokens[^1]]);
        float[] expected = model.Run([good], TestContext.Current.CancellationToken)[0]!.Labels;
        using ReloadingModel<EncoderModel> kept = new(model, _ => throw new NotSupportedException(), TimeProvider.System);
        using EncoderQueue queue = new(kept);

        Task<EncoderResult>[] results = queue.Add([good, bad, good, good, bad]);

        foreach (int i in new[] { 1, 4 })
            await Assert.ThrowsAsync<NotFiniteNumberException>(() => results[i]);
        foreach (int i in new[] { 0, 2, 3 })
            Assert.Equal(expected, (await results[i]).Labels);
    }

    [Theory]
    [InlineData("architectures", "[\"BertForMaskedLM\"]", "The model is a 'BertForMaskedLM'.")]
    [InlineData("architectures", null, "does not say what its network is made for")]
    [InlineData("hidden_act", "\"gelu_new\"", "the activation 'gelu_new'")]
    [InlineData("position_embedding_type", "\"relative_key\"", "positions that are not absolute")]
    [InlineData("is_decoder", "true", "a mask that hides what follows")]
    [InlineData("problem_type", "\"regression\"", "a head for 'regression'")]
    [InlineData("id2label", "{\"0\":\"score\"}", "one number and no labels")]
    [InlineData("id2label", "{\"0\":\"a\",\"2\":\"b\"}", "2 entries in id2label, but none for 1")]
    [InlineData("id2label", "[\"a\",\"b\"]", "id2label that is no map")]
    [InlineData("id2label", "{\"0\":\"a\",\"1\":null}", "id2label that is no map")]
    [InlineData("id2label", "{\"0\":\"a\",\"1\":\"b\"}", "'classifier.weight' of the model is [5, 32]")]
    [InlineData("num_attention_heads", "5", "which 5 heads cannot share")]
    [InlineData("num_attention_heads", null, "has no num_attention_heads")]
    [InlineData("layer_norm_eps", "0", "layer_norm_eps that is not above zero")]
    [InlineData("num_hidden_layers", "3", "no weight 'bert.encoder.layer.2.attention.self.query.weight'")]
    public void A_setting_that_does_not_fit_is_named(string name, string? value, string message)
    {
        EncoderCorpus.CopyWith("bert-words", _folder, (name, value));

        FileFormatException e = Assert.ThrowsAny<FileFormatException>(() => EncoderCorpus.Load(_folder));

        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void Labels_without_names_are_numbered()
    {
        EncoderCorpus.CopyWith("bert-words", _folder, ("id2label", null), ("num_labels", "5"));
        using EncoderModel model = EncoderCorpus.Load(_folder);

        Assert.Equal(["LABEL_0", "LABEL_1", "LABEL_2", "LABEL_3", "LABEL_4"], model.Head.Labels);
    }

    [Fact]
    public void Labels_that_are_numbers_are_written_as_in_the_file()
    {
        EncoderCorpus.CopyWith("bert-texts", _folder, ("id2label", "{\"0\":1,\"1\":\"two\",\"2\":2.50}"));
        using EncoderModel model = EncoderCorpus.Load(_folder);

        Assert.Equal(["1", "two", "2.50"], model.Head.Labels);
    }

    private static EncoderRequest ToRequest(EncoderModel model, int[] tokens) =>
        new(tokens, model.Head.Kind == HeadKind.Text ? [0] : [.. Enumerable.Range(0, tokens.Length)]);

    private static void RequireNear(EncoderResult result, JsonElement entry)
    {
        (float[] wanted, int columns) = entry.Rows("logits");
        Assert.InRange(EncoderCorpus.Distance(result.Labels, wanted, columns), 0, Tolerance);
        if (!entry.TryGetProperty("detection", out _))
        {
            Assert.Empty(result.Detection);
            return;
        }

        (wanted, columns) = entry.Rows("detection");
        Assert.InRange(EncoderCorpus.Distance(result.Detection, wanted, columns), 0, Tolerance);
    }
}
