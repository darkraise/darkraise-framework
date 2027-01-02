using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Darkraise.Llm;
using Darkraise.Tests.Llm;
using Darkraise.Translation;

namespace Darkraise.Tests.Translation;

public sealed partial class ChatTranslatorTests
{
    private const string Instructions = "Translate the user's text from Russian to English. Answer with the translation alone.";
    private const string KeepTokens = "Keep every tag and placeholder exactly as it is.";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [GeneratedRegex(@"<[^<>]*>|\[[pd]\d+(:[^\]]*)?\]|\{[^{}]*\}")]
    private static partial Regex GameTokens { get; }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n")]
    public async Task An_empty_text_comes_back_without_a_call(string text)
    {
        using var client = new ScriptedChatClient();

        var result = await new ChatTranslator(client).TranslateAsync(Russian(text), Token);

        Assert.True(result.IsSuccessful);
        Assert.Equal(text, result.TargetText);
        Assert.Empty(client.Requests);
    }

    [Fact]
    public async Task A_text_is_sent_alone_under_the_instructions()
    {
        using var client = new ScriptedChatClient().Answer("Hello, ranger!");

        var result = await new ChatTranslator(client).TranslateAsync(Russian("Привет, рейнджер!"), Token);

        Assert.Null(result.Error);
        Assert.Equal(
            (Languages.Russian, Languages.English, "Привет, рейнджер!", "Hello, ranger!"),
            (result.SourceLanguage, result.TargetLanguage, result.SourceText, result.TargetText)
        );
        var request = Assert.Single(client.Requests);
        Assert.Equal(Instructions, request.Options?.System);
        Assert.Equal(["Привет, рейнджер!"], TextsOf(request));
    }

    [Fact]
    public async Task The_options_reach_the_request()
    {
        using var client = new ScriptedChatClient().Answer("Take [p1] credits.");
        var translator = new ChatTranslator(
            client,
            new ChatTranslatorOptions
            {
                Instructions = "Quest text of a space game. Keep it short and lively.",
                ProtectedText = GameTokens,
                Chat = new ChatOptions
                {
                    Model = "qwen3",
                    Reasoning = ReasoningEffort.None,
                    PromptCache = PromptCache.Brief,
                },
            }
        );

        await translator.TranslateAsync(Russian("Возьмите [p1] кредитов."), Token);

        var options = Assert.Single(client.Requests).Options;
        Assert.Equal($"{Instructions}\nQuest text of a space game. Keep it short and lively.\n{KeepTokens}", options?.System);
        Assert.Equal(
            ("qwen3", ReasoningEffort.None, PromptCache.Brief),
            (options?.Model, options?.Reasoning, options?.PromptCache)
        );
    }

    [Fact]
    public async Task A_message_names_the_terms_that_its_text_holds()
    {
        using var client = new ScriptedChatClient().Answer("A space ranger flies to the Malocs.").Answer("Money");
        var translator = new ChatTranslator(client, new ChatTranslatorOptions { Glossary = Glossary() });

        await translator.TranslateAsync(Russian("Космического РЕЙНДЖЕРА ждут малоки."), Token);
        await translator.TranslateAsync(Russian("Деньги"), Token);

        Assert.Equal(
            """
            Use these translations and do not repeat them:
            космический рейнджер = space ranger
            Малоки = the Malocs

            Text:
            Космического РЕЙНДЖЕРА ждут малоки.
            """,
            TextsOf(client.Requests[0]).Single()
        );
        Assert.Equal(["Деньги"], TextsOf(client.Requests[1]));
        Assert.Equal(Instructions, client.Requests[0].Options?.System);
    }

    [Fact]
    public async Task A_tag_with_the_name_of_a_term_does_not_hold_the_term()
    {
        using var client = new ScriptedChatClient().Answer("Привет, <Player>!").Answer("<Player> ждёт игрока");
        var translator = new ChatTranslator(
            client,
            new ChatTranslatorOptions { Glossary = [new GlossaryTerm("Player", "Игрок")], ProtectedText = GameTokens }
        );

        await translator.TranslateAsync(English("Hello, <Player>!"), Token);
        await translator.TranslateAsync(English("<Player> waits for a player"), Token);

        Assert.Equal(["Hello, <Player>!"], TextsOf(client.Requests[0]));
        Assert.Contains("Player = Игрок", TextsOf(client.Requests[1]).Single());

        static TranslationInput English(string text) => new(Languages.English, Languages.Russian, text);
    }

