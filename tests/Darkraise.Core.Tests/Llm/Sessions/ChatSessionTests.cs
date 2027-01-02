using System.Text.Json.Nodes;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm.Sessions;

public sealed class ChatSessionTests
{
    // The calls of the function calling guides, one with the line breaks its model wrote.
    private static readonly ToolCallPart Boston = new("call_abc123", "get_current_weather", "{\n\"location\": \"Boston, MA\"\n}");
    private static readonly ToolCallPart Paris = new(
        "call_unLAR8",
        "get_current_weather",
        """{"location":"Paris","unit":"celsius"}"""
    );

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Send_RemembersTheConversation()
    {
        var native = new ProviderContent("scripted", JsonText.Parse("""[{"type":"thinking","signature":"EosnCkYICxIM"}]"""));
        var first = ChatMessage.Assistant("Hello Ann.") with { Native = native };
        using var client = new ScriptedChatClient()
            .Answer(
                new ChatResponse
                {
                    Message = first,
                    Usage = new() { InputTokens = 10, OutputTokens = 4 },
                }
            )
            .Answer("Ann.", new() { InputTokens = 20, OutputTokens = 2 });
        var history = ChatMessage.User("Answer briefly.");
        var session = new ChatSession(client, new ChatSessionOptions { History = [history, ChatMessage.Assistant("Yes.")] });

        await session.SendAsync("I am Ann.", Token);
        var answer = await session.SendAsync("Who am I?", Token);

        Assert.Equal("Ann.", answer.Text);
        Assert.Equal(
            ["Answer briefly.", "Yes.", "I am Ann.", "Hello Ann.", "Who am I?", "Ann."],
            session.Messages.Select(m => m.Text)
        );
        Assert.Same(native, client.Requests[1].Messages[3].Native);
        Assert.Equal(new TokenUsage { InputTokens = 30, OutputTokens = 6 }, session.Usage);
    }

    [Fact]
    public async Task Send_RunsTheCallsOneAfterAnotherAndSendsTheirResults()
    {
        List<string> log = [];
        var usage = new TokenUsage { InputTokens = 82, OutputTokens = 17 };
        using var client = new ScriptedChatClient()
            .Answer(
                new ChatResponse
                {
                    Message = new ChatMessage(ChatRole.Assistant, [Boston, Paris]),
                    FinishReason = ChatFinishReason.ToolCalls,
                    Usage = usage,
                }
            )
            .Answer("Warm in both.", usage);
        var session = Session(client, WeatherAsync);

        var answer = await session.SendAsync("How is the weather in Boston and Paris?", Token);

        Assert.Equal("Warm in both.", answer.Text);
        Assert.Equal(["+Boston, MA", "-Boston, MA", "+Paris", "-Paris"], log);
        Assert.Equal(
            [ChatRole.User, ChatRole.Assistant, ChatRole.Tool, ChatRole.Assistant],
            session.Messages.Select(message => message.Role)
        );
        var results = session.Messages[2].Parts.Cast<ToolResultPart>().ToList();
        Assert.Equal([Boston.Id, Paris.Id], results.Select(result => result.CallId));
        Assert.Equal(["Boston, MA: 22", "Paris: 22"], results.Select(TextOf));
        Assert.Equal(session.Messages.SkipLast(1), client.Requests[1].Messages);
        Assert.Equal(usage + usage, answer.Usage);
        Assert.Equal(usage + usage, session.Usage);
        Assert.Equal([false, false], client.WereStreamed);

        async Task<string> WeatherAsync(WeatherQuery query, CancellationToken cancellationToken)
        {
            log.Add($"+{query.Location}");
            await Task.Yield();
            log.Add($"-{query.Location}");
            return $"{query.Location}: 22";
        }
    }

    [Fact]
    public async Task Stream_ShowsTheCallsTheirResultsAndOneResponse()
    {
        using var client = new ScriptedChatClient().Call(Boston).Answer("22 degrees.");
        var session = Session(client, (_, _) => Task.FromResult("22"));

        var updates = await session.StreamAsync("How is the weather in Boston?", Token).ToListAsync(Token);

        Assert.Equal(Boston, updates[0].ToolCall);
        Assert.Equal(Boston.Id, updates[1].ToolResult!.CallId);
        Assert.Equal("22 degrees.", string.Concat(updates.Select(update => update.Text)));
        Assert.Equal("22 degrees.", Assert.Single(updates.Where(update => update.Response is not null)).Response!.Text);
        Assert.NotNull(updates[^1].Response);
        Assert.Equal(4, session.Messages.Count);
        Assert.Equal([true, true], client.WereStreamed);
    }

