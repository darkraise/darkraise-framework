using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Darkraise.Inference;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Running;
using Darkraise.Inference.Templates;
using Darkraise.Inference.Vulkan;
using Darkraise.Llm;
using Darkraise.Tests.Inference.Compute;
using Darkraise.Tests.Inference.Vulkan;

namespace Darkraise.Tests.Inference.Running;

/// <summary>Texts of a model whose layers keep a state that cannot be cut back.</summary>
public sealed class RecurrentLanguageTests
{
    // Only behind the last question the reasoning stays, as in the template of Qwen3.5.
    private const string Template =
        "{# <tool_call> arguments #}{% for t in tools or [] %}{{ t.function | tojson }}{% endfor %}"
        + "{% set ns = namespace(last=0) %}"
        + "{% for m in messages %}{% if m.role == 'user' %}{% set ns.last = loop.index0 %}{% endif %}{% endfor %}"
        + "{% for m in messages %}{{ m.role }}:"
        + "{% if m.role == 'assistant' and loop.index0 > ns.last %}<think>{{ m.reasoning_content }}</think>GAP{% endif %}"
        + "{{ m.content }}"
        + "{% for c in m.tool_calls or [] %}<tool_call>\n{{ c.function | tojson }}\n</tool_call>{% endfor %}|{% endfor %}"
        + "{% if add_generation_prompt %}"
        + AnswerMark
        + "{% endif %}";

    // A network of the corpus.
    private const string Real = "qwen3_5-wrapped";

    private const string AnswerMark = "assistant:<think>";

