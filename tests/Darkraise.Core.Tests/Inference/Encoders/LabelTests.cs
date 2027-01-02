using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Inference.Translation;
using Darkraise.Inference.Vulkan.Native;
using Darkraise.Tests.Inference.Tokenization;
using Darkraise.Tests.Inference.Vulkan;

namespace Darkraise.Tests.Inference.Encoders;

/// <summary>The labels of texts and words, from a folder to the public results.</summary>
public sealed class LabelTests : IDisposable
{
    private const float Tolerance = 1e-4f;

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-labels-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("bert-texts")]
    [InlineData("xlm-roberta-texts")]
    public async Task Texts_get_the_labels_of_the_reference(string id)
    {
        using TextClassifier classifier = TextClassifier.Load(EncoderCorpus.Folder(id), Exact);
        JsonElement[] cases = [.. EncoderCorpus.Model(id).List("cases")];

        IReadOnlyList<Classification> results = await classifier.ClassifyAsync(
            [.. cases.Select(entry => entry.Text("text"))],
            TestContext.Current.CancellationToken
        );

        Assert.Equal(["calm", "angry", "glad"], classifier.Labels);
        Assert.Equal(cases.Length, results.Count);
        foreach ((JsonElement entry, Classification result) in cases.Zip(results))
        {
            double[] powers = [.. entry.Rows("logits").Numbers.Select(logit => Math.Exp(logit))];
            for (int i = 0; i < powers.Length; i++)
                Assert.Equal(powers[i] / powers.Sum(), result.Probabilities[i], 10 * Tolerance);
            int best = Array.IndexOf(powers, powers.Max());
            Assert.Equal((classifier.Labels[best], result.Probabilities[best]), (result.Label, result.Probability));
        }
    }

    [Theory]
    [InlineData("bert-words")]
    [InlineData("xlm-roberta-words")]
    public async Task Words_get_the_labels_of_the_reference(string id)
    {
        using TokenTagger tagger = TokenTagger.Load(EncoderCorpus.Folder(id), Exact);
        foreach (JsonElement entry in EncoderCorpus.Model(id).List("cases"))
        {
            IReadOnlyList<TaggedWord> words = (
                await tagger.TagAsync([entry.Text("text")], TestContext.Current.CancellationToken)
            )[0];

            JsonElement[] expected = [.. entry.List("words")];
            Assert.Equal(expected.Length, words.Count);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.Equal(
                    (expected[i][0].GetInt32(), expected[i][1].GetInt32(), tagger.Labels[expected[i][2].GetInt32()]),
                    (words[i].Start, words[i].Length, words[i].Label)
                );
                Assert.Equal(expected[i][3].GetSingle(), words[i].Probability, 10 * Tolerance);
            }
        }
    }

    [Theory]
    [InlineData("bert-words", "♥♥♥♥♥♥♥♥♥♥")]
    [InlineData("bert-words", "€€€€€€€€€€")]
    [InlineData("xlm-roberta-words", "♥♥♥♥♥♥♥♥♥♥")]
    public async Task Words_that_share_a_token_have_its_label(string id, string signs)
    {
        using TokenTagger tagger = TokenTagger.Load(EncoderCorpus.Folder(id), Exact);
        string text = $"Дети {signs} Дети";

        IReadOnlyList<IReadOnlyList<TaggedWord>> tagged = await tagger.TagAsync(
            [signs, text],
            TestContext.Current.CancellationToken
        );

        Assert.Equal(Enumerable.Range(0, 10).Select(i => (i, 1)), tagged[0].Select(word => (word.Start, word.Length)));
        Assert.Single(tagged[0].Select(word => (word.Label, word.Probability)).Distinct());
        Assert.Equal(12, tagged[1].Count);
        Assert.Single(tagged[1].Skip(1).SkipLast(1).Select(word => (word.Label, word.Probability)).Distinct());
        Assert.NotEqual(tagged[1][0].Probability, tagged[1][1].Probability);
        Assert.NotEqual(tagged[1][^1].Probability, tagged[1][^2].Probability);
    }

    [Theory]
    [InlineData("hello\nworld", 2)]
    [InlineData("hello  world", 2)]
    // The space and the two bytes of the letter are one word of the tokenizer.
    [InlineData("hello ж", 1)]
    public void A_space_of_its_own_is_the_beginning_of_a_word_only_where_the_tokenizer_says_so(string text, int first)
    {
        EncoderCorpus.CopyWith("xlm-roberta-words", _folder, ("model_type", "\"roberta\""));
        JsonObject tokenizer = TokenizerFiles.ByteLevel();
        tokenizer["pre_tokenizer"] = TokenizerFiles.ByteLevelPart(usesPattern: true);
        tokenizer["post_processor"] = TokenizerFiles.Part(
            "RobertaProcessing",
            ("sep", new JsonArray("<|im_end|>", TokenizerFiles.ImEnd)),
            ("cls", new JsonArray("<|im_start|>", TokenizerFiles.ImStart))
        );
        File.WriteAllBytes(Path.Combine(_folder, "tokenizer.json"), TokenizerFiles.Write(tokenizer));
        using EncoderRunner runner = EncoderRunner.Load(_folder, HeadKind.Words, Exact);

        WordTokens tokens = runner.Tokenize(text, WordScanner.Scan(text), TestContext.Current.CancellationToken);

        Assert.Equal((0, 1), tokens.Words[0]);
        Assert.Equal((first, tokens.Tokens.Length), tokens.Words[1]);
    }

    [Fact]
    public async Task Hidden_marks_and_accents_of_their_own_change_places_and_nothing_else()
    {
        using TokenTagger tagger = TokenTagger.Load(EncoderCorpus.Folder("bert-words"), Exact);
        const string plain = "Мой брат работает врачом.",
            hidden = "Мои\u0306 брат ра\u00ADбо\u200Bтает врачом\u2060.";

        IReadOnlyList<IReadOnlyList<TaggedWord>> tagged = await tagger.TagAsync(
            [plain, hidden],
            TestContext.Current.CancellationToken
        );

        Assert.Equal(
            ["Мой", "брат", "работает", "врачом", "."],
            tagged[0].Select(word => plain.Substring(word.Start, word.Length))
        );
        Assert.Equal(
            ["Мои\u0306", "брат", "ра\u00ADбо\u200Bтает", "врачом", "."],
            tagged[1].Select(word => hidden.Substring(word.Start, word.Length))
        );
        Assert.Equal(tagged[0].Select(word => word.Label), tagged[1].Select(word => word.Label));
        Assert.Equal(tagged[0].Select(word => word.Probability), tagged[1].Select(word => word.Probability));
    }

    [Fact]
    public async Task A_text_over_the_length_of_the_model_is_read_in_parts()
    {
        // The model reads 62 tokens beside its frame.
        string text = string.Join(' ', Enumerable.Repeat("Он забыл зонт в автобусе, и мы пьём чай.", 30));
        using TokenTagger tagger = TokenTagger.Load(EncoderCorpus.Folder("bert-words"), Exact);
        using TextClassifier classifier = TextClassifier.Load(EncoderCorpus.Folder("bert-texts"), Exact);

        IReadOnlyList<TaggedWord> words = (await tagger.TagAsync([text], TestContext.Current.CancellationToken))[0];
        Classification label = (await classifier.ClassifyAsync([text], TestContext.Current.CancellationToken))[0];

        Assert.Equal(30 * 11, words.Count);
        Assert.Equal(text.Replace(" ", ""), string.Concat(words.Select(word => text.Substring(word.Start, word.Length))));
        Assert.Equal(1, label.Probabilities.Sum(), 1e-5f);
    }

    [Fact]
    public async Task Calls_that_run_at_the_same_time_get_their_own_results()
    {
        using TokenTagger tagger = TokenTagger.Load(EncoderCorpus.Folder("xlm-roberta-words"), Exact);
        string[] texts = [.. EncoderCorpus.Model("xlm-roberta-words").List("cases").Select(entry => entry.Text("text"))];
        IReadOnlyList<TaggedWord>[] alone = [.. await tagger.TagAsync(texts, TestContext.Current.CancellationToken)];

        IReadOnlyList<IReadOnlyList<TaggedWord>>[] all = await Task.WhenAll(
            Enumerable
                .Range(0, 40)
                .Select(i => Task.Run(() => tagger.TagAsync([texts[i % texts.Length]], TestContext.Current.CancellationToken)))
        );

        for (int i = 0; i < all.Length; i++)
        {
            IReadOnlyList<TaggedWord> expected = alone[i % texts.Length],
                actual = Assert.Single(all[i]);
            Assert.Equal(expected.Select(word => word.Label), actual.Select(word => word.Label));
            Assert.All(expected.Zip(actual), pair => Assert.Equal(pair.First.Probability, pair.Second.Probability, 1e-5f));
        }
    }

    [Fact]
    public async Task Texts_without_words_have_a_label_and_no_tagged_words()
    {
        using TokenTagger tagger = TokenTagger.Load(EncoderCorpus.Folder("bert-words"));
        using TextClassifier classifier = TextClassifier.Load(EncoderCorpus.Folder("bert-texts"));

        Assert.Empty(await tagger.TagAsync([], TestContext.Current.CancellationToken));
        Assert.Empty(await classifier.ClassifyAsync([], TestContext.Current.CancellationToken));
        Assert.All(await tagger.TagAsync(["", " \n"], TestContext.Current.CancellationToken), Assert.Empty);
        Assert.Equal(2, (await classifier.ClassifyAsync(["", " \n"], TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task A_lost_card_fails_what_runs_and_the_next_call_loads_the_model_again()
    {
        using FakeDriver driver = new(new FakeCard("card"));
        using TextClassifier classifier = TextClassifier.Load(EncoderCorpus.Folder("bert-texts"), options =>
            (options.Device, options.Vulkan) = (DevicePreference.PreferGpu, driver.Loader)
        );
        await Classify();
        Assert.Equal("card", classifier.Device.Name);

        driver.Results["vkQueueSubmit2"] = VkResult.VK_ERROR_DEVICE_LOST;
        Assert.Contains("is lost", (await Assert.ThrowsAsync<ComputeDeviceException>(Classify)).Message);
        Assert.Equal((0, 0), (driver.LiveDevices, driver.LiveAllocations));

        // The card does not come back.
        driver.Results["vkCreateDevice"] = VkResult.VK_ERROR_INITIALIZATION_FAILED;
        Classification label = await Classify();
        Assert.Equal("CPU", classifier.Device.Backend);
        Assert.NotNull(classifier.Device.FallbackReason);
        using TextClassifier processor = TextClassifier.Load(EncoderCorpus.Folder("bert-texts"));
        Assert.Equal(
            (await processor.ClassifyAsync(["Дети играют."], TestContext.Current.CancellationToken))[0].Label,
            label.Label
        );

        async Task<Classification> Classify() =>
            (await classifier.ClassifyAsync(["Дети играют."], TestContext.Current.CancellationToken))[0];
    }

    [Fact]
    public async Task A_label_without_a_number_is_an_error_on_a_card_too()
    {
        EncoderCorpus.CopyWith("bert-words", _folder);
        string file = Path.Combine(_folder, "model.safetensors");
        byte[] content = File.ReadAllBytes(file);
        int header = BitConverter.ToInt32(content);
        using (JsonDocument weights = JsonDocument.Parse(content.AsMemory(8, header)))
        {
            // Weights that are numbers, but too large for the logits of the first label.
            JsonElement weight = weights.RootElement.GetProperty("classifier.weight");
            int place = weight.GetProperty("data_offsets")[0].GetInt32();
            MemoryMarshal
                .Cast<byte, float>(content.AsSpan(8 + header + place))[..weight.GetProperty("shape")[1].GetInt32()]
                .Fill(float.MaxValue);
        }

        File.WriteAllBytes(file, content);
        ModelLoadOptions card = RealCard.Options();
        using TokenTagger tagger = TokenTagger.Load(_folder, options =>
            (options.Device, options.GpuName) = (card.Device, card.GpuName)
        );

        await Assert.ThrowsAsync<NotFiniteNumberException>(() =>
            tagger.TagAsync(["Мой брат работает врачом."], TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public async Task A_call_that_fails_leaves_no_error_that_nobody_sees()
    {
        int unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> count = (_, e) =>
        {
            if (e.Exception.InnerException is ObjectDisposedException { ObjectName: nameof(EncoderQueue) })
                Interlocked.Increment(ref unobserved);
        };
        TaskScheduler.UnobservedTaskException += count;
        try
        {
            await FailAsync();
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= count;
        }

        Assert.Equal(0, unobserved);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static async Task FailAsync()
        {
            EncoderRunner runner = EncoderRunner.Load(EncoderCorpus.Folder("bert-texts"), HeadKind.Text, Exact);
            string text = EncoderCorpus.Model("bert-texts").List("cases").First().Text("text");
            WordTokens tokens = runner.Tokenize(text, WordScanner.Scan(text), TestContext.Current.CancellationToken);
            Task call = runner.ReadTextsAsync([.. Enumerable.Repeat(tokens, 20_000)], TestContext.Current.CancellationToken);
            runner.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => call);
        }
    }

    [Fact]
    public async Task Wrong_calls_are_refused()
    {
        TokenTagger tagger = TokenTagger.Load(EncoderCorpus.Folder("bert-words"));
        await Assert.ThrowsAsync<ArgumentException>(() => tagger.TagAsync([null!], TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<ArgumentNullException>(() => tagger.TagAsync(null!, TestContext.Current.CancellationToken));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => tagger.TagAsync(["a"], new CancellationToken(true)));
        tagger.Dispose();
        tagger.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => tagger.TagAsync(["a"], TestContext.Current.CancellationToken));
    }

    [Fact]
    public void A_model_of_another_kind_names_the_class_that_loads_it()
    {
        string marian = Path.Combine(_folder, "marian");
        Directory.CreateDirectory(marian);
        Architectures.MarianCorpus.CopyWhole("base", "int8", marian);
        (string Folder, string Loader)[] models =
        [
            (EncoderCorpus.Folder("bert-texts"), nameof(TextClassifier)),
            (EncoderCorpus.Folder("bert-words"), nameof(TokenTagger)),
            (EncoderCorpus.Folder("gector"), nameof(GrammarTagger)),
            (marian, nameof(MarianTranslator)),
        ];
        (string Loader, Func<string, IDisposable> Load)[] loaders =
        [
            (nameof(TextClassifier), folder => TextClassifier.Load(folder)),
            (nameof(TokenTagger), folder => TokenTagger.Load(folder)),
            (nameof(GrammarTagger), folder => GrammarTagger.Load(folder)),
            (nameof(MarianTranslator), folder => MarianTranslator.Load(folder)),
        ];
        foreach ((string folder, string right) in models)
        {
            foreach ((string loader, Func<string, IDisposable> load) in loaders)
            {
                if (loader == right)
                    load(folder).Dispose();
                else
                    Assert.EndsWith(
                        $"It is loaded with {right}.",
                        Assert.Throws<UnsupportedFormatException>(() => load(folder)).Message
                    );
            }
        }
    }

    [Fact]
    public async Task A_word_that_was_added_to_the_vocabulary_has_its_own_row()
    {
        EncoderCorpus.CopyWith("bert-words", _folder);
        string file = Path.Combine(_folder, "tokenizer.json");
        JsonNode json = JsonNode.Parse(File.ReadAllText(file))!;
        JsonObject vocabulary = json["model"]!["vocab"]!.AsObject();
        int number = vocabulary["магазин"]!.GetValue<int>();
        vocabulary.Remove("магазин");
        Tokenization.TokenizerFiles.Append(
            json["added_tokens"]!,
            Tokenization.TokenizerFiles.Added(number, "covid19", isSpecial: false, isNormalized: true)
        );
        File.WriteAllText(file, json.ToJsonString());
        using TokenTagger original = TokenTagger.Load(EncoderCorpus.Folder("bert-words"), Exact);
        using TokenTagger changed = TokenTagger.Load(_folder, Exact);

        IReadOnlyList<TaggedWord> expected = (await original.TagAsync(["Мой магазин."], TestContext.Current.CancellationToken))[
            0
        ];
        IReadOnlyList<TaggedWord> words = (await changed.TagAsync(["Мой covid19."], TestContext.Current.CancellationToken))[0];

        Assert.Equal(
            expected.Select(word => (word.Label, word.Probability)),
            words.Select(word => (word.Label, word.Probability))
        );
    }

    [Fact]
    public void A_vocabulary_over_the_rows_of_the_model_is_refused()
    {
        EncoderCorpus.CopyWith("bert-words", _folder);
        string file = Path.Combine(_folder, "tokenizer.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"vocab\": {", "\"vocab\": { \"zzz\": 5000,"));

        Assert.Contains("rows for them", Assert.Throws<MalformedFileException>(() => TokenTagger.Load(_folder)).Message);
    }

    [Theory]
    [InlineData("roberta.embeddings.word_embeddings.weight")]
    [InlineData("roberta.embeddings.position_embeddings.weight")]
    [InlineData("roberta.embeddings.token_type_embeddings.weight")]
    [InlineData("classifier.out_proj.weight")]
    public void A_matrix_of_whole_numbers_is_refused(string name)
    {
        EncoderCorpus.CopyWith("xlm-roberta-texts", _folder);
        string file = Path.Combine(_folder, "model.safetensors");
        string content = Encoding.Latin1.GetString(File.ReadAllBytes(file));
        int type = content.IndexOf("F32", content.IndexOf($"\"{name}\"", StringComparison.Ordinal), StringComparison.Ordinal);
        File.WriteAllBytes(file, Encoding.Latin1.GetBytes($"{content[..type]}I32{content[(type + 3)..]}"));

        foreach (bool quantizes in new[] { false, true })
            Assert.Contains(
                $"'{name}' of the model is I32",
                Assert
                    .Throws<UnsupportedFormatException>(() =>
                        TextClassifier.Load(_folder, options => options.QuantizeWeights = quantizes)
                    )
                    .Message
            );
    }

    private static void Exact(ModelLoadOptions options) => (options.Threads, options.QuantizeWeights) = (3, false);
}