    [Fact]
    public async Task A_change_of_the_options_does_not_reach_the_translator()
    {
        using var client = new ScriptedChatClient().Answer("Hello");
        var extra = new JsonObject { ["service_tier"] = "flex" };
        var translator = new ChatTranslator(client, new ChatTranslatorOptions { Chat = new ChatOptions { ExtraBody = extra } });

        extra.Clear();
        await translator.TranslateAsync(Russian("Привет"), Token);

        Assert.Equal("flex", client.Requests[0].Options!.ExtraBody!["service_tier"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_prompt_of_its_own_is_all_that_is_sent()
    {
        using var client = new ScriptedChatClient().Answer("Hello, <Ranger>!");
        var translator = new ChatTranslator(
            client,
            new ChatTranslatorOptions
            {
                Instructions = "Dialogue",
                Glossary = Glossary(),
                ProtectedText = GameTokens,
                Prompt = (input, terms) => $"""
                Reference the following translations:
                {string.Join('\n', terms.Select(term => $"{term.Source} translates to {term.Target}"))}

                Translate the following text into {input.TargetLanguage}. Note that you must ONLY output the translated result without any additional explanation:

                {input.SourceText}
                """,
                Chat = new ChatOptions { Temperature = 0.7, TopP = 0.6 },
            }
        );

        var result = await translator.TranslateAsync(Russian("Привет, рейнджер <Ranger>!"), Token);

        Assert.True(result.IsSuccessful);
        var request = Assert.Single(client.Requests);
        Assert.Null(request.Options?.System);
        Assert.Equal((0.7, 0.6), (request.Options?.Temperature, request.Options?.TopP));
        Assert.Equal(
            """
            Reference the following translations:
            космический рейнджер translates to space ranger

            Translate the following text into English. Note that you must ONLY output the translated result without any additional explanation:

            Привет, рейнджер <Ranger>!
            """,
            TextsOf(request).Single()
        );
    }

    [Theory]
    [InlineData("Привет", "\n Hello \n", "Hello")]
    [InlineData("  Привет\r\n", "Hello", "  Hello\r\n")]
    [InlineData("\tПривет", "Hello\n", "\tHello")]
    public async Task The_outer_white_space_is_that_of_the_text(string text, string answer, string expected)
    {
        using var client = new ScriptedChatClient().Answer(answer);

        var result = await new ChatTranslator(client).TranslateAsync(Russian(text), Token);

        Assert.Equal(expected, result.TargetText);
    }

    [Theory]
    [InlineData("У вас [p3] кредитов", "You have [p3] credits")]
    [InlineData("<clr>Награда<clrEnd>: <Money>", "<clr>Reward<clrEnd>: <Money>")]
    [InlineData("Летите с <FromPlanet> на <ToStar> до <Date>", "By <Date>, fly to <ToStar> from <FromPlanet>")]
    [InlineData("Осталось <> дней, {[p1]*2+1} или [d2:[p1]+1]", "[d2:[p1]+1] or {[p1]*2+1}, <> days left")]
    public async Task Tokens_may_move_but_all_of_them_stay(string text, string answer)
    {
        using var client = new ScriptedChatClient().Answer(answer);

        var result = await Protecting(client).TranslateAsync(Russian(text), Token);

        Assert.Equal((null, answer), (result.Error, result.TargetText));
        Assert.Single(client.Requests);
    }

    [Theory]
    [InlineData("Долг: [p1]", "Debt: 100", "Missing: [p1].")]
    [InlineData("Долг: [p1]", "Debt: [p2]", "Missing: [p1]. Not in the text: [p2].")]
    [InlineData("<clr>Долг<clrEnd>", "<CLR>Debt<clrEnd>", "Missing: <clr>. Not in the text: <CLR>.")]
    [InlineData("<Ranger> и <Ranger>", "Both are <Ranger>", "Missing: <Ranger>.")]
    [InlineData("Долг: {[p1]*2}", "Debt: {[p1]*2} {[p1]*2} <br>", "Not in the text: {[p1]*2}, <br>.")]
    public async Task A_changed_token_is_asked_for_once_more(string text, string answer, string difference)
    {
        var native = new ProviderContent("scripted", JsonElement.Parse("""{"signature":"EqQBCgIYAhIM"}"""));
        var wrong = new ChatResponse
        {
            Message = ChatMessage.Assistant(answer) with { Native = native },
            FinishReason = ChatFinishReason.Stop,
        };
        using var client = new ScriptedChatClient().Answer(wrong).Answer(text);

        var result = await Protecting(client).TranslateAsync(Russian(text), Token);

        Assert.Equal((null, text), (result.Error, result.TargetText));
        Assert.Equal([text], TextsOf(client.Requests[0]));
        Assert.Equal(
            [
                text,
                answer,
                $"Every tag and placeholder has to stay exactly as it is. {difference} Answer again with the whole translation alone.",
            ],
            TextsOf(client.Requests[1])
        );
        Assert.Same(native, client.Requests[1].Messages[1].Native);
        Assert.Equal(client.Requests[0].Options, client.Requests[1].Options);
    }

    [Fact]
    public async Task A_second_translation_with_changed_tokens_is_an_error_that_lists_them()
    {
        using var client = new ScriptedChatClient().Answer("Debt").Answer("Debt: <Money>");

        var result = await Protecting(client).TranslateAsync(Russian("Долг: [p1], [p1]"), Token);

        Assert.False(result.IsSuccessful);
        Assert.Null(result.TargetText);
        Assert.Equal(
            "The translation did not keep the tags and placeholders of the text. Missing: [p1], [p1]. Not in the text: <Money>.",
            result.Error
        );
        Assert.Equal(2, client.Requests.Count);
    }

    [Fact]
    public async Task A_pattern_that_can_match_nothing_protects_only_what_it_finds()
    {
        using var client = new ScriptedChatClient().Answer("You have 30 credits");
        var translator = new ChatTranslator(client, new ChatTranslatorOptions { ProtectedText = new Regex("[0-9]*") });

        var result = await translator.TranslateAsync(Russian("У вас 30 кредитов"), Token);

        Assert.Equal("You have 30 credits", result.TargetText);
    }

    [Fact]
    public async Task An_answer_on_which_the_pattern_runs_out_of_time_is_an_error()
    {
        using var client = new ScriptedChatClient().Answer(new string('a', 5_000) + "!");
        var explosive = new Regex("(a+)+b", RegexOptions.None, TimeSpan.FromMilliseconds(20));
        var translator = new ChatTranslator(client, new ChatTranslatorOptions { ProtectedText = explosive });

        var result = await translator.TranslateAsync(Russian("Привет"), Token);

        Assert.False(result.IsSuccessful);
        Assert.Null(result.TargetText);
    }

    public static TheoryData<ChatResponse, string> Failures =>
        new()
        {
            {
                new ChatResponse { Error = new LlmError(LlmErrorKind.RateLimited, "Slow down.") },
                "Slow down."
            },
            {
                new ChatResponse
                {
                    Message = ChatMessage.Assistant("I can't help with that."),
                    FinishReason = ChatFinishReason.Refusal,
                    Error = new LlmError(LlmErrorKind.Refused, "The model refused."),
                },
                "The model refused."
            },
            {
                new ChatResponse { Message = ChatMessage.Assistant("Hello, ran"), FinishReason = ChatFinishReason.Length },
                "The translation was cut off at the token limit or at the end of the model's context."
            },
            {
                new ChatResponse { Message = ChatMessage.Assistant(" \n"), FinishReason = ChatFinishReason.Stop },
                "The model gave an empty answer."
            },
            {
                new ChatResponse
                {
                    Message = new ChatMessage(
                        ChatRole.Assistant,
                        [new TextPart("Hello"), new ToolCallPart("call_1", "translate", "{}")]
                    ),
                    FinishReason = ChatFinishReason.ToolCalls,
                },
                "The model called a tool instead of translating."
            },
        };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task An_answer_without_a_whole_translation_is_an_error(ChatResponse response, string error)
    {
        using var client = new ScriptedChatClient().Answer(response);

        var result = await new ChatTranslator(client).TranslateAsync(Russian("Привет, рейнджер!"), Token);

        Assert.False(result.IsSuccessful);
        Assert.Equal((error, null), (result.Error, result.TargetText));
        Assert.Single(client.Requests);
    }

    [Fact]
    public async Task The_callers_cancellation_is_thrown()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var client = new ScriptedChatClient().Answer(
            async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                return new ChatResponse();
            }
        );

        var translating = new ChatTranslator(client).TranslateAsync(Russian("Привет"), source.Token);
        Assert.Single(client.Requests);
        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => translating);
    }