    private static readonly GenerationOptions Short = new() { MaxTokens = 12, Temperature = 0 };

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task The_next_turn_begins_where_the_last_answer_did(int sequences)
    {
        ScriptedBackend backend = TinyLanguage.Mixes();
        using LanguageModel model = Model(backend, sequences);
        List<TemplateMessage> messages = [new("user", "how are birds so light?")];
        int start = 0;
        for (int turn = 0; turn < 4; turn++)
        {
            int before = backend.Steps.Sum(step => step.Rows);

            GenerationResult result = await AnswerAsync(model, messages);

            Assert.Equal(await AnswerAlone(messages), result with { CachedTokens = 0 });
            Assert.Equal(start, result.CachedTokens);
            Assert.Equal(result.PromptTokens - start + result.AnswerTokens - 1, backend.Steps.Sum(step => step.Rows) - before);
            start = LengthOf(messages);
            messages.AddRange([new("assistant", "their bones are thin."), new("user", "and the large ones?")]);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task The_third_question_begins_behind_the_system_text(int sequences)
    {
        string system = string.Concat(Enumerable.Repeat("answer in few words. ", 5));
        using LanguageModel model = Model(TinyLanguage.Mixes(), sequences);
        List<int> cached = [];
        foreach (string question in new[] { "what is red?", "what is blue?", "name a bird.", "who are you?" })
        {
            TemplateMessage[] messages = [new("system", system), new("user", question)];
            GenerationResult result = await AnswerAsync(model, messages);
            Assert.Equal(await AnswerAlone(messages), result with { CachedTokens = 0 });
            cached.Add(result.CachedTokens);
        }

        int behind = $"system:{system}|user:".Length;
        Assert.Equal([0, 0, behind, behind], cached);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task The_third_text_begins_behind_a_long_instruction(int sequences, bool isMessage)
    {
        string instruction = string.Concat(Enumerable.Repeat("translate the text. ", 10));
        Assert.Equal(200, instruction.Length);
        using LanguageModel model = Model(TinyLanguage.Mixes(), sequences);
        List<int> cached = [];
        foreach (string text in new[] { "a red house", "the blue sea", "my old friend" })
            cached.Add((await AskAsync(instruction + text)).CachedTokens);

        Assert.Equal([0, 0, 200 + (isMessage ? "user:".Length : 0)], cached);

        async Task<GenerationResult> AskAsync(string text)
        {
            if (isMessage)
                return await model.AskAsync(text, Short, Token);
            GenerationResult? result = null;
            await foreach (GenerationUpdate update in model.StreamAsync(text, Short, Token))
                result = update.Result;
            return result!;
        }
    }

    [Theory]
    // What the history says is what the model wrote, or has a line break more.
    [InlineData("")]
    [InlineData("\n\n")]
    public async Task The_question_behind_many_tool_rounds_begins_where_the_first_of_them_did(string gap)
    {
        const int rounds = 4;
        const string thought = "i have to look at the list again, because the last one was not the right one yet.";
        List<int> prompts = [];
        ScriptedBackend backend = new(
            (text, logits) =>
            {
                int start = Array.LastIndexOf(text, TinyLanguage.ReasoningStart) + 1;
                if (start == text.Length)
                    prompts.Add(text.Length);
                int[] answer = ToolLanguage.Tokens(
                    prompts.Count <= rounds
                        ? $"{thought}›«\n{{\"name\": \"look\", \"arguments\": {{\"n\": {prompts.Count}}}}}\n»$"
                        : "now i know.›it is red.$"
                );
                logits[answer[text.Length - start]] = 1;
            }
        );
        using LanguageModel model = Model(backend, sequences: 1, gap);
        using IChatClient client = model.AsChatClient();
        JsonObject schema = JsonNode
            .Parse("""{"type":"object","properties":{"n":{"type":"integer"}},"required":["n"]}""")!
            .AsObject();
        ChatTool tool = new("look", "", schema, (_, _) => Task.FromResult(ToolOutput.FromText("nothing here")));
        ChatSession session = new(client, new() { Chat = new() { Tools = [tool] } });

        ChatResponse first = await session.SendAsync("which one is it?", Token),
            second = await session.SendAsync("are you sure?", Token);

        Assert.Equal(("it is red.", "it is red."), (first.Text, second.Text));
        Assert.Equal(rounds + 2, prompts.Count);
        Assert.Equal(prompts[0] - (AnswerMark.Length - "<think>".Length + 1), second.Usage!.CacheReadTokens);
    }

    [Theory]
    [InlineData("script", RecurrentLanguage.Id, 512, 128)]
    [InlineData("script", RecurrentLanguage.Id, 8, 3)]
    [InlineData("CPU", RecurrentLanguage.Id, 512, 1)]
    [InlineData("CPU", RecurrentLanguage.Id, 9, 7)]
    [InlineData("CPU", Real, 512, 1)]
    [InlineData("CPU", Real, 9, 7)]
    [InlineData("CPU", "qwen3_5", 512, 128)]
    [InlineData("card", RecurrentLanguage.Id, 512, 128)]
    [InlineData("card", RecurrentLanguage.Id, 9, 7)]
    [InlineData("card", Real, 9, 7)]
    public async Task A_text_has_the_same_answer_alone_and_among_seven_others(
        string device,
        string id,
        int stepRows,
        int promptRows
    )
    {
        GenerationPrompt[] prompts = [.. Enumerable.Range(0, 8).Select(i => Prompt(i, 3 + 11 * i, answerStart: 10 * i))];
        GenerationOptions[] options = [.. prompts.Select((_, i) => Short with { MaxTokens = 12 + i })];
        List<GenerationResult> alone = [];
        for (int i = 0; i < prompts.Length; i++)
        {
            using GenerationRunner runner = Runner(Backend(device), 1, id);
            alone.Add(
                (await runner.AnswerAsync(prompts[i] with { AnswerStart = 0 }, options[i])).Result with
                {
                    CachedTokens = 0,
                }
            );
        }

        using GenerationRunner shared = TinyLanguage.Runner(
            Backend(device),
            new GenerationSizes(8, 128, stepRows, promptRows),
            id,
            new()
        );
        // The second time each begins somewhere in the first.
        for (int round = 0; round < 2; round++)
        {
            (GenerationResult Result, List<GenerationUpdate>)[] together = await Task.WhenAll(
                prompts.Select((prompt, i) => shared.AnswerAsync(prompt, options[i]))
            );
            Assert.Equal(alone, together.Select(answer => answer.Result with { CachedTokens = 0 }));
            Assert.Equal(round == 1, together.Sum(answer => answer.Result.CachedTokens) >= 100);
        }

        Assert.Equal(8, alone.Select(result => result.Reasoning + "|" + result.Text).Distinct().Count());
    }

    [Theory]
    [InlineData("script", RecurrentLanguage.Id)]
    [InlineData("CPU", RecurrentLanguage.Id)]
    [InlineData("CPU", Real)]
    [InlineData("card", RecurrentLanguage.Id)]
    [InlineData("card", Real)]
    public async Task Beginnings_are_used_again_forked_and_cut_at_saved_places(string device, string id)
    {
        int[] text = Prompt(3, 60).Tokens;
        GenerationPrompt[] prompts =
        [
            new(text) { AnswerStart = 40 },
            // It parts behind the saved place, and goes on from it.
            new([.. text[..45], .. Prompt(4, 20).Tokens]),
            // It parts before the place.
            new([.. text[..39], .. Prompt(5, 20).Tokens]),
            new(text),
        ];
        List<GenerationResult> expected = [];
        foreach (GenerationPrompt prompt in prompts)
        {
            using GenerationRunner fresh = Runner(Backend(device), 1, id);
            expected.Add((await fresh.AnswerAsync(prompt, Short)).Result);
        }

        using GenerationRunner runner = Runner(Backend(device), 2, id);
        List<int> cached = [];
        for (int i = 0; i < prompts.Length; i++)
        {
            GenerationResult result = (await runner.AnswerAsync(prompts[i], Short)).Result;
            Assert.Equal(expected[i], result with { CachedTokens = 0 });
            cached.Add(result.CachedTokens);
        }

        Assert.Equal([0, 40, 0, 40], cached);

        // A text that still runs is forked.
        using ManualResetEventSlim started = new(),
            go = new();
        WatchedBackend watched = new(Backend(device), step =>
        {
            if (step != 4)
                return;
            started.Set();
            go.Wait(Token);
        });
        using GenerationRunner forking = Runner(watched, 2, id);
        Task<(GenerationResult Result, List<GenerationUpdate>)> running = forking.AnswerAsync(prompts[0], Short);
        started.Wait(Token);
        Task<(GenerationResult Result, List<GenerationUpdate>)> forked = forking.AnswerAsync(prompts[1], Short);
        go.Set();

        Assert.Equal(expected[1] with { CachedTokens = 40 }, (await forked).Result);
        Assert.Equal(expected[0], (await running).Result);
        // Keys and values of the one layer with attention; cells are shared.
        Assert.Equal([new RowCopy(0, 128, 40), new RowCopy(0, 128, 40)], watched.Copies);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task A_text_that_fails_a_step_leaves_the_three_others_alone(int written)
    {
        GenerationPrompt[] prompts = [.. Enumerable.Range(1, 4).Select(seed => Prompt(seed, 30, answerStart: 20))];
        prompts[1].Tokens[0] = 3;
        ScriptedBackend backend = TinyLanguage.Mixes(text =>
        {
            if (text[0] == 3 && text.Length >= 30 + written)
                throw new NotFiniteNumberException("Product 'x' was given a value that is not finite.");
        });
        using ManualResetEventSlim go = new();
        backend.BeforeStep = () => go.Wait(Token);
        using GenerationRunner runner = Runner(backend, 4);

        Task<(GenerationResult Result, List<GenerationUpdate>)>[] answers =
        [
            .. prompts.Select(prompt => runner.AnswerAsync(prompt, Short)),
        ];
        go.Set();
        GenerationResult[] results = [.. (await Task.WhenAll(answers)).Select(answer => answer.Result)];

        foreach (int i in new[] { 0, 2, 3 })
            Assert.Equal(AnswerOf(prompts[i].Tokens), (results[i].Reasoning, results[i].Text));
        Assert.Equal((GenerationEnd.Failed, written), (results[1].End, results[1].AnswerTokens));
        Assert.Equal(0, (await runner.AnswerAsync(prompts[1], Short)).Result.CachedTokens);
    }

    [Theory]
    [InlineData("CPU")]
    [InlineData("card")]
    public async Task A_step_that_fails_changes_no_later_answer_of_the_network(string device)
    {
        GenerationSizes sizes = new(2, 128, 512, 128);
        GenerationPrompt prompt = Prompt(1, 50, answerStart: 40);
        GenerationResult expected;
        using (GenerationRunner fresh = Runner(Backend(device), 2, Real))
            expected = (await fresh.AnswerAsync(prompt, Short)).Result;
        foreach (bool isLost in new[] { false, true })
        {
            int steps = 0;
            WatchedBackend failing = new(Backend(device), _ =>
            {
                if (++steps == 16)
                    throw isLost
                        ? new ComputeDeviceException("The card is lost.")
                        : new NotFiniteNumberException("It is no number.");
            });
            using GenerationRunner runner = TinyLanguage.Runner(failing, sizes, Real, new(), () =>
                TinyLanguage.Model(Backend(device), sizes, Real)
            );
            Assert.Equal(expected, (await runner.AnswerAsync(prompt, Short)).Result);

            GenerationResult failed = (await runner.AnswerAsync(prompt, Short)).Result,
                again = (await runner.AnswerAsync(prompt, Short)).Result,
                used = (await runner.AnswerAsync(prompt, Short)).Result;

            Assert.Equal((GenerationFailure.Model, 40), (failed.Failure, failed.CachedTokens));
            Assert.Equal(expected, again with { CachedTokens = 0 });
            Assert.Equal(expected with { CachedTokens = 40 }, used);
        }
    }

    [Fact]
    public async Task A_lost_device_changes_no_later_answer()
    {
        GenerationSizes sizes = new(2, 128, 512, 128);
        ScriptedBackend lost = TinyLanguage.Mixes();
        using GenerationRunner runner = TinyLanguage.Runner(lost, sizes, RecurrentLanguage.Id, new(), () =>
            RecurrentLanguage.Model(TinyLanguage.Mixes(), sizes)
        );
        GenerationPrompt prompt = Prompt(1, 50, answerStart: 40);
        (string?, string) expected = AnswerOf(prompt.Tokens);
        await runner.AnswerAsync(prompt, Short);
        int step = 0;
        lost.BeforeStep = () =>
        {
            if (++step == 4)
                throw new ComputeDeviceException("The card is lost.");
        };

        GenerationResult failed = (await runner.AnswerAsync(prompt, Short)).Result,
            again = (await runner.AnswerAsync(prompt, Short)).Result,
            used = (await runner.AnswerAsync(prompt, Short)).Result;

        Assert.Equal((GenerationFailure.Model, 40), (failed.Failure, failed.CachedTokens));
        Assert.Equal((expected, 0), ((again.Reasoning, again.Text), again.CachedTokens));
        Assert.Equal((expected, 40), ((used.Reasoning, used.Text), used.CachedTokens));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task A_thousand_requests_leave_no_cell_behind(int sequences)
    {
        ScriptedBackend backend = TinyLanguage.Mixes(text =>
        {
            if (text[0] == 3 && text.Length % 7 == 0)
                throw new NotFiniteNumberException("Product 'x' was given a value that is not finite.");
        });
        using GenerationModel model = RecurrentLanguage.Model(backend, new GenerationSizes(sequences, 400, 64, 24));
        GenerationScheduler scheduler = new(model, new GenerationVocabulary(TinyLanguage.Tokenizer, [TinyLanguage.End]));
        KeyValueCache cache = CacheOf(scheduler);
        TextCells cells = CellsOf(cache)!;
        int most = 0;
        backend.BeforeStep = () => most = Math.Max(most, cells.InUse);
        Random random = new(5);
        int[][] beginnings = [.. Enumerable.Range(0, 7).Select(seed => Prompt(seed, 40 + 40 * seed).Tokens)];
        beginnings[6][0] = 3;
        int failed = 0,
            dropped = 0,
            cached = 0;

        using (GenerationQueue queue = new(scheduler.Run))
            await Parallel.ForEachAsync(
                Enumerable.Range(0, 1000).Select(_ => random.Next()),
                new ParallelOptions { MaxDegreeOfParallelism = 2 * sequences, CancellationToken = Token },
                async (seed, _) => await AnswerAsync(queue, new Random(seed))
            );

        Assert.True(failed > 10 && dropped > 10 && cached > 1000, $"{failed} failed, {dropped} dropped, {cached} cached");
        Assert.Equal(4 * sequences, cells.Count);
        Assert.InRange(most, 2 * sequences, 4 * sequences);
        // What is left belongs to beginnings, and goes with them.
        for (int i = 0; i < sequences; i++)
            cache.Take([90, 91, i + 4]);
        Assert.Equal(0, cells.InUse);

        async Task AnswerAsync(GenerationQueue queue, Random random)
        {
            int[] beginning = beginnings[random.Next(7)];
            int[] tokens =
            [
                .. beginning[..random.Next(1, beginning.Length + 1)],
                .. Prompt(random.Next(3), random.Next(1, 60)).Tokens,
            ];
            using CancellationTokenSource stop = new();
            GenerationRequest request = new(
                new GenerationPrompt(tokens)
                {
                    AnswerStart = random.Next(tokens.Length + 1),
                    TextStarts = [.. new[] { random.Next(tokens.Length), random.Next(tokens.Length) }.Order()],
                    EndsWithToolResult = random.Next(3) == 0,
                },
                new() { MaxTokens = random.Next(1, 9) },
                new SamplingSettings(),
                stop.Token
            );
            Task<GenerationResult> answer = queue.Add(request);
            if (random.Next(10) == 0)
                await stop.CancelAsync();
            try
            {
                GenerationResult result = await answer;
                Interlocked.Add(ref cached, result.CachedTokens);
                if (tokens[0] == 3 && !result.IsSuccess)
                    Interlocked.Increment(ref failed);
                else
                    Assert.Equal(AnswerOf(tokens, request.Options.MaxTokens!.Value), (result.Reasoning, result.Text));
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                Interlocked.Increment(ref dropped);
            }
        }
    }

    [Fact]
    public void The_memory_of_the_cells_counts()
    {
        using FakeBackend backend = new("small", "There is no room.");

        (GenerationSizes sizes, _) = GenerationModel.Fit(
            new TransformerBuilder(RecurrentLanguage.Spec),
            new GenerationSizes(4, 100, 512, 128),
            backend,
            RecurrentLanguage.Weights()
        );

        Assert.Equal(1, sizes.Sequences);
        // It was last asked for two texts. Four value heads of eight columns, and three rows of 64 columns before the convolution.
        Assert.Equal(
            [
                new StateRequest("cache_k.2", TensorType.F16, 200, 8),
                new StateRequest("cache_v.2", TensorType.F16, 200, 8),
                .. new[] { 0, 1, 3 }.SelectMany(layer =>
                    new[]
                    {
                        new StateRequest($"text_inputs.{layer}", TensorType.F32, 8, 192),
                        new StateRequest($"text_rule.{layer}", TensorType.F32, 8, 256),
                    }
                ),
            ],
            backend.Asked!.States
        );
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_cache")]
    private static extern ref KeyValueCache CacheOf(GenerationScheduler scheduler);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "<cells>P")]
    private static extern ref TextCells? CellsOf(KeyValueCache cache);

    private static IComputeBackend Backend(string device) =>
        device switch
        {
            "script" => TinyLanguage.Mixes(),
            "card" => new VulkanBackend(RealCard.Open(), fullGroups: 1),
            _ => new CpuBackend(threads: 3),
        };

    private static GenerationRunner Runner(IComputeBackend backend, int sequences, string id = RecurrentLanguage.Id) =>
        TinyLanguage.Runner(backend, new GenerationSizes(sequences, 128, 512, 128), id, new());

    private static LanguageModel Model(IComputeBackend backend, int sequences, string gap = "") =>
        new(
            TinyLanguage.Runner(
                backend,
                new GenerationSizes(sequences, 4096, 512, 128),
                RecurrentLanguage.Id,
                tokenizer: ToolLanguage.Tokenizer
            ),
            ToolLanguage.Tokenizer,
            new ConversationWriter(
                ChatTemplate.Parse(Template.Replace("GAP", gap), InferenceLimits.Default, Token),
                new Dictionary<string, string>(),
                TimeProvider.System
            ),
            hasOwnTemplate: true
        );

    private static async Task<GenerationResult> AnswerAsync(LanguageModel model, IReadOnlyList<TemplateMessage> messages)
    {
        GenerationResult? result = null;
        await foreach (GenerationUpdate update in model.AnswerAsync(messages, [], Short, Token))
            result = update.Result;
        Assert.Null(result!.Error);
        return result;
    }

    private static async Task<GenerationResult> AnswerAlone(IReadOnlyList<TemplateMessage> messages)
    {
        using LanguageModel model = Model(TinyLanguage.Mixes(), sequences: 1);
        return await AnswerAsync(model, messages);
    }

    /// <summary>The tokens of a conversation without reasoning up to where the model begins its answer.</summary>
    private static int LengthOf(IEnumerable<TemplateMessage> messages) =>
        messages.Sum(message => $"{message.Role}:{message.Content}|".Length);

    private static GenerationPrompt Prompt(int seed, int length, int answerStart = 0)
    {
        Random random = new(seed);
        return new([.. Enumerable.Range(0, length).Select(_ => random.Next(4, 92))]) { AnswerStart = answerStart };
    }

    /// <summary>What <see cref="TinyLanguage.Mixes"/> writes behind a prompt.</summary>
    private static (string? Reasoning, string Text) AnswerOf(int[] prompt, int? tokens = null)
    {
        List<int> text = [.. prompt];
        float[] logits = new float[96];
        Action<int[], float[]> script = ScriptOf(TinyLanguage.Mixes());
        for (int i = 0; i < (tokens ?? Short.MaxTokens); i++)
        {
            script([.. text], logits);
            text.Add(Probabilities.IndexOfLargest(logits));
        }

        return (null, TinyLanguage.Tokenizer.Decode(text[prompt.Length..]));
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_script")]
    private static extern ref Action<int[], float[]> ScriptOf(ScriptedBackend backend);
}
