using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.OpenAi;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.OpenAi.OpenAiComposedFixtures;

namespace Darkraise.Tests.Llm.OpenAi;

public sealed class OpenAiReadTests
{
    [Fact]
    public async Task A_whole_answer_is_read_also_when_a_stream_was_asked_for()
    {
        var (updates, response) = await ReadAsync(OpenAiDocFixtures.F_RESP_1);

        Assert.True(response.IsSuccessful);
        Assert.StartsWith("In a peaceful grove", response.Text);
        Assert.Equal(response.Text, Assert.Single(updates).Text);
        Assert.Equal((ChatFinishReason.Stop, "completed"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal("gpt-6.2-sol", response.Model);
        Assert.Equal(new TokenUsage { InputTokens = 36, OutputTokens = 87 }, response.Usage);
        Assert.Equal("openai", response.Message.Native?.Format);
    }

    [Fact]
    public async Task A_call_is_linked_by_its_call_id()
    {
        var (_, response) = await ReadAsync(OpenAiDocFixtures.F_RESP_4);

        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
        Assert.Equal(
            new ToolCallPart(
                "call_unLAR8MvFNptuiZK6K6HCy5k",
                "get_current_weather",
                """{"location":"Boston, MA","unit":"celsius"}"""
            ),
            Assert.Single(response.ToolCalls)
        );
    }

    [Fact]
    public async Task A_refusal_is_a_failure_that_says_what_the_model_said()
    {
        var (updates, response) = await ReadAsync(OpenAiDocFixtures.F_RESP_6);

        Assert.Empty(updates);
        Assert.Equal(ChatFinishReason.Refusal, response.FinishReason);
        Assert.Equal(
            (LlmErrorKind.Refused, "I'm sorry, I cannot assist with that request."),
            (response.Error!.Kind, response.Error.Message)
        );
        Assert.Equal("", response.Text);
        Assert.Equal(JsonValueKind.Array, response.Message?.Native?.Json.ValueKind);
        Assert.Equal(81, response.Usage?.InputTokens);
    }

    [Fact]
    public async Task The_summary_of_the_reasoning_is_a_part_of_its_own()
    {
        var (_, response) = await ReadAsync(Response("completed", F_RESP_3, Message("Paris.")));

        Assert.Equal(
            [new ReasoningPart("**Answering a simple question**\n\nThe capital of France is Paris."), new TextPart("Paris.")],
            response.Message!.Parts
        );
        Assert.Equal("Paris.", response.Text);
    }

    // The deltas of the documented stream do not make the whole text, so its rest comes with the event that ends it.
    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task The_documented_stream_gives_the_text_and_the_whole_response(int pieceBytes)
    {
        var (updates, response) = await StreamAsync(OpenAiDocFixtures.F_RESP_S1 + "\n\n", pieceBytes);

        Assert.Equal(["Hi", " there! How can I assist you today?"], updates.Select(update => update.Text));
        Assert.True(response.IsSuccessful);
        Assert.Equal("Hi there! How can I assist you today?", response.Text);
        Assert.Equal(new TokenUsage { InputTokens = 37, OutputTokens = 11 }, response.Usage);
        var last = OpenAiDocFixtures.F_RESP_S1.Split("data: ")[^1];
        Assert.True(JsonElement.DeepEquals(JsonText.Parse(last).GetProperty("response"), response.Raw!.Value));
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Items_that_arrive_interleaved_are_put_in_their_order(int pieceBytes)
    {
        var (updates, response) = await StreamAsync(Turn, pieceBytes);
        var (_, whole) = await ReadAsync(TurnResponse);

        Assert.Equal(
            ["r:**Wea", "r:ther**", "t:Смотрю", "t: погоду.", "c:call_a", "c:call_b"],
            updates.Select(update =>
                update.Reasoning is { } thought ? $"r:{thought}"
                : update.Text is { } text ? $"t:{text}"
                : $"c:{update.ToolCall!.Id}"
            )
        );
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
        Assert.Equal(whole.Message!.Parts, response.Message!.Parts);
        Assert.Equal(["call_a", "call_b"], response.ToolCalls.Select(call => call.Id));
        Assert.True(JsonElement.DeepEquals(whole.Raw!.Value, response.Raw!.Value));
        Assert.True(JsonElement.DeepEquals(whole.Message.Native!.Json, response.Message.Native!.Json));
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 120,
                CacheReadTokens = 100,
                CacheWriteTokens = 7,
                OutputTokens = 60,
                ReasoningTokens = 40,
            },
            response.Usage
        );
    }

    [Fact]
    public async Task Text_waits_for_the_text_before_it()
    {
        var (updates, response) = await StreamAsync(
            OpenAiSse.Of(
                TextDelta(1, "three"),
                TextDelta(0, "two ", part: 1),
                TextDelta(0, "one "),
                """{"type":"response.output_text.done","output_index":0,"content_index":0,"text":"one "}""",
                Closed(1, Message("three")),
                Closed(0, Message("one ", "two ")),
                Ended("completed")
            )
        );

        Assert.Equal(["one ", "two ", "three"], updates.Select(update => update.Text));
        Assert.Equal("one two three", response.Text);
    }

    [Fact]
    public async Task The_documented_events_of_a_call_give_it_once()
    {
        var call = new ToolCallPart("call_1234xyz", "get_weather", """{"location":"Paris, France"}""");

        var (updates, response) = await StreamAsync(OpenAiSse.Of(OpenAiDocFixtures.F_RESP_S2, Ended("completed")));

        Assert.Equal(call, Assert.Single(updates).ToolCall);
        Assert.Equal(call, Assert.Single(response.ToolCalls));
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
    }

    [Fact]
    public async Task Every_documented_event_is_taken_and_the_error_ends_the_stream()
    {
        var (updates, response) = await StreamAsync(OpenAiSse.Of(OpenAiDocFixtures.F_RESP_S3, TextDelta(0, "late")));

        Assert.Equal(["**Responding to a greeting**", "The"], updates.Select(update => update.Reasoning));
        Assert.Equal(
            (LlmErrorKind.ServerError, "ERR_SOMETHING", "Something went wrong"),
            (response.Error!.Kind, response.Error.Code, response.Error.Message)
        );
    }

    [Fact]
    public async Task The_documented_ends_that_are_no_success()
    {
        var ends = OpenAiDocFixtures.F_RESP_S4.Split('\n');

        var (_, failed) = await StreamAsync(OpenAiSse.Of(ends[0]));
        var (_, cut) = await StreamAsync(OpenAiSse.Of(ends[1]));

        Assert.Equal((LlmErrorKind.ServerError, "server_error"), (failed.Error!.Kind, failed.Error.Code));
        Assert.Equal("The model failed to generate a response.", failed.Error.Message);
        Assert.Null(failed.Message);
        Assert.True(cut.IsSuccessful);
        Assert.Equal((ChatFinishReason.Length, "max_output_tokens"), (cut.FinishReason, cut.RawFinishReason));
        Assert.Null(cut.Usage);
    }

    [Fact]
    public async Task The_last_event_alone_is_enough()
    {
        var (updates, response) = await StreamAsync(OpenAiSse.Of(Ended("completed", Message("Hello"))));

        Assert.Equal("Hello", Assert.Single(updates).Text);
        Assert.Equal("Hello", response.Text);
    }

    [Fact]
    public async Task Text_whose_item_never_ended_is_kept_when_the_answer_was_cut_off()
    {
        var (updates, response) = await StreamAsync(
            OpenAiSse.Of(
                Opened(0, """{"type":"function_call","call_id":"c","name":"n","arguments":""}"""),
                TextDelta(1, "Hel"),
                Ended("incomplete")
            )
        );

        Assert.Equal("Hel", Assert.Single(updates).Text);
        Assert.Equal(("Hel", ChatFinishReason.Other), (response.Text, response.FinishReason));
        Assert.Empty(response.ToolCalls);
    }

    [Fact]
    public async Task What_comes_after_the_end_is_not_looked_at()
    {
        var (_, response) = await StreamAsync(
            OpenAiSse.Of(Ended("completed", Message("Hello")), TextDelta(0, " again"), "no JSON", "[DONE]")
        );

        Assert.True(response.IsSuccessful);
        Assert.Equal("Hello", response.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("data: [DONE]\n\n")]
    public async Task A_stream_that_stops_before_its_end_is_interrupted_and_keeps_what_arrived(string end)
    {
        var events = Turn.Split("\n\n");

        var (_, response) = await StreamAsync(string.Join("\n\n", events[..^2]) + "\n\n" + end);
        var (_, half) = await StreamAsync(string.Join("\n\n", events[..8]) + "\n\n" + end);
        var (_, first) = await StreamAsync(events[0] + "\n\n" + end);

        Assert.Equal(LlmErrorKind.Interrupted, response.Error?.Kind);
        Assert.Equal((ChatFinishReason.None, "in_progress"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal("Смотрю погоду.", response.Text);
        Assert.Equal((LlmErrorKind.Interrupted, "Смотрю"), (half.Error!.Kind, half.Text));
        Assert.Null(half.Message!.Native);
        Assert.Empty(half.ToolCalls);
        Assert.Equal((LlmErrorKind.Interrupted, null), (first.Error!.Kind, first.Message));
    }

    [Theory]
    [InlineData("content_filter", ChatFinishReason.Refusal, LlmErrorKind.Refused)]
    [InlineData("steered", ChatFinishReason.Other, null)]
    [InlineData("max_output_tokens", ChatFinishReason.Length, null)]
    public async Task An_incomplete_answer_says_why(string reason, ChatFinishReason finish, LlmErrorKind? error)
    {
        var (_, response) = await ReadAsync(
            $$"""{"status":"incomplete","incomplete_details":{"reason":"{{reason}}"},"output":[{{Message("Half")}}]}"""
        );

        Assert.Equal((finish, reason, error), (response.FinishReason, response.RawFinishReason, response.Error?.Kind));
        Assert.Equal("Half", response.Text);
    }

    [Theory]
    [InlineData("""{"object":"list"}""", LlmErrorKind.InvalidResponse)]
    [InlineData("[]", LlmErrorKind.InvalidResponse)]
    [InlineData("""{"status":"completed","output":{}}""", LlmErrorKind.InvalidResponse)]
    [InlineData("""{"status":"queued","output":[]}""", LlmErrorKind.Interrupted)]
    [InlineData("""{"status":"cancelled","output":[]}""", LlmErrorKind.Interrupted)]
    [InlineData("""{"status":"failed","output":[]}""", LlmErrorKind.ServerError)]
    [InlineData(
        """{"status":"failed","error":{"code":"rate_limit_exceeded","message":"m"},"output":[]}""",
        LlmErrorKind.RateLimited
    )]
    [InlineData("""{"status":"failed","error":{"code":"bio_policy","message":"m"},"output":[]}""", LlmErrorKind.Refused)]
    [InlineData(
        """{"status":"completed","output":[{"type":"function_call","id":"fc_1","name":"n","arguments":"{}"}]}""",
        LlmErrorKind.InvalidResponse
    )]
    [InlineData(
        """{"status":"completed","output":[{"type":"function_call","call_id":"c","name":"n","arguments":{}}]}""",
        LlmErrorKind.InvalidResponse
    )]
    public async Task An_object_that_is_no_answer_gives_an_error(string body, LlmErrorKind kind)
    {
        var (updates, response) = await ReadAsync(body);

        Assert.Empty(updates);
        Assert.Equal(kind, response.Error?.Kind);
    }

    [Theory]
    [InlineData(
        """{"status":"completed","output":[null,7,{"type":7},{"type":"message","content":[null,{"type":"output_text"}]}]}"""
    )]
    [InlineData(
        """{"status":"a_new_one","output":[{"type":"custom_tool_call","call_id":"c","input":"x"}],"usage":{"input_tokens":"many"}}"""
    )]
    public async Task Unknown_content_is_no_error_and_adds_no_part(string body)
    {
        var (_, response) = await ReadAsync(body);

        Assert.True(response.IsSuccessful);
        Assert.Empty(response.Message.Parts);
    }

    [Theory]
    [InlineData("""{"type":"response.output_text.delta","delta":"x"}""")]
    [InlineData("""{"type":"response.output_text.delta","output_index":-1,"delta":"x"}""")]
    [InlineData("""{"type":"response.output_text.delta","output_index":0,"content_index":-1,"delta":"x"}""")]
    [InlineData("""{"type":"response.output_item.done","output_index":0}""")]
    [InlineData("""{"type":"response.completed"}""")]
    [InlineData("""{"type":"response.completed","type":"response.failed"}""")]
    public async Task An_event_that_lacks_what_it_is_about_is_an_invalid_response(string data)
    {
        var (_, response) = await StreamAsync(OpenAiSse.Of(data));

        Assert.Equal(LlmErrorKind.InvalidResponse, response.Error?.Kind);
    }

    [Fact]
    public async Task Pieces_that_do_not_make_the_answer_are_an_invalid_response()
    {
        var (_, changed) = await StreamAsync(OpenAiSse.Of(TextDelta(0, "Yes"), Ended("completed", Message("No"))));
        var (_, lost) = await StreamAsync(
            OpenAiSse.Of(Opened(0, """{"type":"function_call","call_id":"c","name":"n","arguments":""}"""), Ended("completed"))
        );

        Assert.Equal(LlmErrorKind.InvalidResponse, changed.Error?.Kind);
        Assert.Equal(LlmErrorKind.InvalidResponse, lost.Error?.Kind);
    }

    [Theory]
    [InlineData("output_index")]
    [InlineData("content_index")]
    public async Task An_answer_of_very_many_parts_is_refused(string counted)
    {
        var events = Enumerable
            .Range(0, 10_001)
            .Select(i => $$"""{"type":"response.output_text.delta","{{counted}}":{{i}},"{{Other()}}":0,"delta":""}""");

        var (_, response) = await StreamAsync(OpenAiSse.Of([.. events, Ended("completed")]));

        Assert.Equal(LlmErrorKind.InvalidResponse, response.Error?.Kind);

        string Other() => counted == "output_index" ? "content_index" : "output_index";
    }

    [Fact]
    public async Task Very_large_indexes_cost_nothing()
    {
        var (updates, response) = await StreamAsync(
            OpenAiSse.Of(
                """{"type":"response.output_text.delta","output_index":9223372036854775807,"content_index":9223372036854775807,"delta":"far"}""",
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
        using var client = new OpenAiClient(
            new OpenAiOptions
            {
                ApiKey = "sk-test",
                Model = "gpt-6.2-sol",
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
