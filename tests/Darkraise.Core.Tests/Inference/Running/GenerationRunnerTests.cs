using System.Text.Json.Nodes;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Constraints;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;
using Darkraise.Tests.Inference.Architectures;
using Darkraise.Tests.Inference.Encoders;

namespace Darkraise.Tests.Inference.Running;

public sealed class GenerationRunnerTests
{
    private static readonly GenerationOptions Sampled = new()
    {
        MaxTokens = 30,
        Temperature = 1,
        TopP = 0.95f,
        Seed = 5,
    };

    [Theory]
    [InlineData("script", 512, 1)]
    [InlineData("script", 8, 3)]
    [InlineData("script", 512, 128)]
    [InlineData("llama3", 512, 1)]
    [InlineData("llama3", 8, 3)]
    [InlineData("qwen3", 9, 7)]
    [InlineData("hunyuan", 512, 128)]
    [InlineData("gemma3-wrapped", 512, 1)]
    [InlineData("gemma3-wrapped", 9, 7)]
    public async Task A_text_has_the_same_answer_alone_and_among_seven_others(string id, int stepRows, int promptRows)
    {
        GenerationPrompt[] prompts = [.. Enumerable.Range(0, 8).Select(i => Prompt(seed: i, length: 3 + 11 * i))];
        GenerationOptions[] options =
        [
            .. prompts.Select((_, i) => i % 2 == 0 ? new() { MaxTokens = 20 + i } : Sampled with { Seed = i }),
        ];
        List<int[]> alone = [];
        for (int i = 0; i < prompts.Length; i++)
        {
            using GenerationRunner runner = Create(1, new GenerationSizes(1, 128, 512, 128));
            alone.Add(TextOf((await runner.AnswerAsync(prompts[i], options[i])).Result));
        }

        using GenerationRunner shared = Create(3, new GenerationSizes(8, 128, stepRows, promptRows));
        (GenerationResult Result, List<GenerationUpdate>)[] together = await Task.WhenAll(
            prompts.Select((prompt, i) => shared.AnswerAsync(prompt, options[i]))
        );

        for (int i = 0; i < prompts.Length; i++)
            Assert.Equal(alone[i], TextOf(together[i].Result));
        Assert.True(alone.Select(text => string.Join(' ', text)).Distinct().Count() == 8);

        GenerationRunner Create(int threads, GenerationSizes sizes) =>
            id == "script"
                ? TinyLanguage.Runner(TinyLanguage.Mixes(), sizes)
                : TinyLanguage.Runner(new CpuBackend(threads), sizes, id, NoEnd);
    }

    [Theory]
    [InlineData("llama")]
    [InlineData("mistral")]
    [InlineData("qwen2")]
    [InlineData("gemma3-wrapped")]
    [InlineData("qwen3_5")]
    [InlineData("qwen3_5-wrapped")]
    public async Task The_next_token_is_that_of_the_reference(string id)
    {
        int[] tokens = DecoderCorpus.Model(id).List("cases").First().Tokens();
        (float[] logits, int columns) = DecoderCorpus.Matrix(DecoderCorpus.Model(id).List("cases").First().GetProperty("logits"));
        CpuBackend backend = new(threads: 2);
        using GenerationRunner runner = TinyLanguage.Runner(backend, id: id, settings: NoEnd);
        int compared = 0;
        for (int length = 1; length <= tokens.Length; length++)
        {
            float[] row = logits[((length - 1) * columns)..(length * columns)];
            float[] ordered = [.. row.OrderDescending()];
            int expected = Probabilities.IndexOfLargest(row);
            // Between tokens that are nearly as likely the rounding decides, and the first number has no token.
            if (ordered[0] - ordered[1] <= 1 || expected == 0)
                continue;
            compared++;

            GenerationResult result = (
                await runner.AnswerAsync(new GenerationPrompt(tokens[..length]), new() { MaxTokens = 1 })
            ).Result;

            Assert.Equal(TinyLanguage.Tokenizer.Decode([expected]), result.Reasoning is null ? result.Text : "<think>");
        }

        Assert.True(compared >= 5);
    }