    public static TheoryData<ToolCallPart, string> WrongCalls =>
        new()
        {
            { new("call_1", "get_weather", "{}"), "There is no tool named 'get_weather'." },
            { Boston with { Arguments = """{"location":"Boston""" }, "The arguments are no JSON: " },
            { Boston with { Arguments = "" }, "The arguments do not fit the schema: $.location is missing" },
            { Boston with { Arguments = """{"location":"Atlantis"}""" }, "There is no such city." },
        };

    [Theory]
    [MemberData(nameof(WrongCalls))]
    public async Task Send_TellsTheModelWhatWentWrong(ToolCallPart call, string expected)
    {
        using var client = new ScriptedChatClient().Call(call).Answer("I cannot say.");
        var session = Session(client, (_, _) => throw new InvalidOperationException("There is no such city."));

        var answer = await session.SendAsync("How is the weather?", Token);

        Assert.True(answer.IsSuccessful);
        var result = Assert.IsType<ToolResultPart>(Assert.Single(client.Requests[1].Messages[^1].Parts));
        Assert.Equal(call.Id, result.CallId);
        Assert.True(result.Output.IsError);
        Assert.StartsWith(expected, TextOf(result));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Send_GivesUpOnAToolThatTakesTooLong(bool honoursItsToken)
    {
        var clock = new ManualClock();
        var stopped = new TaskCompletionSource();
        using var client = new ScriptedChatClient().Call(Boston).Answer("I cannot say.");
        var options = Options(
            async (_, cancellationToken) =>
            {
                cancellationToken.Register(stopped.SetResult);
                await Task.Delay(Timeout.InfiniteTimeSpan, honoursItsToken ? cancellationToken : CancellationToken.None);
                return "";
            }
        );
        var session = new ChatSession(client, options, clock);

        var sending = session.SendAsync("How is the weather in Boston?", Token);
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMinutes(1));
        await sending;

        await stopped.Task;
        var result = Assert.IsType<ToolResultPart>(Assert.Single(client.Requests[1].Messages[^1].Parts));
        Assert.True(result.Output.IsError);
        Assert.Equal("The tool did not finish within 00:01:00.", TextOf(result));
    }

    // A handler that never awaits holds the thread it runs on, which must not be the one that watches the time.
    [Fact]
    public async Task Send_GivesUpOnAToolThatBlocksItsThread()
    {
        var clock = new ManualClock();
        using var released = new ManualResetEventSlim();
        var ended = new TaskCompletionSource();
        using var client = new ScriptedChatClient().Call(Boston).Answer("I cannot say.");
        var options = Options(
            (_, _) =>
            {
                var isReleased = released.Wait(TimeSpan.FromSeconds(30), CancellationToken.None);
                ended.SetResult();
                return Task.FromResult($"{isReleased}");
            }
        );
        var session = new ChatSession(client, options, clock);

        var sending = session.SendAsync("How is the weather in Boston?", Token);
        await clock.AdvanceWhenArmedAsync(TimeSpan.FromMinutes(1));
        var answer = await sending;
        var hadEnded = ended.Task.IsCompleted;
        released.Set();
        await ended.Task;

        Assert.Equal(("I cannot say.", false), (answer.Text, hadEnded));
        var result = Assert.IsType<ToolResultPart>(Assert.Single(client.Requests[1].Messages[^1].Parts));
        Assert.Equal("The tool did not finish within 00:01:00.", TextOf(result));
    }

    [Fact]
    public Task Send_LooksAtTheLateExceptionOfAToolItGaveUpOn() =>
        LateFailure.IsObservedAsync(async late =>
        {
            var clock = new ManualClock();
            var failing = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var client = new ScriptedChatClient().Call(Boston).Answer("I cannot say.");
            var session = new ChatSession(client, Options((_, _) => failing.Task), clock);

            var sending = session.SendAsync("How is the weather in Boston?", Token);
            await clock.AdvanceWhenArmedAsync(TimeSpan.FromMinutes(1));
            await sending;
            failing.SetException(late);
        });