    public static TheoryData<ChatTranslatorOptions> WrongOptions =>
        new()
        {
            new ChatTranslatorOptions { Glossary = [new GlossaryTerm("", "ranger")] },
            new ChatTranslatorOptions { Glossary = [new GlossaryTerm("рейнджер", "ranger") { Stem = " " }] },
            new ChatTranslatorOptions { Chat = new ChatOptions { System = "Be brief." } },
            new ChatTranslatorOptions { Chat = new ChatOptions { OutputFormat = new ChatOutputFormat("line", []) } },
            new ChatTranslatorOptions
            {
                Chat = new ChatOptions
                {
                    Tools = [new ChatTool("find_term", "Finds a term.", new() { ["type"] = "object" }, (_, _) => null!)],
                },
            },
        };

    [Theory]
    [MemberData(nameof(WrongOptions))]
    public void Options_that_cannot_be_kept_are_refused(ChatTranslatorOptions options)
    {
        using var client = new ScriptedChatClient();

        var refusal = Assert.Throws<ArgumentException>(() => new ChatTranslator(client, options));

        Assert.Equal("options", refusal.ParamName);
    }

    [Theory]
    [InlineData("Дом\r\nСад\r\n", "House\nGarden", "House\r\nGarden\r\n")]
    [InlineData("Дом\nСад", "House\r\nGarden", "House\nGarden")]
    [InlineData("Дом\r\nСад\nЛес", "House\nGarden\nWood", "House\nGarden\nWood")]
    [InlineData("Дом", "House\nhome", "House\nhome")]
    public async Task Line_breaks_are_those_of_the_text(string text, string answer, string expected)
    {
        using ScriptedChatClient client = new ScriptedChatClient().Answer(answer);

        TranslationResult result = await new ChatTranslator(client).TranslateAsync(Russian(text), Token);

        Assert.Equal(expected, result.TargetText);
    }