    [Fact]
    public async Task Prompts_are_read_in_pieces_beside_texts_that_are_written()
    {
        ScriptedBackend backend = TinyLanguage.Mixes();
        using GenerationRunner runner = TinyLanguage.Runner(backend, new GenerationSizes(2, 128, 40, 10));
        using ManualResetEventSlim started = new(),
            go = new();
        backend.BeforeStep = () =>
        {
            started.Set();
            go.Wait(Cancellation);
        };
        Task first = runner.AnswerAsync(Prompt(1, 50), new() { MaxTokens = 9 });
        started.Wait(Cancellation);
        Task second = runner.AnswerAsync(Prompt(2, 50), new() { MaxTokens = 3 });
        go.Set();
        await Task.WhenAll(first, second);

        // While the first text is written, ten tokens of the other prompt are read beside each of its own.
        Assert.Equal([(40, 0), (40, 1), (11, 1), (11, 2), (2, 2), (2, 2), (1, 1), (1, 1), (1, 1), (1, 1)], backend.Steps);
    }

    [Theory]
    [InlineData("script")]
    [InlineData("qwen3")]
    [InlineData("gemma3-wrapped")]
    public async Task Beginnings_are_used_again_and_change_nothing(string id)
    {
        int[] text = Prompt(3, 60).Tokens;
        int[][] prompts =
        [
            text[..40],
            // Goes on from the first prompt, then from a part of it, then from too little of it.
            text,
            [.. text[..30], .. Prompt(4, 20).Tokens],
            [.. text[..15], .. Prompt(5, 20).Tokens],
            text[..40],
        ];
        List<int[]> expected = [];
        foreach (int[] prompt in prompts)
        {
            using GenerationRunner fresh = Create();
            expected.Add(TextOf((await fresh.AnswerAsync(new GenerationPrompt(prompt), Sampled)).Result));
        }

        using GenerationRunner runner = Create();
        List<int> cached = [];
        for (int i = 0; i < prompts.Length; i++)
        {
            GenerationResult result = (await runner.AnswerAsync(new GenerationPrompt(prompts[i]), Sampled)).Result;
            Assert.Equal(expected[i], TextOf(result));
            cached.Add(result.CachedTokens);
        }

        // The last prompt is that of the first slot up to its thirtieth token, and its last token is always read.
        Assert.Equal([0, 40, 30, 0, 30], cached);

        GenerationRunner Create() =>
            id == "script"
                ? TinyLanguage.Runner(TinyLanguage.Mixes(), new GenerationSizes(2, 128, 512, 128))
                : TinyLanguage.Runner(new CpuBackend(2), new GenerationSizes(2, 128, 512, 128), id, NoEnd);
    }

    [Theory]
    [InlineData("script")]
    [InlineData("llama3")]
    [InlineData("gemma3-wrapped")]
    public async Task A_beginning_of_a_text_that_runs_is_copied(string id)
    {
        string network = id == "script" ? "llama3" : id;
        int[] text = Prompt(6, 50).Tokens;
        int[] other = [.. text[..40], .. Prompt(7, 9).Tokens];
        GenerationSizes sizes = new(2, 128, 512, 128);
        int[] first,
            second;
        using (GenerationRunner fresh = TinyLanguage.Runner(Backend(), sizes, network, NoEnd))
            first = TextOf((await fresh.AnswerAsync(new GenerationPrompt(text), new() { MaxTokens = 70 })).Result);
        using (GenerationRunner fresh = TinyLanguage.Runner(Backend(), sizes, network, NoEnd))
            second = TextOf((await fresh.AnswerAsync(new GenerationPrompt(other), Sampled)).Result);

        IComputeBackend Backend() => id == "script" ? TinyLanguage.Mixes() : new CpuBackend(2);

        using ManualResetEventSlim started = new(),
            go = new();
        WatchedBackend backend = new(Backend(), step =>
        {
            if (step != 3)
                return;
            started.Set();
            go.Wait(Cancellation);
        });
        using GenerationRunner runner = TinyLanguage.Runner(backend, sizes, network, NoEnd);
        Task<(GenerationResult Result, List<GenerationUpdate>)> running = runner.AnswerAsync(
            new GenerationPrompt(text),
            new() { MaxTokens = 70 }
        );
        started.Wait(Cancellation);
        Task<(GenerationResult Result, List<GenerationUpdate>)> copied = runner.AnswerAsync(new GenerationPrompt(other), Sampled);
        go.Set();

        Assert.Equal(second, TextOf((await copied).Result));
        Assert.Equal(40, (await copied).Result.CachedTokens);
        Assert.Equal(first, TextOf((await running).Result));
        Assert.NotEmpty(backend.Copies);
        Assert.All(backend.Copies, copy => Assert.Equal(new RowCopy(0, 128, 40), copy));
    }