    [Fact]
    public async Task Send_StopsAtTheLimitOfRounds()
    {
        using var client = new ScriptedChatClient().Call(Boston).Call(Boston).Call(Boston);
        var options = Options((_, _) => Task.FromResult("22"));
        options.MaxToolRounds = 2;
        var session = new ChatSession(client, options);

        var answer = await session.SendAsync("How is the weather in Boston?", Token);

        Assert.Equal(LlmErrorKind.ToolLimit, answer.Error!.Kind);
        Assert.Equal(3, client.Requests.Count);
        Assert.Empty(session.Messages);
    }

    [Fact]
    public async Task Send_RunsNoneOfTheCallsThatPassTheLimit()
    {
        var runs = 0;
        using var client = new ScriptedChatClient().Call(Boston, Paris).Call(Boston, Paris);
        var options = Options((_, _) => Task.FromResult($"{++runs}"));
        options.MaxToolCalls = 3;
        var session = new ChatSession(client, options);

        var answer = await session.SendAsync("How is the weather?", Token);

        Assert.Equal(LlmErrorKind.ToolLimit, answer.Error!.Kind);
        Assert.Equal(2, runs);
    }

    [Theory]
    [InlineData(ChatFinishReason.Length, LlmErrorKind.Truncated)]
    [InlineData(ChatFinishReason.Other, LlmErrorKind.InvalidResponse)]
    public async Task Send_RunsNoToolOfAnAnswerThatDidNotEndWithItsCalls(ChatFinishReason reason, LlmErrorKind expected)
    {
        using var client = new ScriptedChatClient().Answer(
            new ChatResponse { Message = new ChatMessage(ChatRole.Assistant, [Boston]), FinishReason = reason }
        );
        var session = Session(client, (_, _) => throw new InvalidOperationException("The tool must not run."));

        var answer = await session.SendAsync("How is the weather in Boston?", Token);

        Assert.Equal(expected, answer.Error!.Kind);
        Assert.Equal(Boston, Assert.Single(answer.ToolCalls));
        Assert.Empty(session.Messages);
    }

    [Fact]
    public async Task Send_LeavesTheConversationAsItWasAfterAFailure()
    {
        var usage = new TokenUsage { InputTokens = 82, OutputTokens = 17 };
        using var client = new ScriptedChatClient()
            .Answer("Hello.")
            .Answer(
                new ChatResponse
                {
                    Message = new ChatMessage(ChatRole.Assistant, [Boston]),
                    FinishReason = ChatFinishReason.ToolCalls,
                    Usage = usage,
                }
            )
            .Fail(LlmErrorKind.Overloaded)
            .Answer("22 degrees.");
        var session = Session(client, (_, _) => Task.FromResult("22"));
        await session.SendAsync("Hello.", Token);

        var failed = await session.SendAsync("How is the weather in Boston?", Token);
        var remembered = session.Messages.Count;
        var answer = await session.SendAsync("How is the weather in Boston?", Token);

        Assert.Equal(LlmErrorKind.Overloaded, failed.Error!.Kind);
        Assert.Equal(usage, failed.Usage);
        Assert.Equal(usage, session.Usage);
        Assert.Equal(2, remembered);
        Assert.Equal("22 degrees.", answer.Text);
        Assert.Equal(3, client.Requests[3].Messages.Count);
    }

    [Fact]
    public async Task Send_PassesTheCancellationOnAndCanBeCalledAgain()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using var client = new ScriptedChatClient().Call(Boston).Answer("Hello.");
        var session = Session(client, async (_, cancellationToken) =>
        {
            await source.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return "";
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            session.SendAsync("How is the weather in Boston?", source.Token)
        );
        var remembered = session.Messages.Count;
        var answer = await session.SendAsync("Hello.", Token);

        Assert.Equal(0, remembered);
        Assert.Equal("Hello.", answer.Text);
        Assert.Equal(2, client.Requests.Count);
    }

