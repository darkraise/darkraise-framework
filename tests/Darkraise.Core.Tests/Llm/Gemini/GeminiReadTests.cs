using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.Gemini;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.Gemini.GeminiComposedFixtures;

namespace Darkraise.Tests.Llm.Gemini;

public sealed class GeminiReadTests
{
    [Fact]
    public async Task A_whole_answer_is_read_also_when_a_stream_was_asked_for()
    {
        var (updates, response) = await ReadAsync(GeminiDocFixtures.G03);

        Assert.True(response.IsSuccessful);
        Assert.StartsWith("Hello! I'm functioning perfectly", response.Text);
        Assert.Equal(response.Text, Assert.Single(updates).Text);
        Assert.Equal((ChatFinishReason.Stop, "completed"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal("gemini-4-hydrogen", response.Model);
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 7,
                OutputTokens = 42,
                ReasoningTokens = 22,
            },
            response.Usage
        );
        Assert.Equal("gemini", response.Message.Native?.Format);
    }

    [Fact]
    public async Task A_call_is_read_from_its_step()
    {
        var (updates, response) = await ReadAsync(GeminiDocFixtures.G08);

        Assert.Equal((ChatFinishReason.ToolCalls, "requires_action"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal(
            new ToolCallPart("gth23981", "get_weather", """{"location":"Boston, MA"}"""),
            Assert.Single(response.ToolCalls)
        );
        Assert.Equal(Assert.Single(response.ToolCalls), Assert.Single(updates).ToolCall);
        Assert.Null(response.Usage);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task The_documented_stream_gives_the_text_and_the_whole_interaction(int pieceBytes)
    {
        var (updates, response) = await StreamAsync(GeminiDocFixtures.G10, pieceBytes);

        Assert.Equal(["1, 2, 3, 4, 5, 6, ", "7, 8, 9, 10, 11, 12, 13,"], updates.Select(update => update.Text));
        Assert.True(response.IsSuccessful);
        Assert.Equal(ChatFinishReason.Stop, response.FinishReason);
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 11,
                OutputTokens = 335,
                ReasoningTokens = 245,
            },
            response.Usage
        );
        Assert.Equal(
            """[{"type":"thought","signature":"..."},{"type":"model_output","content":[{"type":"text","text":"1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13,"}]}]""",
            response.Message.Native!.Json.GetRawText()
        );
        Assert.Equal("completed", response.Raw!.Value.GetProperty("status").GetString());
        Assert.Equal("standard", response.Raw.Value.GetProperty("service_tier").GetString());
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task The_documented_steps_of_the_providers_own_tool_go_back_and_are_no_calls(int pieceBytes)
    {
        var (updates, response) = await StreamAsync(GeminiDocFixtures.G11, pieceBytes);

        var call = new ToolCallPart("ktr5aysg", "get_weather", """{"location":"Mount Elbrus, Russia"}""");
        Assert.Equal(call, Assert.Single(updates).ToolCall);
        Assert.Equal([call], response.Message!.Parts);
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
        Assert.True(
            JsonElement.DeepEquals(
                JsonText.Parse(
                    """[{"id":"mkutnkgn","signature":"...","type":"google_search_call","arguments":{"queries":["largest mountain in Europe"]}},{"call_id":"mkutnkgn","signature":"...","type":"google_search_result","is_error":false},{"type":"thought","signature":"..."},{"id":"ktr5aysg","type":"function_call","name":"get_weather","arguments":{"location":"Mount Elbrus, Russia"}}]"""
                ),
                response.Message.Native!.Json
            )
        );
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Steps_that_arrive_interleaved_are_put_in_their_order(int pieceBytes)
    {
        var (updates, response) = await StreamAsync(Turn, pieceBytes);
        var (_, whole) = await ReadAsync(TurnResponse);

        Assert.Equal(
            ["r:Two places.", "r:Two calls.", "t:Смо", "t:трю", "t: погоду.", "t: Сейчас.", "c:call_1", "c:call_2"],
            updates.Select(update =>
                update.Reasoning is { } thought ? $"r:{thought}"
                : update.Text is { } text ? $"t:{text}"
                : $"c:{update.ToolCall!.Id}"
            )
        );
        Assert.Equal(whole.Message!.Parts, response.Message!.Parts);
        Assert.Equal("""{"location":"Москва"}""", response.ToolCalls[0].Arguments);
        Assert.Equal(response.ToolCalls, updates.Select(update => update.ToolCall).OfType<ToolCallPart>());
        Assert.True(JsonElement.DeepEquals(whole.Raw!.Value, response.Raw!.Value), response.Raw.Value.GetRawText());
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 120,
                CacheReadTokens = 100,
                OutputTokens = 60,
                ReasoningTokens = 40,
            },
            response.Usage
        );
    }

    [Fact]
    public async Task The_documented_error_ends_the_stream()
    {
        var error = GeminiDocFixtures.G12.Split('\n')[^1];

        var (updates, response) = await StreamAsync(
            GeminiSse.Of(Start(0, """{"type":"model_output"}"""), Delta(0, """{"type":"text","text":"Once"}"""), error, "late")
        );

        Assert.Equal("Once", Assert.Single(updates).Text);
        Assert.Equal(
            (LlmErrorKind.ServerError, "gateway_timeout", "Deadline expired before operation could complete."),
            (response.Error!.Kind, response.Error.Code, response.Error.Message)
        );
        Assert.Equal("Once", response.Text);
        Assert.Null(response.Message!.Native);
    }

    [Fact]
    public async Task The_documented_piece_of_a_summary_and_the_running_usage_are_taken()
    {
        var events = GeminiDocFixtures.G12.Split('\n');

        var (updates, response) = await StreamAsync(
            GeminiSse.Of(
                Start(0, """{"type":"thought"}"""),
                events[0],
                Stop(0),
                Start(1, """{"type":"model_output"}"""),
                Stop(1),
                Start(2, """{"type":"model_output"}"""),
                events[1]
            )
        );

        Assert.Equal("I need to find the GCD...", Assert.Single(updates).Reasoning);
        Assert.Equal(LlmErrorKind.Interrupted, response.Error?.Kind);
        Assert.Equal((3577, 305), (response.Usage!.InputTokens, response.Usage.OutputTokens));
    }

    // A refusal comes as an error at this provider, before the stream or inside it.
    [Fact]
    public async Task A_refusal_says_so_wherever_it_comes()
    {
        const string blocked = """{"error":{"code":"prohibited_content","message":"The prompt was blocked."}}""";
        var (_, before) = await RunAsync(new ScriptedProvider().Answer(400, blocked));
        var (_, inside) = await StreamAsync($"event: error\ndata: {blocked}\n\n");
        var (_, whole) = await ReadAsync(
            """{"status":"failed","errors":[{"code":"safety","message":"m"}],"steps":[{"type":"model_output","content":[{"type":"text","text":"Half"}]}]}"""
        );

        Assert.All([before, inside, whole], response =>
            Assert.Equal((LlmErrorKind.Refused, ChatFinishReason.Refusal), (response.Error!.Kind, response.FinishReason))
        );
        Assert.Equal((400, "The prompt was blocked."), (before.Error!.StatusCode, before.Error.Message));
        Assert.Equal("Half", whole.Text);
    }

    [Theory]
    [InlineData("completed", ChatFinishReason.Stop)]
    [InlineData("incomplete", ChatFinishReason.Length)]
    [InlineData("requires_continuation", ChatFinishReason.Length)]
    [InlineData("a_new_one", ChatFinishReason.Other)]
    public async Task Each_status_of_an_answer_has_its_reason(string status, ChatFinishReason finish)
    {
        var (_, response) = await StreamAsync(
            GeminiSse.Of(Start(0, """{"type":"model_output"}"""), Delta(0, """{"text":"Hi"}"""), Ended(status))
        );

        Assert.True(response.IsSuccessful);
        Assert.Equal((finish, status, "Hi"), (response.FinishReason, response.RawFinishReason, response.Text));
    }

    [Theory]
    [InlineData("""{"object":"list"}""", LlmErrorKind.InvalidResponse)]
    [InlineData("[]", LlmErrorKind.InvalidResponse)]
    [InlineData("""{"status":"completed","steps":{}}""", LlmErrorKind.InvalidResponse)]
    [InlineData("""{"status":"in_progress"}""", LlmErrorKind.Interrupted)]
    [InlineData("""{"status":"queued"}""", LlmErrorKind.Interrupted)]
    [InlineData("""{"status":"cancelled","steps":[]}""", LlmErrorKind.Interrupted)]
    [InlineData("""{"status":"failed"}""", LlmErrorKind.ServerError)]
    [InlineData("""{"status":"failed","errors":["bad"]}""", LlmErrorKind.ServerError)]
    [InlineData("""{"status":"failed","errors":[{"code":"rate_limit_exceeded","message":"m"}]}""", LlmErrorKind.RateLimited)]
    [InlineData("""{"status":"failed","errors":[{"code":"malformed_function_call"}]}""", LlmErrorKind.InvalidOutput)]
    [InlineData(
        """{"status":"requires_action","steps":[{"type":"function_call","name":"n","arguments":{}}]}""",
        LlmErrorKind.InvalidResponse
    )]
    public async Task An_object_that_is_no_answer_gives_an_error(string body, LlmErrorKind kind)
    {
        var (updates, response) = await ReadAsync(body);

        Assert.Empty(updates);
        Assert.Equal((kind, ChatFinishReason.None), (response.Error!.Kind, response.FinishReason));
    }

    [Theory]
    [InlineData("""{"status":"incomplete"}""")]
    [InlineData(
        """{"status":"completed","steps":[null,7,{"type":7},{"type":"model_output","content":[null,{"type":"audio"},{"type":"text"}]},{"type":"thought","summary":{}}],"usage":{"total_input_tokens":"many"}}"""
    )]
    public async Task Unknown_or_missing_content_is_no_error_and_adds_no_part(string body)
    {
        var (_, response) = await ReadAsync(body);

        Assert.True(response.IsSuccessful);
        Assert.Empty(response.Message.Parts);
    }

    [Theory]
    [InlineData("")]
    [InlineData("data: [DONE]\n\n")]
    public async Task A_stream_that_stops_before_its_end_is_interrupted_and_keeps_what_arrived(string end)
    {
        var events = Turn.Split("\n\n");

        var (_, response) = await StreamAsync(string.Join("\n\n", events[..^2]) + "\n\n" + end);
        var (_, half) = await StreamAsync(string.Join("\n\n", events[..17]) + "\n\n" + end);
        var (_, first) = await StreamAsync(events[0] + "\n\n" + end);

        Assert.Equal(LlmErrorKind.Interrupted, response.Error?.Kind);
        Assert.Equal((ChatFinishReason.None, "in_progress"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal("Смотрю погоду. Сейчас.", response.Text);
        Assert.Equal((LlmErrorKind.Interrupted, "Смотрю"), (half.Error!.Kind, half.Text));
        Assert.Null(half.Message!.Native);
        Assert.Empty(half.ToolCalls);
        Assert.Equal((LlmErrorKind.Interrupted, null), (first.Error!.Kind, first.Message));
    }

    [Fact]
    public async Task A_call_that_is_not_whole_is_left_out_when_the_answer_was_cut_off_and_else_an_error()
    {
        string[] events =
        [
            Start(0, """{"type":"function_call","id":"a","name":"n","arguments":{}}"""),
            Delta(0, """{"type":"arguments_delta","arguments":"{\"x\":"}"""),
        ];

        var (_, cut) = await StreamAsync(GeminiSse.Of([.. events, Stop(0), Ended("incomplete")]));
        var (_, open) = await StreamAsync(GeminiSse.Of([.. events, Ended("incomplete")]));
        var (updates, broken) = await StreamAsync(GeminiSse.Of([.. events, Stop(0), Ended("requires_action")]));

        Assert.All([cut, open], response =>
        {
            Assert.Equal((true, ChatFinishReason.Length), (response.IsSuccessful, response.FinishReason));
            Assert.Empty(response.ToolCalls);
            Assert.Equal(0, response.Message!.Native!.Json.GetArrayLength());
        });
        Assert.Empty(updates);
        Assert.Equal(LlmErrorKind.InvalidOutput, broken.Error?.Kind);
    }

    [Fact]
    public async Task A_call_without_arguments_has_an_empty_object()
    {
        var (_, response) = await StreamAsync(
            GeminiSse.Of(Start(0, """{"type":"function_call","id":"a","name":"now"}"""), Stop(0), Ended("completed"))
        );

        Assert.Equal(new ToolCallPart("a", "now", "{}"), Assert.Single(response.ToolCalls));
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
    }

    [Fact]
    public async Task What_comes_after_the_end_is_not_looked_at()
    {
        var (_, response) = await StreamAsync(Saying("Hello") + GeminiSse.Of("no JSON"));

        Assert.True(response.IsSuccessful);
        Assert.Equal("Hello", response.Text);
    }

    [Theory]
    [InlineData("""{"event_type":"step.start","index":0}""")]
    [InlineData("""{"event_type":"step.start","step":{"type":"model_output"}}""")]
    [InlineData("""{"event_type":"step.start","index":-1,"step":{"type":"model_output"}}""")]
    [InlineData("""{"event_type":"step.delta","index":0,"delta":{"text":"x"}}""")]
    [InlineData("""{"event_type":"step.stop","index":0}""")]
    [InlineData("""{"event_type":"interaction.completed"}""")]
    [InlineData("""{"event_type":"step.stop","event_type":"interaction.completed"}""")]
    [InlineData(
        """
        {"event_type":"step.start","index":0,"step":{"type":"thought"}}
        {"event_type":"step.start","index":0,"step":{"type":"thought"}}
        """
    )]
    [InlineData(
        """
        {"event_type":"step.start","index":0,"step":{"type":"model_output"}}
        {"event_type":"step.stop","index":0}
        {"event_type":"step.delta","index":0,"delta":{"text":"x"}}
        """
    )]
    [InlineData(
        """
        {"event_type":"step.start","index":0,"step":{"type":"function_call","id":"a","name":"n"}}
        {"event_type":"step.delta","index":0,"delta":{"type":"arguments_delta","arguments":{"x":1}}}
        """
    )]
    [InlineData(
        """
        {"event_type":"step.start","index":0,"step":{"type":"function_call","id":"a"}}
        {"event_type":"step.stop","index":0}
        """
    )]
    public async Task An_event_that_does_not_fit_is_an_invalid_response(string events)
    {
        var (_, response) = await StreamAsync(GeminiSse.Of(events));

        Assert.Equal(LlmErrorKind.InvalidResponse, response.Error?.Kind);
    }

    [Fact]
    public async Task An_answer_of_very_many_steps_is_refused()
    {
        var events = Enumerable.Range(0, 10_001).Select(i => Start(i, """{"type":"model_output"}"""));

        var (_, response) = await StreamAsync(GeminiSse.Of([.. events, Ended("completed")]));

        Assert.Equal(LlmErrorKind.InvalidResponse, response.Error?.Kind);
    }

    [Fact]
    public async Task Very_large_indexes_cost_nothing()
    {
        var (updates, response) = await StreamAsync(
            GeminiSse.Of(
                Start(long.MaxValue, """{"type":"model_output"}"""),
                Delta(long.MaxValue, """{"text":"far"}"""),
                Ended("completed")
            )
        );

        Assert.Equal("far", Assert.Single(updates).Text);
        Assert.Equal("far", response.Text);
    }

    private static Task<(List<ChatUpdate> Updates, ChatResponse Response)> ReadAsync(string body) =>
        RunAsync(new ScriptedProvider().Answer(200, body));

    private static Task<(List<ChatUpdate> Updates, ChatResponse Response)> StreamAsync(
        string body,
        int pieceBytes = int.MaxValue
    ) => RunAsync(new ScriptedProvider().Stream(body, pieceBytes));

    // The updates before the last one, and the response of the last.
    private static async Task<(List<ChatUpdate> Updates, ChatResponse Response)> RunAsync(ScriptedProvider provider)
    {
        using var client = new GeminiClient(
            new GeminiOptions
            {
                ApiKey = "AIza-test",
                Model = "gemini-helium",
                Retry = { MaxRetries = 0 },
            },
            provider.Clock,
            provider
        );
        var updates = new List<ChatUpdate>();
        await foreach (var update in client.StreamAsync(new ChatRequest { Messages = [ChatMessage.User("Hello")] }))
            updates.Add(update);

        var response = updates[^1].Response!;
        updates.RemoveAt(updates.Count - 1);
        Assert.All(updates, update => Assert.Null(update.Response));
        if (response.IsSuccessful)
            Assert.Equal(response.Text, string.Concat(updates.Select(update => update.Text)));
        return (updates, response);
    }
}