    [Theory]
    [InlineData("one two$", new string[0], "one two", "Complete", 7)]
    [InlineData("one two$", new[] { "e t" }, "on", "StopText", 5)]
    // The first text that is there counts, and what only began like one is part of the answer.
    [InlineData("aabaabc$", new[] { "aabc", "zz" }, "aab", "StopText", 7)]
    [InlineData("aabaab$", new[] { "aabc" }, "aabaab", "Complete", 6)]
    [InlineData("caf\u00e9 au lait$", new[] { "\u00e9 a" }, "caf", "StopText", 7)]
    [InlineData("abcdefghij$", new string[0], "abcdefghij", "Complete", 10)]
    [InlineData("abcdefghijk$", new string[0], "abcdefghijk", "TokenLimit", 11)]
    public async Task An_answer_ends_with_its_reason(string script, string[] stops, string text, string end, int tokens)
    {
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Writes(3, script));

        GenerationResult result = (await runner.AnswerAsync(Abc, new() { StopTexts = stops, MaxTokens = 11 })).Result;

        Assert.Equal(
            new GenerationResult
            {
                Text = text,
                End = Enum.Parse<GenerationEnd>(end),
                PromptTokens = 3,
                AnswerTokens = tokens,
            },
            result
        );
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Text_comes_when_it_is_sure()
    {
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Writes(3, "a\u00e9stop$"));

        List<GenerationUpdate> updates = (await runner.AnswerAsync(Abc, new() { StopTexts = ["st!", "top!"] })).Updates;