    [Fact]
    public async Task Stream_ThatIsLeftFreesTheSession()
    {
        using var client = new ScriptedChatClient().Answer("Once upon a time").Answer("Hello.");
        var session = new ChatSession(client);

        await foreach (var update in session.StreamAsync("Tell a story.", Token))
        {
            Assert.Equal("Once", update.Text);
            break;
        }
        var remembered = session.Messages.Count;
        await session.SendAsync("Hello.", Token);

        Assert.Equal(0, remembered);
        Assert.Equal(2, session.Messages.Count);
    }

    [Fact]
    public async Task Send_RefusesASecondTurnWhileOneRuns()
    {
        var answering = new TaskCompletionSource<ChatResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new ScriptedChatClient().Answer((_, _) => answering.Task);
        var session = new ChatSession(client);
        var running = session.SendAsync("Hello.", Token);

        await Assert.ThrowsAsync<InvalidOperationException>(() => session.SendAsync("Hello?", Token));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await session.StreamAsync("Hello?", Token).ToListAsync(Token)
        );
        answering.SetResult(new ChatResponse { Message = ChatMessage.Assistant("Hello.") });

        Assert.Equal("Hello.", (await running).Text);
    }

    [Fact]
    public async Task Options_AreThoseOfTheMomentTheSessionWasMade()
    {
        var tools = new List<ChatTool> { Weather((_, _) => Task.FromResult("22")) };
        var extra = new JsonObject { ["service_tier"] = "flex" };
        var options = new ChatSessionOptions
        {
            Chat = new ChatOptions { Tools = tools, ExtraBody = extra },
        };
        using var client = new ScriptedChatClient().Answer("Hello.");
        var session = new ChatSession(client, options);

        tools.Clear();
        extra.Clear();
        options.Chat = new ChatOptions { System = "Changed." };
        await session.SendAsync("Hello.", Token);

        var sent = Assert.Single(client.Requests).Options!;
        Assert.Null(sent.System);
        Assert.Single(sent.Tools);
        Assert.Equal("flex", sent.ExtraBody!["service_tier"]!.GetValue<string>());
    }

    [Fact]
    public async Task ForcedToolChoice_HoldsForTheFirstRoundOfATurnOnly()
    {
        using var client = new ScriptedChatClient().Call(Boston).Answer("22.").Call(Boston).Answer("22.");
        var options = Options((_, _) => Task.FromResult("22"));
        options.Chat = options.Chat with { ToolChoice = ChatToolChoice.ForTool("get_current_weather") };
        var session = new ChatSession(client, options);

        await session.SendAsync("How is the weather in Boston?", Token);
        await session.SendAsync("And now?", Token);

        Assert.Equal(
            ["get_current_weather", null, "get_current_weather", null],
            client.Requests.Select(request => request.Options!.ToolChoice?.ToolName)
        );
    }

    [Fact]
    public void Constructor_RefusesLimitsThatMakeNoSense()
    {
        using var client = new ScriptedChatClient();
        var tool = Weather((_, _) => Task.FromResult("22"));
        ChatSessionOptions[] wrong =
        [
            new() { MaxToolRounds = -1 },
            new() { MaxToolCalls = -1 },
            new() { ToolTimeout = TimeSpan.Zero },
            new() { ToolTimeout = TimeSpan.MaxValue },
            new() { Chat = new ChatOptions { Tools = [tool, tool] } },
        ];

        foreach (var options in wrong)
            Assert.ThrowsAny<ArgumentException>(() => new ChatSession(client, options));
        _ = new ChatSession(client, new ChatSessionOptions { ToolTimeout = Timeout.InfiniteTimeSpan });
    }

    private static ChatSession Session(IChatClient client, Func<WeatherQuery, CancellationToken, Task<string>> handler) =>
        new(client, Options(handler));

    private static ChatSessionOptions Options(Func<WeatherQuery, CancellationToken, Task<string>> handler) =>
        new() { Chat = new ChatOptions { Tools = [Weather(handler)] } };

    private static ChatTool Weather(Func<WeatherQuery, CancellationToken, Task<string>> handler) =>
        ChatTool.Create(
            "get_current_weather",
            "Get the current weather in a given location",
            SessionJson.Default.WeatherQuery,
            handler
        );

    private static string TextOf(ToolResultPart result) => Assert.IsType<TextPart>(Assert.Single(result.Output.Parts)).Text;
}
