using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.Ollama.OllamaTest;

namespace Darkraise.Tests.Llm.Ollama;

public sealed class OllamaReadTests
{
    [Fact]
    public async Task A_whole_answer_is_read()
    {
        var response = await ReadWholeAsync(OllamaDocFixtures.F_OLL_1);

        Assert.True(response.IsSuccessful);
        Assert.Equal(("""{"age": 22, "available": false}""", "llama3.1"), (response.Text, response.Model));
        Assert.Equal((ChatFinishReason.Stop, "stop"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal(new TokenUsage { InputTokens = 34, OutputTokens = 12 }, response.Usage);
        Assert.Equal("ollama", response.Message.Native?.Format);
        Assert.Equal(2254970291, JsonText.Long(response.Raw!.Value, "total_duration"));
    }

    [Fact]
    public async Task The_part_of_the_prompt_from_the_cache_is_counted_in_the_input()
    {
        var response = await ReadWholeAsync(
            """{"message":{"content":"Hi"},"done":true,"prompt_eval_count":30,"prompt_eval_cached_count":26,"eval_count":2}"""
        );

        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 30,
                CacheReadTokens = 26,
                OutputTokens = 2,
            },
            response.Usage
        );
    }

    [Theory]
    [InlineData("\"stop\"", false, ChatFinishReason.Stop)]
    [InlineData("null", false, ChatFinishReason.Stop)]
    [InlineData("\"length\"", false, ChatFinishReason.Length)]
    [InlineData("\"load\"", false, ChatFinishReason.Other)]
    [InlineData("\"stop\"", true, ChatFinishReason.ToolCalls)]
    [InlineData("\"new_reason\"", true, ChatFinishReason.ToolCalls)]
    [InlineData("\"length\"", true, ChatFinishReason.Length)]
    public async Task Each_reason_to_stop_has_its_meaning(string reason, bool hasCall, ChatFinishReason expected)
    {
        var calls = hasCall ? """[{"function":{"name":"look"}}]""" : "null";

        var response = await ReadWholeAsync(
            $$"""{"message":{"content":"Hi","tool_calls":{{calls}}},"done":true,"done_reason":{{reason}}}"""
        );

        Assert.Equal((true, expected), (response.IsSuccessful, response.FinishReason));
        Assert.Equal(JsonNode.Parse(reason)?.GetValue<string>(), response.RawFinishReason);
        Assert.Null(response.Usage);
    }