        Assert.Equal(["a", "\u00e9", "s", "top", ""], updates.Select(update => update.Text));
    }

    [Fact]
    public async Task A_character_that_is_cut_off_is_marked()
    {
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Writes(3, "a\u00e9$"));

        Assert.Equal("a\uFFFD", (await runner.AnswerAsync(Abc, new() { MaxTokens = 2 })).Result.Text);
    }

    [Theory]
    [InlineData("[\n one,\n two \n]\n\nthree$", false, "one,\n two", "three")]
    [InlineData("\n one] three$", true, "one", " three")]
    [InlineData("a[b]$", false, null, "a<think>b</think>")]
    [InlineData("[]a$", false, "", "a")]
    [InlineData("[a$", false, "a", "")]
    // A stop text is for the answer alone.
    [InlineData("[a stop b]c stop d$", false, "a stop b", "c ")]
    // White space before the mark is none of both, and without a mark it is part of the answer.
    [InlineData("\n [one]two$", false, "one", "two")]
    [InlineData("\n two$", false, null, "\n two")]
    [InlineData("\n $", false, null, "\n ")]
    public async Task Reasoning_is_no_part_of_the_answer(string script, bool isOpen, string? reasoning, string text)
    {
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Writes(3, script));

        GenerationResult result = (
            await runner.AnswerAsync(Abc with { StartsInReasoning = isOpen }, new() { StopTexts = ["stop"] })
        ).Result;

        Assert.Equal((reasoning, text), (result.Reasoning, result.Text));
    }

    [Fact]
    public async Task A_constraint_holds_behind_a_reasoning_that_white_space_comes_before()
    {
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = new JsonArray(7) });
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Writes(3, "\n[a]7$"));

        GenerationResult result = (await runner.AnswerAsync(Abc, new() { Constraint = constraint })).Result;

        Assert.Equal(("a", "7", GenerationEnd.Complete), (result.Reasoning, result.Text, result.End));
    }

    [Fact]
    public void A_mark_without_its_end_begins_no_reasoning()
    {
        GenerationVocabulary vocabulary = new(TinyLanguage.CreateTokenizer(LeadingSpaces.AreKept, endsReasoning: false), []);
        AnswerWriter writer = new(vocabulary, ["c"], (_, _) => { });

        bool[] ends = [.. TinyLanguage.Tokens("[abc").Select(writer.Write)];

        Assert.Equal([false, false, false, true], ends);
        Assert.Equal((null, "<think>ab"), (writer.Reasoning, writer.Answer));
    }

    [Theory]
    [InlineData(1, 128, "[7]", "Complete")]
    [InlineData(9, 4, "[7]", "Complete")]
    // The number could go on.
    [InlineData(1, 128, "[7, 71]", "TokenLimit")]
    [InlineData(9, 4, "[7, 71]", "ContextFull")]
    public async Task An_answer_that_its_constraint_ends_is_not_cut(int tokens, int context, string numbers, string end)
    {
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = JsonNode.Parse(numbers) });
        using GenerationRunner runner = TinyLanguage.Runner(
            TinyLanguage.Writes(3, "7$"),
            new GenerationSizes(1, context, 512, 128)
        );

        GenerationResult result = (await runner.AnswerAsync(Abc, new() { MaxTokens = tokens, Constraint = constraint })).Result;

        Assert.Equal(("7", Enum.Parse<GenerationEnd>(end), 1), (result.Text, result.End, result.AnswerTokens));
    }

    [Fact]
    public async Task A_list_of_stop_texts_can_be_used_again_while_the_answer_runs()
    {
        ScriptedBackend backend = TinyLanguage.Writes(3, "one two three$");
        using GenerationRunner runner = TinyLanguage.Runner(backend);
        List<string> stops = ["three"];
        backend.BeforeStep = () => stops[0] = "two";

        GenerationResult result = (await runner.AnswerAsync(Abc, new() { StopTexts = stops })).Result;

        Assert.Equal("one two ", result.Text);
    }

    [Theory]
    [InlineData(false, "ab c")]
    [InlineData(true, " ab c")]
    public void The_space_before_an_answer_stays_when_it_goes_on_with_a_text(bool isText, string expected)
    {
        GenerationVocabulary vocabulary = new(TinyLanguage.CreateTokenizer(LeadingSpaces.OneIsDropped), []);
        AnswerWriter writer = new(vocabulary, [], (_, _) => { });
        if (isText)
            writer.GoOnFrom(TinyLanguage.Tokens("\u00e9")[^1]);

        foreach (int token in TinyLanguage.Tokens(" ab c"))
            writer.Write(token);
        writer.End();

        Assert.Equal(expected, writer.Answer);
    }

    [Fact]
    public async Task A_constraint_holds_for_the_answer_behind_the_reasoning()
    {
        // The model would rather end at once and write letters.
        ScriptedBackend backend = new(
            (text, logits) =>
            {
                bool thinks = text[^1] == TinyLanguage.ReasoningStart;
                logits[TinyLanguage.End] = 3;
                logits[TinyLanguage.Tokens("a")[0]] = text.Length == 3 ? 0 : 2;
                logits[TinyLanguage.ReasoningStart] = text.Length == 3 ? 4 : 0;
                logits[TinyLanguage.ReasoningEnd] = thinks || text.Length == 3 ? 0 : 2.5f;
                logits[TinyLanguage.Tokens("\"")[0]] = 1;
                logits[TinyLanguage.Tokens("1")[0]] = 1;
            }
        );
        using GenerationRunner runner = TinyLanguage.Runner(backend);
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(new() { ["type"] = "object" });

        GenerationResult free = (await runner.AnswerAsync(Abc, new() { Constraint = constraint })).Result;

        // Of an object only the white space before it can be written, because this vocabulary has no braces.
        Assert.Equal(("a", ""), (free.Reasoning, free.Text.Trim()));
        Assert.Equal("The model failed: its vocabulary cannot write what the constraint asks for next.", free.Error);

        constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = new JsonArray("1a1", 7) });
        GenerationResult bound = (await runner.AnswerAsync(Abc, new() { Constraint = constraint })).Result;
        Assert.Equal(("a", "\"1a1\"", GenerationEnd.Complete), (bound.Reasoning, bound.Text, bound.End));
        Assert.Null(bound.Error);

        // A model without an end cannot say that it is done.
        using GenerationRunner endless = TinyLanguage.Runner(TinyLanguage.Mixes(), settings: NoEnd);
        GenerationResult complete = (await endless.AnswerAsync(Abc, new() { Constraint = constraint })).Result;
        Assert.Equal((true, GenerationEnd.Complete), (complete.Text is "7" or "\"1a1\"", complete.End));
    }

    [Fact]
    public async Task Who_gives_up_while_the_allowed_tokens_are_searched_leaves_the_others_alone()
    {
        using CancellationTokenSource stop = new();
        ScriptedBackend backend = new(
            (text, logits) =>
            {
                if (text.Length == 5)
                    stop.Cancel();
                logits[5] = 1;
            }
        );
        using GenerationRunner runner = TinyLanguage.Runner(backend);
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = new JsonArray(7) });
        Task<(GenerationResult Result, List<GenerationUpdate>)> other = runner.AnswerAsync(Abc, new() { MaxTokens = 9 });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            runner.AnswerAsync(Prompt(1, 5), new() { Constraint = constraint }, stop.Token)
        );

        Assert.Equal("!!!!!!!!!", (await other).Result.Text);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_search_for_the_allowed_tokens_can_be_stopped(bool byCaller)
    {
        using CancellationTokenSource stop = new();
        CancellationToken caller = byCaller ? stop.Token : Cancellation,
            model = byCaller ? Cancellation : stop.Token;
        GenerationOptions options = new() { Constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = new JsonArray(7) }) };
        GenerationRequest request = new(Abc, options, new SamplingSettings(), caller);
        GeneratedText text = new(
            new WorkItem<GenerationRequest, GenerationResult>(request, caller),
            new CacheSlot(0),
            new GenerationVocabulary(TinyLanguage.Tokenizer, [TinyLanguage.End])
        );
        stop.Cancel();
        float[] logits = new float[100];

        if (byCaller)
            text.Choose(logits, model);
        else
            Assert.ThrowsAny<OperationCanceledException>(() => text.Choose(logits, model));

        Assert.Equal(byCaller, text.IsDropped);
    }

    [Fact]
    public async Task A_full_context_ends_the_answer_and_a_longer_prompt_is_refused()
    {
        ScriptedBackend backend = TinyLanguage.Mixes();
        using GenerationRunner runner = TinyLanguage.Runner(backend, new GenerationSizes(2, 20, 512, 128));

        GenerationResult full = (await runner.AnswerAsync(Prompt(1, 19))).Result,
            longer = (await runner.AnswerAsync(Prompt(1, 15))).Result;
        int steps = backend.Steps.Count;
        GenerationResult tooLong = (await runner.AnswerAsync(Prompt(1, 20))).Result;

        Assert.Equal((GenerationEnd.ContextFull, 1, null), (full.End, full.AnswerTokens, full.Error));
        Assert.Equal((GenerationEnd.ContextFull, 5), (longer.End, longer.AnswerTokens));
        Assert.Equal((GenerationEnd.Failed, GenerationFailure.PromptTooLong), (tooLong.End, tooLong.Failure));
        Assert.Equal("The prompt has 20 tokens. The model takes 20, and the answer needs some of them.", tooLong.Error);
        Assert.Equal(steps, backend.Steps.Count);
    }

    [Fact]
    public async Task What_the_caller_leaves_open_comes_from_the_model()
    {
        GenerationSettings settings = new()
        {
            Sampling = new SamplingChoice { Temperature = 5 },
            EndTexts = ["</s>"],
        };
        ScriptedBackend backend = TinyLanguage.Mixes();
        using GenerationRunner runner = TinyLanguage.Runner(backend, settings: settings);
        GenerationPrompt prompt = Prompt(1, 30);

        string[] sampled = new string[4];
        for (int i = 0; i < sampled.Length; i++)
            sampled[i] = (await runner.AnswerAsync(prompt, new() { Seed = i % 2, MaxTokens = 40 })).Result.Text;
        string likeliest = (await runner.AnswerAsync(prompt, new() { Temperature = 0, MaxTokens = 40 })).Result.Text;

        Assert.Equal(sampled[..2], sampled[2..]);
        Assert.Equal(3, sampled.Append(likeliest).Distinct().Count());
        // The end of the tokenizer's file counts too.
        using GenerationRunner ending = TinyLanguage.Runner(
            TinyLanguage.Writes(3, "ab$"),
            settings: new GenerationSettings { EndTexts = ["</s>"] }
        );
        Assert.Equal(GenerationEnd.Complete, (await ending.AnswerAsync(Abc)).Result.End);
    }

    [Fact]
    public async Task The_penalty_for_presence_looks_at_the_answer_alone()
    {
        ScriptedBackend backend = new(
            (text, logits) =>
            {
                if (text is [.., TinyLanguage.ReasoningStart])
                    logits[TinyLanguage.Tokens("a")[0]] = 9;
                else if (text.Length == 5 && text[3] == TinyLanguage.ReasoningStart)
                    logits[TinyLanguage.ReasoningEnd] = 9;
                else
                    foreach ((string token, float logit) in new[] { ("a", 3), ("b", 2.4f), ("c", 2.2f), ("\"", 1) })
                        logits[TinyLanguage.Tokens(token)[0]] = logit;
            }
        );
        GenerationSettings settings = new()
        {
            OfFamily = new() { Temperature = 1, PresencePenalty = 1 },
        };
        using GenerationRunner runner = TinyLanguage.Runner(backend, settings: settings);
        GenerationOptions penalized = new()
        {
            Temperature = 0,
            PresencePenalty = 1,
            MaxTokens = 6,
        };

        // Once for each token, however often it comes.
        Assert.Equal("abcaaa", (await runner.AnswerAsync(Abc, penalized)).Result.Text);
        // Two more tokens of the reasoning, which count.
        GenerationPrompt thinking = new([.. Abc.Tokens, TinyLanguage.ReasoningStart]) { StartsInReasoning = true };
        GenerationResult behind = (await runner.AnswerAsync(thinking, penalized)).Result;
        Assert.Equal(("a", "bcaa"), (behind.Reasoning, behind.Text));
        // What the family says belongs to its temperature.
        Assert.Equal("aaaaaa", (await runner.AnswerAsync(Abc, penalized with { PresencePenalty = null })).Result.Text);
        Assert.Equal(
            "abcaaa",
            (await runner.AnswerAsync(Abc, penalized with { Temperature = null, TopK = 1, PresencePenalty = null })).Result.Text
        );

        OutputConstraint constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = new JsonArray("aab", "abb", "abc") });
        Assert.Equal(
            "\"aab\"",
            (await runner.AnswerAsync(Abc, penalized with { Constraint = constraint, MaxTokens = 9 })).Result.Text
        );
    }

    [Fact]
    public async Task Signs_that_the_model_has_no_row_for_change_nothing()
    {
        TextTokenizer tokenizer = WithSigns(isControl: true);
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Mixes(), tokenizer: tokenizer),
            plain = TinyLanguage.Runner(TinyLanguage.Mixes());

        Assert.Equal(98, tokenizer.VocabularySize);
        Assert.Equal((await plain.AnswerAsync(Abc, Sampled)).Result, (await runner.AnswerAsync(Abc, Sampled)).Result);
        OutputConstraint constraint = OutputConstraint.FromJsonSchema(new() { ["enum"] = new JsonArray("ab") });
        Assert.Equal("\"ab\"", (await runner.AnswerAsync(Abc, new() { Constraint = constraint })).Result.Text);
        Assert.Throws<ArgumentException>(() => runner.StreamAsync(new GenerationPrompt([3, 96]), new(), Cancellation));
        // A text could become one of these.
        Assert.Contains(
            "98 tokens, but the model has 96 rows",
            Assert
                .Throws<MalformedFileException>(() => TinyLanguage.Runner(TinyLanguage.Mixes(), tokenizer: WithSigns(false)))
                .Message
        );

        static TextTokenizer WithSigns(bool isControl) =>
            TinyLanguage.CreateTokenizer(
                LeadingSpaces.AreKept,
                more: [new("<image>", 96, isControl), new("<sound>", 97, isControl)]
            );
    }

    [Fact]
    public async Task Wrong_options_are_refused()
    {
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Mixes());
        foreach (
            GenerationOptions options in new GenerationOptions[]
            {
                new() { MaxTokens = 0 },
                new() { StopTexts = ["a", ""] },
                new() { StopTexts = null! },
                new() { Temperature = float.NaN },
                new() { Temperature = -1 },
                new() { TopP = 1.1f },
                new() { TopK = -1 },
                new() { MinP = float.NaN },
                new() { RepetitionPenalty = 0 },
                new() { PresencePenalty = float.NaN },
                new() { PresencePenalty = float.PositiveInfinity },
            }
        )
            Assert.Throws<ArgumentException>(() => runner.StreamAsync(Abc, options, Cancellation));
        Assert.Throws<ArgumentException>(() => runner.StreamAsync(new GenerationPrompt([]), new(), Cancellation));
        Assert.Throws<ArgumentException>(() => runner.StreamAsync(new GenerationPrompt([3, 96]), new(), Cancellation));
        await runner.AnswerAsync(Abc, new() { MaxTokens = 1 });
    }

    [Fact]
    public async Task Who_gives_up_ends_the_work_and_leaves_the_others_alone()
    {
        ScriptedBackend backend = TinyLanguage.Mixes();
        using GenerationRunner runner = TinyLanguage.Runner(backend, new GenerationSizes(1, 128, 512, 128));
        using SemaphoreSlim step = new(0);
        backend.BeforeStep = () => step.Wait(Cancellation);
        using CancellationTokenSource running = new(),
            waiting = new();
        Task<(GenerationResult, List<GenerationUpdate>)> first = runner.AnswerAsync(
                Prompt(1, 5),
                cancellationToken: running.Token
            ),
            second = runner.AnswerAsync(Prompt(2, 5), cancellationToken: waiting.Token),
            third = runner.AnswerAsync(Prompt(3, 5), new() { MaxTokens = 2 });
        step.Release(3);

        await waiting.CancelAsync();
        Assert.Equal(waiting.Token, (await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second)).CancellationToken);
        await running.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        step.Release(1000);

        Assert.Equal(2, (await third).Item1.AnswerTokens);

        // An answer that nobody reads to its end stops too.
        using SemaphoreSlim gate = new(1);
        backend.BeforeStep = () => gate.Wait(Cancellation);
        int steps = backend.Steps.Count;
        await foreach (GenerationUpdate update in runner.StreamAsync(Prompt(4, 5), new(), Cancellation))
            break;
        Task last = runner.AnswerAsync(Prompt(5, 5), new() { MaxTokens = 2 });
        gate.Release(1000);
        await last;
        Assert.InRange(backend.Steps.Count - steps, 3, 4);
    }

    [Fact]
    public async Task Disposal_ends_the_answers()
    {
        ScriptedBackend backend = TinyLanguage.Mixes();
        GenerationRunner runner = TinyLanguage.Runner(backend, new GenerationSizes(1, 128, 512, 128));
        using ManualResetEventSlim started = new();
        using ManualResetEventSlim go = new();
        backend.BeforeStep = () =>
        {
            started.Set();
            go.Wait(Cancellation);
        };
        Task first = runner.AnswerAsync(Abc),
            second = runner.AnswerAsync(Abc);
        started.Wait(Cancellation);

        Task disposal = Task.Run(runner.Dispose, Cancellation);
        // The step that runs is waited for.
        Assert.NotEqual(disposal, await Task.WhenAny(disposal, Task.Delay(50, Cancellation)));
        Assert.False(backend.IsDisposed);
        go.Set();
        await disposal;

        await Assert.ThrowsAsync<ObjectDisposedException>(() => first);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => second);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => runner.AnswerAsync(Abc));
        Assert.True(backend.IsDisposed);
    }

    [Fact]
    public async Task A_lost_device_fails_what_runs_and_the_next_request_loads_the_model_again()
    {
        ManualClock clock = new();
        List<ScriptedBackend> backends = [];
        GenerationSizes sizes = new(2, 128, 512, 128);
        using GenerationRunner runner = TinyLanguage.Runner(
            Create(),
            sizes,
            load: () => TinyLanguage.Model(Create(), sizes),
            clock: clock
        );
        GenerationOptions options = new() { MaxTokens = 10 };
        string expected = (await runner.AnswerAsync(Prompt(1, 30), options)).Result.Text;

        LoseAt(backends[0], step: 4);
        GenerationResult lost = (await runner.AnswerAsync(Prompt(1, 30), options)).Result;

        // What was written before stays.
        Assert.Equal(("The model failed: The card is lost.", expected[..3]), (lost.Error, lost.Text));
        Assert.Equal((GenerationEnd.Failed, GenerationFailure.Model, 3), (lost.End, lost.Failure, lost.AnswerTokens));

        clock.Advance(TimeSpan.FromSeconds(30));
        GenerationResult again = (await runner.AnswerAsync(Prompt(1, 30), options)).Result;
        // Nothing of the old cache is used.
        Assert.Equal((expected, 0, 2), (again.Text, again.CachedTokens, backends.Count));
        // The answer of a lost device can be there before its model is given back, but that of the next model cannot.
        Assert.True(backends[0].IsDisposed);

        LoseAt(backends[1], step: 1);
        GenerationResult[] gone =
        [
            .. (await Task.WhenAll(Enumerable.Range(0, 5).Select(i => runner.AnswerAsync(Prompt(i, 30), options)))).Select(
                answer => answer.Result
            ),
            (await runner.AnswerAsync(Prompt(1, 30), options)).Result,
        ];
        Assert.All(gone, result => Assert.Equal((GenerationFailure.Model, 30), (result.Failure, result.PromptTokens)));
        Assert.EndsWith("It was the second failure within a minute, so the model is not loaded again.", gone[^1].Error);
        Assert.Equal(2, backends.Count);

        ScriptedBackend Create()
        {
            backends.Add(TinyLanguage.Mixes());
            return backends[^1];
        }

        static void LoseAt(ScriptedBackend backend, int step) =>
            backend.BeforeStep = () =>
            {
                if (--step <= 0)
                    throw new ComputeDeviceException("The card is lost.");
            };
    }

    [Fact]
    public async Task Numbers_that_are_none_fail_one_answer_and_leave_nothing_behind()
    {
        bool isBroken = true;
        ScriptedBackend backend = new(
            (text, logits) =>
            {
                if (isBroken && text[0] == 3)
                    logits.AsSpan().Fill(float.NaN);
                else
                    logits[5] = 1;
            }
        );
        using GenerationRunner runner = TinyLanguage.Runner(backend);
        GenerationPrompt damaged = new([3, .. Prompt(1, 30).Tokens]);

        (GenerationResult Result, List<GenerationUpdate>)[] both = await Task.WhenAll(
            runner.AnswerAsync(damaged, new() { MaxTokens = 5 }),
            runner.AnswerAsync(Abc, new() { MaxTokens = 5 })
        );

        Assert.Equal("The model failed: what it gives for the next token are no numbers.", both[0].Result.Error);
        Assert.Equal("!!!!!", both[1].Result.Text);
        isBroken = false;
        Assert.Equal(0, (await runner.AnswerAsync(damaged, new() { MaxTokens = 5 })).Result.CachedTokens);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task A_text_that_fails_a_step_leaves_the_others_of_it_alone(int written)
    {
        // As the processor does, which finds the numbers while it computes.
        ScriptedBackend mixes = TinyLanguage.Mixes();
        ScriptedBackend backend = TinyLanguage.Mixes(text =>
        {
            if (text[0] == 3 && text.Length >= 20 + written)
                throw new NotFiniteNumberException("Product 'x' was given a value that is not finite.");
        });
        GenerationPrompt[] prompts = [.. Enumerable.Range(1, 3).Select(seed => Prompt(seed, 20))];
        prompts[1].Tokens[0] = 3;
        List<GenerationResult> alone = [];
        using (GenerationRunner fresh = TinyLanguage.Runner(mixes))
            foreach (GenerationPrompt prompt in prompts)
                alone.Add((await fresh.AnswerAsync(prompt, Sampled)).Result);
        using ManualResetEventSlim go = new();
        backend.BeforeStep = () => go.Wait(Cancellation);
        using GenerationRunner runner = TinyLanguage.Runner(backend);

        Task<(GenerationResult Result, List<GenerationUpdate>)>[] answers =
        [
            runner.AnswerAsync(Prompt(9, 5), new() { MaxTokens = 2 }),
            .. prompts.Select(prompt => runner.AnswerAsync(prompt, Sampled)),
        ];
        go.Set();
        GenerationResult[] results = [.. (await Task.WhenAll(answers)).Select(answer => answer.Result).Skip(1)];

        Assert.Equal((alone[0], alone[2]), (results[0], results[2]));
        Assert.Equal("The model failed: Product 'x' was given a value that is not finite.", results[1].Error);
        Assert.Equal((GenerationEnd.Failed, 20, written), (results[1].End, results[1].PromptTokens, results[1].AnswerTokens));
        Assert.Equal(alone[1].Text[..written], results[1].Text);
        Assert.Equal(0, (await runner.AnswerAsync(prompts[1], Sampled)).Result.CachedTokens);
    }

    [Fact]
    public async Task A_request_that_cannot_begin_gives_its_slot_back()
    {
        using GenerationRunner runner = TinyLanguage.Runner(TinyLanguage.Mixes(), new GenerationSizes(1, 128, 512, 128));
        // Without a grammar the constraint throws when the answer is to begin.
        GenerationOptions broken = new() { Constraint = new OutputConstraint(null!) };

        await Assert.ThrowsAsync<NullReferenceException>(() => runner.AnswerAsync(Abc, broken));
        (GenerationResult result, _) = await runner
            .AnswerAsync(Abc, new() { MaxTokens = 2 })
            .WaitAsync(TimeSpan.FromSeconds(20), Cancellation);

        Assert.Equal(2, result.AnswerTokens);
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static GenerationPrompt Abc => new(TinyLanguage.Tokens("abc"));

    private static GenerationSettings NoEnd => new();

    private static GenerationPrompt Prompt(int seed, int length)
    {
        Random random = new(seed);
        return new GenerationPrompt([.. Enumerable.Range(0, length).Select(_ => random.Next(4, 92))]);
    }

    // All that an answer says, with the numbers that tell apart texts of the same length.
    private static int[] TextOf(GenerationResult result)
    {
        Assert.Null(result.Error);
        return [result.AnswerTokens, (int)result.End, .. (result.Reasoning + "|" + result.Text).Select(c => (int)c)];
    }
}
