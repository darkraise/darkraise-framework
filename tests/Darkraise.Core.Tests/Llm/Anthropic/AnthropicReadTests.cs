using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.Anthropic.AnthropicTest;

namespace Darkraise.Tests.Llm.Anthropic;

public sealed class AnthropicReadTests
{
    private const string Start =
        "data: {\"type\":\"message_start\",\"message\":{\"id\":\"msg_1\",\"type\":\"message\",\"role\":\"assistant\",\"content\":[],\"model\":\"m\",\"stop_reason\":null,\"usage\":{\"input_tokens\":5,\"output_tokens\":1}}}\n\n";
    private const string Stop = "data: {\"type\":\"message_stop\"}\n\n";

    [Fact]
    public async Task A_whole_answer_is_read()
    {
        var response = await ReadWholeAsync(AnthropicDocFixtures.A02);

        Assert.True(response.IsSuccessful);
        Assert.Equal(("Hello!", Model), (response.Text, response.Model));
        Assert.Equal((ChatFinishReason.Stop, "end_turn"), (response.FinishReason, response.RawFinishReason));
        Assert.Equal(new TokenUsage { InputTokens = 12, OutputTokens = 6 }, response.Usage);
        Assert.Equal("anthropic", response.Message.Native?.Format);
        Assert.Equal("msg_01XFDUDYJgAACzvnptvVoYEL", JsonText.String(response.Raw!.Value, "id"));
    }