    [Fact]
    public async Task Calls_without_an_id_get_one_by_their_place()
    {
        var response = await ReadWholeAsync(
            """{"message":{"content":"","tool_calls":[{"function":{"name":"a","arguments":{"x":"\u003cЖ\u003e"}}},{"id":"call_v1x","function":{"index":1,"name":"b","arguments":null}},{"id":"","function":{"name":"c"}}]},"done":true}"""
        );

        Assert.Equal(
            [
                new ToolCallPart("call_1", "a", """{"x":"<Ж>"}"""),
                new ToolCallPart("call_v1x", "b", "{}"),
                new ToolCallPart("call_3", "c", "{}"),
            ],
            response.ToolCalls
        );
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"message":"Hello","done":true}""")]
    [InlineData("""{"message":{"tool_calls":[7]},"done":true}""")]
    [InlineData("""{"message":{"tool_calls":[{"function":{"name":7}}]},"done":true}""")]
    [InlineData("""{"message":{"tool_calls":[{"function":{"name":"a","arguments":"{}"}}]},"done":true}""")]
    [InlineData("""{"message":{"content":"\ud83d"},"done":true}""")]
    public async Task What_is_no_answer_is_an_invalid_response(string json)
    {
        Assert.Equal(LlmErrorKind.InvalidResponse, (await ReadWholeAsync(json)).Error?.Kind);
    }

    [Fact]
    public async Task Members_of_another_kind_are_as_good_as_missing()
    {
        var response = await ReadWholeAsync(
            """{"model":7,"message":{"content":[1],"thinking":{},"tool_calls":"no"},"done":true,"done_reason":3,"prompt_eval_count":1.5}"""
        );

        Assert.True(response.IsSuccessful);
        Assert.Empty(response.Message.Parts);
        Assert.Null(response.Usage);
    }

    [Theory]
    [InlineData("""{"message":{"content":"Hi"}}""")]
    [InlineData("""{"message":{"content":"Hi"},"done":false,"done_reason":"stop"}""")]
    [InlineData("""{"message":{"content":"Hi"},"done":"true"}""")]
    public async Task A_whole_answer_without_the_end_mark_is_no_success(string json)
    {
        var response = await ReadWholeAsync(json);

        Assert.Equal(
            (LlmErrorKind.Interrupted, ChatFinishReason.None, "Hi"),
            (response.Error?.Kind, response.FinishReason, response.Text)
        );
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task A_text_arrives_in_pieces(int pieceBytes)
    {
        var updates = await StreamAsync(OllamaDocFixtures.F_OLL_S1, pieceBytes);

        Assert.Equal(["The", null], updates.Select(update => update.Text));
        var response = updates[^1].Response!;
        Assert.Equal(("The", ChatFinishReason.Stop, "llama3.2"), (response.Text, response.FinishReason, response.Model));
        Assert.Equal(new TokenUsage { InputTokens = 26, OutputTokens = 282 }, response.Usage);
        AssertJson(
            """{"model":"llama3.2","created_at":"2023-08-04T19:22:45.499127Z","message":{"role":"assistant","content":"The"},"done":true,"total_duration":4883583458,"load_duration":1334875,"prompt_eval_count":26,"prompt_eval_duration":342546000,"eval_count":282,"eval_duration":4535599000}""",
            JsonBody.ToNode(response.Raw!.Value)
        );
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task A_call_arrives_whole(int pieceBytes)
    {
        var updates = await StreamAsync(OllamaDocFixtures.F_OLL_S2, pieceBytes);

        var call = new ToolCallPart("call_1", "get_weather", """{"city":"Tokyo"}""");
        Assert.Equal([call, null], updates.Select(update => update.ToolCall));
        var response = updates[^1].Response!;
        Assert.Equal([call], response.Message!.Parts);
        Assert.Equal((ChatFinishReason.ToolCalls, "stop"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal(new TokenUsage { InputTokens = 169, OutputTokens = 15 }, response.Usage);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Reasoning_arrives_apart(int pieceBytes)
    {
        var updates = await StreamAsync(OllamaConstructedFixtures.F_OLL_S3, pieceBytes);

        Assert.Equal(["Okay, ", "three.", null, null], updates.Select(update => update.Reasoning));
        Assert.Equal([null, null, "There are 3.", null], updates.Select(update => update.Text));
        var response = updates[^1].Response!;
        Assert.Equal([new ReasoningPart("Okay, three."), new TextPart("There are 3.")], response.Message!.Parts);
        AssertJson(
            """{"role":"assistant","content":"There are 3.","thinking":"Okay, three."}""",
            JsonBody.ToNode(response.Message.Native!.Json)
        );
    }

    [Theory]
    [InlineData(OllamaDocFixtures.F_OLL_S1)]
    [InlineData(OllamaDocFixtures.F_OLL_S2)]
    [InlineData(OllamaConstructedFixtures.F_OLL_S3)]
    public async Task The_rebuilt_object_is_read_as_the_stream_was(string stream)
    {
        var streamed = (await StreamAsync(stream))[^1].Response!;
        using var client = Client(new ScriptedProvider().Answer(200, streamed.Raw!.Value.GetRawText()));
        var updates = await ReadAsync(client.StreamAsync(Request(null)));

        var whole = updates[^1].Response!;
        Assert.Equal(streamed.Text, string.Concat(updates.Select(update => update.Text)));
        Assert.Equal(streamed.Message!.Parts, whole.Message!.Parts);
        Assert.Equal((streamed.FinishReason, streamed.Usage, streamed.Model), (whole.FinishReason, whole.Usage, whole.Model));
        Assert.True(JsonElement.DeepEquals(streamed.Message.Native!.Json, whole.Message.Native!.Json));
    }

    [Theory]
    [InlineData(OllamaDocFixtures.F_OLL_S1)]
    [InlineData(OllamaDocFixtures.F_OLL_S2)]
    [InlineData(OllamaConstructedFixtures.F_OLL_S3)]
    public async Task A_stream_that_is_cut_before_its_end_mark_is_interrupted(string stream)
    {
        var lines = stream.ReplaceLineEndings("\n").Split('\n');
        for (var count = 0; count < lines.Length; count++)
        {
            var updates = await StreamAsync(string.Concat(lines.Take(count).Select(line => line + "\n")) + lines[count][..^1]);

            var response = updates[^1].Response!;
            Assert.Equal(LlmErrorKind.Interrupted, response.Error?.Kind);
            Assert.Equal(string.Concat(updates.Select(update => update.Text)), response.Text);
            Assert.Equal(updates.Select(update => update.ToolCall).OfType<ToolCallPart>(), response.ToolCalls);
        }
    }

    // Everything on the last line, calls on several lines, one more line after the end.
    [Fact]
    public async Task Every_line_adds_to_the_message()
    {
        var updates = await StreamAsync(
            """
            {"model":"m","message":{"role":"assistant","content":"a","tool_calls":[{"function":{"name":"a","arguments":{}}}]},"logprobs":[{"token":"a"}],"done":false}
            {"note":{"kept":true},"message":null,"done":false}
            {"model":"m","message":{"role":"assistant","content":"b","thinking":"t","images":null,"mood":"good","tool_calls":[{"id":"x","function":{"name":"b","arguments":{"n":1}}}]},"logprobs":[{"token":"b"}],"done":true,"done_reason":"stop"}
            {"error":"too late"}
            """
        );

        var response = updates[^1].Response!;
        Assert.True(response.IsSuccessful, response.Error?.Message);
        AssertJson(
            """{"model":"m","note":{"kept":true},"message":{"role":"assistant","content":"ab","thinking":"t","mood":"good","tool_calls":[{"function":{"name":"a","arguments":{}}},{"id":"x","function":{"name":"b","arguments":{"n":1}}}]},"logprobs":[{"token":"a"},{"token":"b"}],"done":true,"done_reason":"stop"}""",
            JsonBody.ToNode(response.Raw!.Value)
        );
        Assert.Equal(
            [new ToolCallPart("call_1", "a", "{}"), new ToolCallPart("x", "b", """{"n":1}""")],
            updates.Select(update => update.ToolCall).OfType<ToolCallPart>()
        );
        Assert.Equal(updates.Select(update => update.ToolCall).OfType<ToolCallPart>(), response.ToolCalls);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("no JSON")]
    [InlineData("""{"message":{"tool_calls":[{"function":{}}]},"done":true}""")]
    [InlineData("""{"done":true}""")]
    [InlineData("""{"done":false,"done":true}""")]
    public async Task Lines_that_do_not_follow_the_protocol_are_an_invalid_response(string line)
    {
        Assert.Equal(LlmErrorKind.InvalidResponse, (await StreamAsync(line + "\n"))[^1].Response!.Error?.Kind);
    }

    [Fact]
    public async Task An_error_line_ends_the_stream_and_keeps_what_had_arrived()
    {
        var error = OllamaDocFixtures.F_OLL_S4.ReplaceLineEndings("\n").Split('\n')[1];
        var first = OllamaDocFixtures.F_OLL_S1.ReplaceLineEndings("\n").Split('\n')[0];

        var response = (await StreamAsync($"{first}\n{error}\n{first}\n"))[^1].Response!;

        Assert.Equal(
            (LlmErrorKind.ServerError, "an error was encountered while running the model", "The"),
            (response.Error!.Kind, response.Error.Message, response.Text)
        );
    }

    [Theory]
    [InlineData(500, OllamaDocFixtures.F_OLL_E1, LlmErrorKind.ServerError, "the model failed to generate a response")]
    [InlineData(404, """{"error":"model 'x' not found"}""", LlmErrorKind.NotFound, "model 'x' not found")]
    [InlineData(
        400,
        """{"error":"\"llama3.2\" does not support thinking"}""",
        LlmErrorKind.InvalidRequest,
        "\"llama3.2\" does not support thinking"
    )]
    [InlineData(
        400,
        """{"error":"the prompt is longer than the context length currently available to the model; shorten the prompt"}""",
        LlmErrorKind.ContextTooLong,
        "the prompt is longer than the context length currently available to the model; shorten the prompt"
    )]
    public async Task An_error_answer_is_read(int status, string body, LlmErrorKind kind, string message)
    {
        using var client = Client(new ScriptedProvider().Answer(status, body), options => options.Retry.MaxRetries = 0);

        var error = (await client.CompleteAsync(Request(null))).Error!;

        Assert.Equal((kind, status, message), (error.Kind, error.StatusCode, error.Message));
    }

    private static async Task<ChatResponse> ReadWholeAsync(string json)
    {
        using var client = Client(new ScriptedProvider().Answer(200, json));
        return await client.CompleteAsync(Request(null));
    }

    private static async Task<List<ChatUpdate>> StreamAsync(string lines, int pieceBytes = int.MaxValue)
    {
        using var client = Client(new ScriptedProvider().Lines(lines, pieceBytes));
        return await ReadAsync(client.StreamAsync(Request(null)));
    }
}