    // A window that blocks on a translation from its own thread would otherwise wait for itself.
    [Fact]
    public async Task Nothing_is_posted_to_the_callers_context()
    {
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new WaitingChatClient(released.Task);
        InlinePostContext context;
        Task<TranslationResult> translating;
        using (InlinePostContext.Install(out context))
            translating = new ChatTranslator(client).TranslateAsync(Russian("Привет"), Token);

        Assert.False(translating.IsCompleted);
        released.SetResult();
        var result = await translating;

        Assert.Equal("Hello", result.TargetText);
        Assert.Equal(0, context.Posts);
        Assert.Equal(
            ["[*.cs]", "dotnet_diagnostic.CA2007.severity = error"],
            File.ReadAllLines(RepositoryFiles.Path("src/Darkraise/Translation/.editorconfig"))
        );
    }

    private static TranslationInput Russian(string text) => new(Languages.Russian, Languages.English, text);

    private static ChatTranslator Protecting(IChatClient client) =>
        new(client, new ChatTranslatorOptions { ProtectedText = GameTokens });

    private static GlossaryTerm[] Glossary() =>
        [
            new("космический рейнджер", "space ranger") { Stem = "рейнджер" },
            new("Малоки", "the Malocs"),
            new("Клисане", "Klissans"),
        ];

    private static IEnumerable<string> TextsOf(ChatRequest request) => request.Messages.Select(message => message.Text);

    private sealed class WaitingChatClient(Task released) : IChatClient
    {
        public string Provider => "waiting";

        public string Model => "waiting-model";

        public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default)
        {
            await released.ConfigureAwait(false);
            return new ChatResponse { Message = ChatMessage.Assistant("Hello"), FinishReason = ChatFinishReason.Stop };
        }

        public IAsyncEnumerable<ChatUpdate> StreamAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public void Dispose() { }
    }
}
