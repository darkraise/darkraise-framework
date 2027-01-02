using System.Collections;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.DependencyInjection;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Encoders;
using Darkraise.Tests.Inference.Vulkan;

namespace Darkraise.Tests.Inference.Embeddings;

/// <summary>Holds the vectors against sentence-transformers, on the models of <c>tools/inference/golden.py</c>.</summary>
public sealed class EmbeddingModelTests : IDisposable
{
    private const float Tolerance = 1e-4f;
    private const float CardTolerance = 1e-3f;

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-embedder-").FullName;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("bert-mean", 7)]
    [InlineData("xlm-roberta-first", 7)]
    [InlineData("xlm-roberta-last", 7)]
    [InlineData("xlm-roberta-mean", 7)]
    [InlineData("qwen3-last", 5)]
    [InlineData("gemma3-mean", 8)]
    [InlineData("gemma3-last", 7)]
    public async Task Every_model_gives_the_vectors_of_the_reference(string id, int controls)
    {
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder(id));

        await RequireReferenceAsync(model, id, Tolerance, controls);
    }

    [Theory]
    [InlineData("bert-mean", 7)]
    [InlineData("xlm-roberta-first", 7)]
    [InlineData("xlm-roberta-last", 7)]
    [InlineData("xlm-roberta-mean", 7)]
    [InlineData("qwen3-last", 5)]
    [InlineData("gemma3-mean", 8)]
    [InlineData("gemma3-last", 7)]
    public async Task A_card_gives_the_vectors_of_the_reference(string id, int controls)
    {
        using EmbeddingModel model = LoadOnCard(EmbedderCorpus.Folder(id));

        await RequireReferenceAsync(model, id, CardTolerance, controls);
    }

    [Theory]
    [InlineData("qwen3-last", 5, false)]
    [InlineData("gemma3-mean", 8, false)]
    [InlineData("qwen3-last", 5, true)]
    [InlineData("gemma3-mean", 8, true)]
    public async Task A_gguf_file_gives_the_vectors_of_the_reference(string id, int controls, bool isOnCard)
    {
        // The file has no prompts.
        void Configure(EmbeddingModelOptions options) =>
            (options.QueryPrompt, options.DocumentPrompt) = id.StartsWith("gemma3", StringComparison.Ordinal)
                ? ("task: find | query: ", "title: none | text: ")
                : ("Find the answer\nText:", "");
        using EmbeddingModel model = isOnCard
            ? LoadOnCard(EmbedderCorpus.Gguf(id), Configure)
            : EmbedderCorpus.Load(EmbedderCorpus.Gguf(id), Configure);

        await RequireReferenceAsync(model, id, isOnCard ? CardTolerance : Tolerance, controls);
    }

    [Theory]
    [InlineData("qwen3-last", 32)]
    [InlineData("gemma3-mean", 24)]
    public async Task A_model_of_many_positions_reads_8192_tokens_in_one_step(string id, int dimensions)
    {
        EmbedderCorpus.Copy(id, _folder);
        EmbedderCorpus.Set(_folder, "config.json", "max_position_embeddings", "32768");
        using EmbeddingModel model = EmbedderCorpus.Load(_folder);

        Assert.Equal((dimensions, 8192), (model.Dimensions, model.MostTokens));
        using StoredModel stored = StoredModel.Open(_folder, new InferenceLimits(), Token);
        Assert.Equal(8192, EncoderModel.MostRowsOf(stored.Spec));
        float[] vector = await EmbedAsync(model, TextOf(model, 8192));
        Assert.Equal(1f, Similarity(vector, vector), 1e-6f);
        LlmError? error = (await model.EmbedAsync([TextOf(model, 8193)], cancellationToken: Token)).Error;
        Assert.Equal(LlmErrorKind.ContextTooLong, error?.Kind);
    }

    [Theory]
    [InlineData("bert-mean", "bert.")]
    [InlineData("xlm-roberta-first", "roberta.")]
    public async Task Weights_can_have_the_name_of_their_family_before_them(string id, string prefix)
    {
        EmbedderCorpus.Copy(id, _folder);
        string file = Path.Combine(_folder, "model.safetensors");
        byte[] content = File.ReadAllBytes(file);
        int length = BitConverter.ToInt32(content);
        string header = Encoding
            .UTF8.GetString(content, 8, length)
            .Replace("\"embeddings.", $"\"{prefix}embeddings.")
            .Replace("\"encoder.", $"\"{prefix}encoder.");
        File.WriteAllBytes(file, Files.SafetensorsFile.Raw(header, content[(8 + length)..]));
        using EmbeddingModel model = EmbedderCorpus.Load(_folder);

        await RequireReferenceAsync(model, id, Tolerance);
    }

    [Fact]
    public async Task Weights_of_8_bits_stay_close()
    {
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder("xlm-roberta-first"), options =>
            options.QuantizeWeights = null
        );
        foreach (JsonElement entry in EmbedderCorpus.Model("xlm-roberta-first").List("cases"))
        {
            float[] vector = await EmbedAsync(model, entry.Text("text"));
            Assert.True(Similarity(vector, entry.Vector("vector")) > 0.999f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_text_has_the_same_bits_alone_and_among_63_others(bool isOnCard)
    {
        foreach (string id in new[] { "bert-mean", "xlm-roberta-first", "qwen3-last", "gemma3-mean" })
        {
            // Weights of 8 bits are what a processor has by default.
            using EmbeddingModel model = isOnCard
                ? LoadOnCard(EmbedderCorpus.Folder(id))
                : EmbeddingModel.Load(EmbedderCorpus.Folder(id));
            string[] words = "Мой брат работает врачом и живёт в большом городе".Split(' ');
            string[] texts = [.. Enumerable.Range(0, 64).Select(i => string.Join(' ', words.Skip(i % 7).Take(1 + i % 5)) + i)];

            EmbeddingBatch together = Require(await model.EmbedAsync(texts, cancellationToken: Token));

            for (int i = 0; i < texts.Length; i++)
                Assert.Equal(await EmbedAsync(model, texts[i]), together.Vectors[i].ToArray());
        }
    }

    [Fact]
    public async Task Calls_of_several_threads_share_steps()
    {
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder("bert-mean"));
        string[] texts = [.. EmbedderCorpus.Model("bert-mean").List("cases").Select(entry => entry.Text("text"))];
        float[][] alone = await Task.WhenAll(texts.Select(text => EmbedAsync(model, text)));

        LlmResult<EmbeddingBatch>[] all = await Task.WhenAll(
            Enumerable.Range(0, 40).Select(_ => Task.Run(() => model.EmbedAsync(texts, cancellationToken: Token)))
        );

        Assert.All(all, result => Assert.Equal(alone, Require(result).Vectors.Select(vector => vector.ToArray())));
    }

    [Fact]
    public async Task Documents_are_searched_as_the_guide_shows_it()
    {
        string[] texts = ["Мой брат работает врачом.", "Дети играют."];
        using EmbeddingModel model = EmbeddingModel.Load(EmbedderCorpus.Folder("xlm-roberta-mean"), o =>
        {
            o.QueryPrompt = "query: ";
            o.DocumentPrompt = "passage: ";
        });
        var documents = await model.EmbedAsync(texts, new() { Input = EmbeddingInput.Document }, Token);
        var query = await model.EmbedAsync(["Дети"], new() { Input = EmbeddingInput.Query }, Token);

        Assert.Equal((2, 1), (Require(documents).Vectors.Count, Require(query).Vectors.Count));
        Assert.Equal(await EmbedAsync(model, "passage: " + texts[0]), documents.Value!.Vectors[0].ToArray());
        Assert.Equal(await EmbedAsync(model, "query: Дети"), query.Value!.Vectors[0].ToArray());
        Assert.All(documents.Value.Vectors, vector => Assert.Equal(1f, Similarity(vector.ToArray(), vector.ToArray()), 1e-6f));
    }

    [Fact]
    public async Task The_options_count_before_the_files()
    {
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder("bert-mean"), options =>
            (options.QueryPrompt, options.DocumentPrompt) = ("", null)
        );

        Assert.Equal(await EmbedAsync(model, "Дети"), await EmbedAsync(model, "Дети", new() { Input = EmbeddingInput.Query }));
        Assert.Equal(
            await EmbedAsync(model, "passage: Дети"),
            await EmbedAsync(model, "Дети", new() { Input = EmbeddingInput.Document })
        );
    }

    [Fact]
    public async Task The_files_describe_the_model()
    {
        using EmbeddingModel model = await EmbeddingModel.LoadAsync(
            EmbedderCorpus.Folder("xlm-roberta-first"),
            cancellationToken: Token
        );

        Assert.Equal((EmbedderCorpus.Width, 60), (model.Dimensions, model.MostTokens));
        Assert.Equal(
            ("xlm-roberta-first", "xlm-roberta", 2, 60),
            (model.Info.Name, model.Info.Architecture, model.Info.LayerCount, model.Info.ContextLength)
        );
        Assert.Equal("CPU", model.Device.Backend);
    }

    [Fact]
    public async Task Without_a_setting_a_text_can_be_as_long_as_the_network_reads()
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        File.Delete(Path.Combine(_folder, "sentence_bert_config.json"));
        using EmbeddingModel model = EmbedderCorpus.Load(_folder);

        Assert.Equal(64, model.MostTokens);
        Require(await model.EmbedAsync([TextOf(model, 64)], cancellationToken: Token));
    }

    [Fact]
    public async Task Wrong_calls_are_refused()
    {
        EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder("bert-mean"));

        await Assert.ThrowsAsync<ArgumentNullException>(() => model.EmbedAsync(null!, cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() => model.EmbedAsync([], cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() => model.EmbedAsync(["a", null!], cancellationToken: Token));
        await Assert.ThrowsAsync<ArgumentException>(() => model.EmbedAsync(["a"], new() { Dimensions = 0 }, Token));
        await Assert.ThrowsAsync<ArgumentException>(() => model.EmbedAsync(["a"], new() { Input = (EmbeddingInput)7 }, Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            model.EmbedAsync(["a"], cancellationToken: new CancellationToken(true))
        );
        Assert.Throws<ArgumentException>(() => EmbeddingModel.Load(""));
        model.Dispose();
        model.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => model.EmbedAsync(["a"], cancellationToken: Token));
    }

    [Fact]
    public async Task What_the_model_cannot_do_is_an_error_of_the_call()
    {
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder("xlm-roberta-first"));

        await RequireErrorAsync(["a"], new() { Dimensions = 33 }, LlmErrorKind.InvalidRequest, "have 32 numbers, and 33 are");
        await RequireErrorAsync(
            ["a"],
            new() { Input = EmbeddingInput.Query },
            LlmErrorKind.InvalidRequest,
            "EmbeddingModelOptions.QueryPrompt"
        );
        await RequireErrorAsync(
            ["a"],
            new() { Input = EmbeddingInput.Document },
            LlmErrorKind.InvalidRequest,
            "EmbeddingModelOptions.DocumentPrompt"
        );
        await RequireErrorAsync(
            ["a"],
            new() { Model = "other" },
            LlmErrorKind.NotFound,
            "the model 'xlm-roberta-first' and no 'other'"
        );
        string whole = TextOf(model, 60),
            tooLong = TextOf(model, 61);
        await RequireErrorAsync(["a", whole, tooLong], null, LlmErrorKind.ContextTooLong, "the index 2 has 61 tokens");
        await RequireErrorAsync([tooLong], null, LlmErrorKind.ContextTooLong, "reads 60.");

        EmbeddingBatch batch = Require(
            await model.EmbedAsync([whole, ""], new() { Model = "xlm-roberta-first", Dimensions = 32 }, Token)
        );
        Assert.Equal(62, batch.Usage!.InputTokens);

        async Task RequireErrorAsync(string[] texts, EmbeddingOptions? options, LlmErrorKind kind, string message)
        {
            LlmResult<EmbeddingBatch> result = await model.EmbedAsync(texts, options, Token);
            Assert.Null(result.Value);
            Assert.Equal(kind, result.Error?.Kind);
            Assert.Contains(message, result.Error!.Message);
        }
    }

    [Fact]
    public async Task What_looks_like_a_special_token_stays_text()
    {
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder("xlm-roberta-first"));

        EmbeddingBatch batch = Require(await model.EmbedAsync(["<mask>"], cancellationToken: Token));

        Assert.Equal(2 + model.Tokenizer.Count("<mask>"), batch.Usage!.InputTokens);
        Assert.True(batch.Usage.InputTokens > 3);
    }

    [Fact]
    public async Task A_sign_without_a_row_is_allowed_while_no_text_becomes_it()
    {
        EmbedderCorpus.Copy("gemma3-mean", _folder);
        string file = Path.Combine(_folder, "tokenizer.json"),
            sign = """{"id":408,"content":"<picture>","special":true,"normalized":false}""";
        string original = File.ReadAllText(file);
        Write(sign);
        using (EmbeddingModel model = EmbedderCorpus.Load(_folder))
        {
            Assert.Equal(409, model.Tokenizer.VocabularySize);
            Assert.DoesNotContain(408, model.Tokenizer.Encode("<picture>"));
            await EmbedAsync(model, "<picture>");
        }

        Write(sign.Replace("true", "false"));
        Assert.Contains("rows for them", Assert.Throws<MalformedFileException>(() => EmbedderCorpus.Load(_folder)).Message);

        // It stands for every character that the vocabulary does not have.
        Write(sign, root => (root["model"]!["unk_token"], root["model"]!["byte_fallback"]) = ("<picture>", false));
        using EmbeddingModel wrong = EmbedderCorpus.Load(_folder);
        await EmbedAsync(wrong, "Дети");
        await Assert.ThrowsAsync<MalformedFileException>(() => wrong.EmbedAsync(["☃"], cancellationToken: Token));

        void Write(string added, Action<JsonNode>? change = null)
        {
            JsonNode root = JsonNode.Parse(original)!;
            root["added_tokens"]!.AsArray().Add(JsonNode.Parse(added));
            change?.Invoke(root);
            File.WriteAllText(file, root.ToJsonString());
        }
    }

    [Fact]
    public async Task Numbers_that_are_none_are_an_error_of_the_call()
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        FillFirstRow(float.MaxValue, "embeddings.position_embeddings.weight", "embeddings.token_type_embeddings.weight");
        using EmbeddingModel model = EmbedderCorpus.Load(_folder);

        LlmError? error = (await model.EmbedAsync(["Дети"], cancellationToken: Token)).Error;

        Assert.Equal(LlmErrorKind.ServerError, error?.Kind);
        Assert.StartsWith("The model failed: ", error!.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Numbers_that_are_none_behind_the_last_product_are_an_error_too(bool isOnCard)
    {
        EmbedderCorpus.Copy("bert-mean", _folder);
        FillFirstRow(float.MaxValue, "encoder.layer.1.output.LayerNorm.weight");
        using EmbeddingModel model = isOnCard ? LoadOnCard(_folder) : EmbedderCorpus.Load(_folder);

        LlmError? error = (await model.EmbedAsync(["Дети"], cancellationToken: Token)).Error;

        Assert.Equal(LlmErrorKind.ServerError, error?.Kind);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Texts_are_cut_into_tokens_on_no_more_threads_than_the_model_has(int threads)
    {
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder("bert-mean"), o => o.Threads = threads);
        WatchedTexts texts = new(200);

        Require(await model.EmbedAsync(texts, cancellationToken: Token));

        Assert.InRange(texts.MostAtOnce, 1, threads);
    }

    [Theory]
    [InlineData("xlm-roberta-mean")]
    [InlineData("gemma3-mean")]
    public async Task A_lost_card_fails_a_call_and_the_next_one_loads_the_model_again(string id)
    {
        using FakeDriver driver = new(new FakeCard("card"));
        using EmbeddingModel model = EmbedderCorpus.Load(EmbedderCorpus.Folder(id), options =>
            (options.Device, options.Vulkan) = (DevicePreference.PreferGpu, driver.Loader)
        );
        await model.EmbedAsync(["Дети"], cancellationToken: Token);
        Assert.Equal("card", model.Device.Name);

        driver.Results["vkQueueSubmit2"] = VkResult.VK_ERROR_DEVICE_LOST;
        LlmError? error = (await model.EmbedAsync(["Дети"], cancellationToken: Token)).Error;
        Assert.Equal(LlmErrorKind.ServerError, error?.Kind);
        Assert.Contains("is lost", error!.Message);
        Assert.Equal((0, 0), (driver.LiveDevices, driver.LiveAllocations));

        // The card does not come back.
        driver.Results["vkCreateDevice"] = VkResult.VK_ERROR_INITIALIZATION_FAILED;
        JsonElement entry = EmbedderCorpus.Model(id).List("cases").First();
        float[] vector = await EmbedAsync(model, entry.Text("text"));
        Assert.Equal("CPU", model.Device.Backend);
        Assert.NotNull(model.Device.FallbackReason);
        Assert.InRange(EncoderCorpus.Distance(vector, entry.Vector("vector"), vector.Length), 0, Tolerance);
    }

    [Fact]
    public async Task Files_of_another_model_are_not_loaded_again()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        EmbedderCorpus.Copy("xlm-roberta-mean", _folder);
        using EmbeddingModel model = EmbedderCorpus.Load(_folder, options =>
            (options.Device, options.Vulkan) = (DevicePreference.PreferGpu, driver.Loader)
        );
        driver.Results["vkQueueSubmit2"] = VkResult.VK_ERROR_DEVICE_LOST;
        Assert.NotNull((await model.EmbedAsync(["Дети"], cancellationToken: Token)).Error);
        driver.Results.Remove("vkQueueSubmit2");
        EmbedderCorpus.Set(_folder, "1_Pooling/config.json", "pooling_mode", "\"cls\"");

        LlmError? error = (await model.EmbedAsync(["Дети"], cancellationToken: Token)).Error;

        Assert.Contains("its files have changed", error?.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("search")]
    public async Task AddEmbeddingModel_loads_one_model_when_it_is_asked_for(string? key)
    {
        EmbeddingModel model;
        using (ServiceContainer container = new())
        {
            int loads = 0;
            container.AddEmbeddingModel(EmbedderCorpus.Folder("bert-mean"), _ => loads++, key);
            Assert.Equal(0, loads);

            IEmbeddingClient client = key is null
                ? container.GetRequiredService<IEmbeddingClient>()
                : container.GetRequiredKeyedService<IEmbeddingClient>(key);
            model = key is null
                ? container.GetRequiredService<EmbeddingModel>()
                : container.GetRequiredKeyedService<EmbeddingModel>(key);

            Assert.Same(model, client);
            Assert.Equal(1, loads);
            Require(await client.EmbedAsync(["Дети"], cancellationToken: Token));
        }

        await Assert.ThrowsAsync<ObjectDisposedException>(() => model.EmbedAsync(["Дети"], cancellationToken: Token));
    }

    private static async Task RequireReferenceAsync(EmbeddingModel model, string id, float tolerance, int count = 7)
    {
        JsonElement expected = EmbedderCorpus.Model(id);
        float[]? first = null;
        foreach (JsonElement entry in expected.List("cases"))
        {
            EmbeddingOptions options = new() { Input = entry.Input() };
            EmbeddingBatch batch = Require(await model.EmbedAsync([entry.Text("text")], options, Token));
            float[] vector = batch.Vectors[0].ToArray();
            first ??= vector;
            Assert.Equal(entry.Tokens().Length, batch.Usage!.InputTokens);
            RequireNear(vector, entry.Vector("vector"));

            float[] shortened = entry.Vector("shortened"),
                found = await EmbedAsync(model, entry.Text("text"), options with { Dimensions = shortened.Length });
            RequireNear(found, shortened);
            Assert.Equal(1f, Similarity(found, found), 1e-6f);
        }

        JsonElement[] controls = [.. expected.List("controls")];
        Assert.Equal(count, controls.Length);
        foreach (JsonElement control in controls)
        {
            float distance = EncoderCorpus.Distance(first!, control.Vector("vector"), first!.Length);
            Assert.True(distance > 5 * tolerance, $"{control.Text("term")} would not be noticed: {distance}");
        }

        void RequireNear(float[] actual, float[] wanted) =>
            Assert.InRange(EncoderCorpus.Distance(actual, wanted, wanted.Length), 0, tolerance);
    }

    private void FillFirstRow(float number, params string[] names)
    {
        string file = Path.Combine(_folder, "model.safetensors");
        byte[] content = File.ReadAllBytes(file);
        int header = BitConverter.ToInt32(content);
        using (JsonDocument weights = JsonDocument.Parse(content.AsMemory(8, header)))
        {
            foreach (string name in names)
            {
                JsonElement place = weights.RootElement.GetProperty(name).GetProperty("data_offsets");
                MemoryMarshal
                    .Cast<byte, float>(content.AsSpan(8 + header + place[0].GetInt32(), EmbedderCorpus.Width * sizeof(float)))
                    .Fill(number);
            }
        }

        File.WriteAllBytes(file, content);
    }

    private static EmbeddingModel LoadOnCard(string path, Action<EmbeddingModelOptions>? configure = null)
    {
        ModelLoadOptions card = RealCard.Options();
        return EmbedderCorpus.Load(path, options =>
        {
            (options.Device, options.GpuName) = (card.Device, card.GpuName);
            configure?.Invoke(options);
        });
    }

    private static async Task<float[]> EmbedAsync(EmbeddingModel model, string text, EmbeddingOptions? options = null) =>
        Require(await model.EmbedAsync([text], options, Token)).Vectors[0].ToArray();

    private static EmbeddingBatch Require(LlmResult<EmbeddingBatch> result)
    {
        Assert.Null(result.Error);
        return result.Value!;
    }

    private static string TextOf(EmbeddingModel model, int tokens)
    {
        int wanted = tokens - model.Tokenizer.Before.Count - model.Tokenizer.After.Count;
        string text = string.Concat(Enumerable.Repeat(".", wanted - 1));
        for (int count = model.Tokenizer.Count(text); count < wanted; count = model.Tokenizer.Count(text))
            text += count + 1 == wanted ? "." : " .";
        Assert.Equal(wanted, model.Tokenizer.Count(text));
        return text;
    }

    private static float Similarity(float[] a, float[] b) => a.Zip(b).Sum(pair => pair.First * pair.Second);

    /// <summary>Texts that count how many threads read one at the same time.</summary>
    private sealed class WatchedTexts(int count) : IReadOnlyList<string>
    {
        private readonly Lock _lock = new();
        private int _reading;

        public int Count => count;

        internal int MostAtOnce { get; private set; }

        public string this[int index]
        {
            get
            {
                lock (_lock)
                    MostAtOnce = Math.Max(MostAtOnce, ++_reading);
                Thread.Sleep(1);
                lock (_lock)
                    _reading--;
                return "Дети";
            }
        }

        public IEnumerator<string> GetEnumerator() => Enumerable.Repeat("Дети", count).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