    [Fact]
    public async Task The_input_includes_what_the_cache_gave_and_took()
    {
        var full = await ReadWholeAsync(AnthropicDocFixtures.A03);
        var usage = JsonNode.Parse(AnthropicDocFixtures.A19)!;
        usage["content"] = new JsonArray();
        var cached = await ReadWholeAsync(usage.ToJsonString());

        Assert.Equal("Hi! My name is Claude.", full.Text);
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 2095 + 2051 + 2051,
                CacheReadTokens = 2051,
                CacheWriteTokens = 2051,
                OutputTokens = 503,
            },
            full.Usage
        );
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 2048 + 1800 + 248,
                CacheReadTokens = 1800,
                CacheWriteTokens = 248,
                OutputTokens = 503,
            },
            cached.Usage
        );
    }

    [Fact]
    public async Task Blocks_become_parts_and_what_has_no_part_stays_in_the_content()
    {
        var cited = await ReadWholeAsync(AnthropicDocFixtures.A06);
        var called = await ReadWholeAsync(AnthropicDocFixtures.A12);
        var thought = await ReadWholeAsync(AnthropicDocFixtures.A16);
        var hidden = await ReadWholeAsync(
            "{\"content\":["
                + AnthropicComposedFixtures.A17
                + """,{"type":"hologram","text":"?"},{"type":"thinking","thinking":"Hm.","signature":"s"},{"type":"text","text":"C"}],"stop_reason":"new_reason","usage":{"output_tokens":9,"output_tokens_details":{"thinking_tokens":7}}}"""
        );

        Assert.Equal(["grass_color: ", "green"], cited.Message!.Parts.Cast<TextPart>().Select(part => part.Text));
        Assert.Equal(
            new ToolCallPart(
                "toolu_01A09q90qw90lq917835lq9",
                "get_weather",
                """{"location":"San Francisco, CA","unit":"celsius"}"""
            ),
            Assert.Single(called.ToolCalls)
        );
        Assert.Equal((ChatFinishReason.ToolCalls, "tool_use"), (called.FinishReason, called.RawFinishReason));
        Assert.Equal([new TextPart("C")], thought.Message!.Parts);
        Assert.Equal("thinking", JsonText.String(thought.Message.Native!.Json[0], "type"));
        Assert.Equal([new ReasoningPart("Hm."), new TextPart("C")], hidden.Message!.Parts);
        Assert.Equal(4, hidden.Message.Native!.Json.GetArrayLength());
        Assert.Equal((ChatFinishReason.Other, "new_reason"), (hidden.FinishReason, hidden.RawFinishReason));
        Assert.Equal((9L, 7L), (hidden.Usage!.OutputTokens, hidden.Usage.ReasoningTokens));
    }

    [Theory]
    [InlineData("end_turn", ChatFinishReason.Stop, null)]
    [InlineData("stop_sequence", ChatFinishReason.Stop, null)]
    [InlineData("max_tokens", ChatFinishReason.Length, null)]
    [InlineData("model_context_window_exceeded", ChatFinishReason.Length, null)]
    [InlineData("server_timeout", ChatFinishReason.Length, null)]
    [InlineData("pause_turn", ChatFinishReason.Other, null)]
    [InlineData("refusal", ChatFinishReason.Refusal, LlmErrorKind.Refused)]
    [InlineData("schema_enforcement_failed", ChatFinishReason.Other, LlmErrorKind.InvalidOutput)]
    public async Task Each_reason_to_stop_has_its_meaning(string reason, ChatFinishReason expected, LlmErrorKind? error)
    {
        var response = await ReadWholeAsync($$"""{"content":[{"type":"text","text":"Hi"}],"stop_reason":"{{reason}}"}""");

        Assert.Equal((expected, reason, error), (response.FinishReason, response.RawFinishReason, response.Error?.Kind));
        Assert.Equal("Hi", response.Text);
        Assert.Null(response.Usage);
    }

    [Fact]
    public async Task Whole_calls_are_reported_as_calls_also_when_the_turn_ended()
    {
        var response = await ReadWholeAsync(
            AnthropicDocFixtures.A12.Replace(
                "\"stop_reason\": \"tool_use\"",
                "\"stop_reason\": \"end_turn\"",
                StringComparison.Ordinal
            )
        );

        Assert.Equal((ChatFinishReason.ToolCalls, "end_turn"), (response.FinishReason, response.RawFinishReason));
    }

    [Fact]
    public async Task A_refusal_says_why()
    {
        var response = await ReadWholeAsync(AnthropicDocFixtures.A24);

        Assert.Equal(ChatFinishReason.Refusal, response.FinishReason);
        Assert.Equal(
            (LlmErrorKind.Refused, "cyber", "This request was declined because it could enable cyber harm."),
            (response.Error!.Kind, response.Error.Code, response.Error.Message)
        );
        Assert.Equal(412, response.Usage?.InputTokens);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"content":"Hello"}""")]
    [InlineData("""{"content":[{"type":"tool_use","name":"a","input":{}}]}""")]
    [InlineData("""{"content":[{"type":"tool_use","id":"a","name":7}]}""")]
    [InlineData("""{"content":[{"type":"text","text":"\ud83d"}]}""")]
    public async Task What_is_no_answer_is_an_invalid_response(string json)
    {
        Assert.Equal(LlmErrorKind.InvalidResponse, (await ReadWholeAsync(json)).Error?.Kind);
    }

    [Theory]
    [InlineData(
        """{"content":[7,null,{"type":5},{"type":"text"},{"type":"text","text":7}],"stop_reason":3,"usage":[1],"model":{}}"""
    )]
    [InlineData(
        """{"content":[],"stop_reason":"end_turn","usage":{"input_tokens":1.5,"output_tokens":"9","output_tokens_details":4}}"""
    )]
    public async Task Members_of_another_kind_are_as_good_as_missing(string json)
    {
        var response = await ReadWholeAsync(json);

        Assert.True(response.IsSuccessful);
        Assert.Empty(response.Message.Parts);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task A_text_arrives_in_pieces(int pieceBytes)
    {
        var updates = await StreamAsync(AnthropicDocFixtures.A20, pieceBytes);

        Assert.Equal(["Hello", "!", null], updates.Select(update => update.Text));
        var response = updates[^1].Response!;
        Assert.Equal(("Hello!", ChatFinishReason.Stop, Model), (response.Text, response.FinishReason, response.Model));
        Assert.Equal(new TokenUsage { InputTokens = 25, OutputTokens = 15 }, response.Usage);
        AssertJson(
            """{"id":"msg_1nZdL29xx5MUA1yADyHTEsnR8uuvGzszyY","type":"message","role":"assistant","content":[{"type":"text","text":"Hello!"}],"model":"claude-opus-5-6","stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":25,"output_tokens":15}}""",
            JsonBody.ToNode(response.Raw!.Value)
        );
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task A_call_arrives_when_its_input_is_whole(int pieceBytes)
    {
        var updates = await StreamAsync(AnthropicDocFixtures.A21, pieceBytes);

        var call = new ToolCallPart("toolu_01T1x1fJ34qAmk2tNTrN7Up6", "get_weather", """{"location":"San Francisco, CA"}""");
        Assert.Equal(["Okay", ",", null, null], updates.Select(update => update.Text));
        Assert.Equal(call, updates[2].ToolCall);
        var response = updates[^1].Response!;
        Assert.Equal([new TextPart("Okay,"), call], response.Message!.Parts);
        Assert.Equal(ChatFinishReason.ToolCalls, response.FinishReason);
        Assert.Equal(new TokenUsage { InputTokens = 472, OutputTokens = 89 }, response.Usage);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(7)]
    [InlineData(1)]
    public async Task Reasoning_arrives_apart_and_keeps_its_signature(int pieceBytes)
    {
        var updates = await StreamAsync(AnthropicDocFixtures.A22, pieceBytes);

        Assert.StartsWith("I need to plan", updates[0].Reasoning);
        Assert.StartsWith("# No-downtime move", updates[1].Text);
        var response = updates[^1].Response!;
        Assert.Null(response.Usage);
        Assert.Equal([new ReasoningPart(updates[0].Reasoning!), new TextPart(updates[1].Text!)], response.Message!.Parts);
        Assert.Equal(
            "EqQBCgIYAhIM1gbcDa9GJwZA2b3hGgxBdjrkzLoky3dl1pkiMOYds...",
            JsonText.String(response.Message.Native!.Json[0], "signature")
        );
    }

    [Theory]
    [InlineData(AnthropicDocFixtures.A20)]
    [InlineData(AnthropicDocFixtures.A21)]
    [InlineData(AnthropicDocFixtures.A22)]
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
    [InlineData(AnthropicDocFixtures.A20)]
    [InlineData(AnthropicDocFixtures.A21)]
    [InlineData(AnthropicDocFixtures.A22)]
    public async Task A_stream_that_is_cut_before_its_end_mark_is_interrupted(string stream)
    {
        var events = stream.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        for (var count = 0; count < events.Length; count++)
        {
            var updates = await StreamAsync(string.Concat(events.Take(count).Select(item => item + "\n\n")));

            var response = updates[^1].Response!;
            Assert.Equal(LlmErrorKind.Interrupted, response.Error?.Kind);
            Assert.Equal(string.Concat(updates.Select(update => update.Text)), response.Text);
            Assert.Equal(updates.Select(update => update.ToolCall).OfType<ToolCallPart>(), response.ToolCalls);
        }
    }

    [Fact]
    public async Task An_error_inside_a_stream_keeps_its_kind_and_what_had_arrived()
    {
        var half = AnthropicDocFixtures.A20[
            ..AnthropicDocFixtures.A20.IndexOf("event: content_block_stop", StringComparison.Ordinal)
        ];

        var response = (await StreamAsync(half + AnthropicDocFixtures.A23))[^1].Response!;

        Assert.Equal(
            (LlmErrorKind.Overloaded, "overloaded_error", "Overloaded", "Hello!"),
            (response.Error!.Kind, response.Error.Code, response.Error.Message, response.Text)
        );
    }

    [Theory]
    [InlineData(404, AnthropicDocFixtures.A25, LlmErrorKind.NotFound, "req_011CSHoEeqs5C35K2UUqR7Fy")]
    [InlineData(429, AnthropicDocFixtures.A26, LlmErrorKind.Billing, "req_018EeWyXxfu5pfWkrYcMdjWG")]
    public async Task An_error_answer_is_read_and_these_are_not_repeated(int status, string body, LlmErrorKind kind, string id)
    {
        using var client = Client(new ScriptedProvider().Answer(status, body));

        var response = await client.CompleteAsync(Request(null));

        Assert.Equal((kind, status, id), (response.Error!.Kind, response.Error.StatusCode, response.RequestId));
    }

    // Citations, a block that arrives whole, one of a server's tool, a call without input, and a number that is null in the end.
    [Fact]
    public async Task Every_block_is_rebuilt()
    {
        var stream =
            Start
            + Block(0, """{"type":"redacted_thinking","data":"EmwKAhgB"}""")
            + Block(
                1,
                """{"type":"server_tool_use","id":"srvtoolu_1","name":"web_search","input":{}}""",
                """{"type":"input_json_delta","partial_json":"{\"query\":\"ranger\"}"}"""
            )
            + Block(
                2,
                """{"type":"text","text":"","citations":null}""",
                """{"type":"citations_delta","citation":{"type":"char_location","cited_text":"The grass"}}""",
                """{"type":"text_delta","text":"green"}""",
                """{"type":"glow_delta","glow":1}"""
            )
            + "data: {\"type\":\"party\",\"index\":\"no\"}\n\n"
            + Block(3, """{"type":"tool_use","id":"toolu_1","name":"look","input":{}}""")
            + Delta("tool_use", """{"input_tokens":null,"output_tokens":9}""")
            + Stop
            + "data: no JSON\n\n";

        var response = (await StreamAsync(stream))[^1].Response!;

        AssertJson(
            """
            [
              {"type":"redacted_thinking","data":"EmwKAhgB"},
              {"type":"server_tool_use","id":"srvtoolu_1","name":"web_search","input":{"query":"ranger"}},
              {"type":"text","text":"green","citations":[{"type":"char_location","cited_text":"The grass"}]},
              {"type":"tool_use","id":"toolu_1","name":"look","input":{}}
            ]
            """,
            JsonBody.ToNode(response.Message!.Native!.Json)
        );
        Assert.Equal([new TextPart("green"), new ToolCallPart("toolu_1", "look", "{}")], response.Message.Parts);
        Assert.Equal(new TokenUsage { InputTokens = 5, OutputTokens = 9 }, response.Usage);
        Assert.True(response.IsSuccessful);
    }

    [Fact]
    public async Task A_call_that_the_token_limit_cut_off_is_left_out()
    {
        var stream =
            Start
            + Block(0, """{"type":"text","text":"I look."}""")
            + Open(1, """{"type":"tool_use","id":"toolu_1","name":"look","input":{}}""")
            + Piece(1, """{"type":"input_json_delta","partial_json":"{\"query\":\"ran"}""")
            + Delta("max_tokens", """{"output_tokens":9}""")
            + Stop;

        var updates = await StreamAsync(stream);

        var response = updates[^1].Response!;
        Assert.Equal(
            (ChatFinishReason.Length, "I look.", 1),
            (response.FinishReason, response.Text, response.Message!.Parts.Count)
        );
        Assert.Equal(1, response.Message.Native!.Json.GetArrayLength());
        Assert.DoesNotContain(updates, update => update.ToolCall is not null);
    }

    // Its signature comes last, and without it the provider refuses the block.
    [Theory]
    [InlineData("", 0)]
    [InlineData("""{"type":"signature_delta","signature":"c2ln"}""", 1)]
    public async Task Reasoning_that_broke_off_goes_back_only_with_its_signature(string last, int blocks)
    {
        var stream =
            Start
            + Open(0, """{"type":"thinking","thinking":"","signature":""}""")
            + Piece(0, """{"type":"thinking_delta","thinking":"Hm."}""")
            + (last.Length > 0 ? Piece(0, last) : "")
            + Open(1, """{"type":"text","text":"I"}""");

        var response = (await StreamAsync(stream))[^1].Response!;

        Assert.Equal((LlmErrorKind.Interrupted, "I"), (response.Error?.Kind, response.Text));
        Assert.Equal(blocks + 1, response.Message!.Native!.Json.GetArrayLength());
    }

    [Fact]
    public async Task An_answer_of_very_many_blocks_is_refused()
    {
        var stream = Start + string.Concat(Enumerable.Range(0, 10_001).Select(i => Open(i, """{"type":"x"}""")));

        Assert.Equal(LlmErrorKind.InvalidResponse, (await StreamAsync(stream))[^1].Response!.Error?.Kind);
    }

    [Theory]
    [InlineData("""{\"a\":""")]
    [InlineData("""{\"a\":1,\"a\":2}""")]
    [InlineData("[1]")]
    public async Task A_call_with_arguments_that_are_no_object_is_an_invalid_output(string json)
    {
        var stream =
            Start
            + Block(
                0,
                """{"type":"tool_use","id":"toolu_1","name":"look","input":{}}""",
                $$"""{"type":"input_json_delta","partial_json":"{{json}}"}"""
            )
            + Delta("tool_use", """{"output_tokens":9}""")
            + Stop;

        var response = (await StreamAsync(stream))[^1].Response!;

        Assert.Equal((LlmErrorKind.InvalidOutput, 0), (response.Error?.Kind, response.ToolCalls.Count));
    }

    public static TheoryData<string> WrongStreams =>
        [
            "data: 7\n\n" + Block(0, """{"type":"text","text":""}""") + Stop,
            "data: {\"type\":\"message_start\"}\n\n",
            Delta("end_turn", "{}"),
            Start + Open(0, "7"),
            Start + "data: {\"type\":\"content_block_start\",\"content_block\":{\"type\":\"text\"}}\n\n",
            Start + Block(0, """{"type":"text","text":""}""") + Block(0, """{"type":"text","text":""}"""),
            Start + Piece(3, """{"type":"text_delta","text":"a"}"""),
            Start + Block(0, """{"type":"text","text":""}""") + Piece(0, """{"type":"text_delta","text":"a"}"""),
            Start + Block(0, """{"type":"text","text":""}""") + "data: {\"type\":\"content_block_stop\",\"index\":0}\n\n",
            Start + Block(0, """{"type":"tool_use","name":"look","input":{}}"""),
        ];

    [Theory]
    [MemberData(nameof(WrongStreams))]
    public async Task Events_that_do_not_follow_the_protocol_are_an_invalid_response(string stream)
    {
        Assert.Equal(LlmErrorKind.InvalidResponse, (await StreamAsync(stream + Stop))[^1].Response!.Error?.Kind);
    }

    // The input alone is not nested too deeply, but the message that holds it is.
    [Fact]
    public async Task An_input_that_makes_the_message_too_deep_is_an_invalid_response()
    {
        var input = string.Concat(Enumerable.Repeat("""{\"a\":""", 63)) + "1" + new string('}', 63);
        var stream =
            Start
            + Block(
                0,
                """{"type":"tool_use","id":"toolu_1","name":"look","input":{}}""",
                $$"""{"type":"input_json_delta","partial_json":"{{input}}"}"""
            )
            + Delta("tool_use", "{}")
            + Stop;

        Assert.Equal(LlmErrorKind.InvalidResponse, (await StreamAsync(stream))[^1].Response!.Error?.Kind);
    }

    private static string Open(long index, string block) =>
        $$"""data: {"type":"content_block_start","index":{{index}},"content_block":{{block}}}""" + "\n\n";

    private static string Piece(long index, string delta) =>
        $$"""data: {"type":"content_block_delta","index":{{index}},"delta":{{delta}}}""" + "\n\n";

    private static string Block(long index, string block, params string[] deltas) =>
        Open(index, block)
        + string.Concat(deltas.Select(delta => Piece(index, delta)))
        + $$"""data: {"type":"content_block_stop","index":{{index}}}"""
        + "\n\n";

    private static string Delta(string reason, string usage) =>
        $$"""data: {"type":"message_delta","delta":{"stop_reason":"{{reason}}","stop_sequence":null},"usage":{{usage}}}"""
        + "\n\n";

    private static async Task<ChatResponse> ReadWholeAsync(string json)
    {
        using var client = Client(new ScriptedProvider().Answer(200, json));
        return await client.CompleteAsync(Request(null));
    }

    private static async Task<List<ChatUpdate>> StreamAsync(string stream, int pieceBytes = int.MaxValue)
    {
        using var client = Client(new ScriptedProvider().Stream(stream, pieceBytes));
        return await ReadAsync(client.StreamAsync(Request(null)));
    }
}
