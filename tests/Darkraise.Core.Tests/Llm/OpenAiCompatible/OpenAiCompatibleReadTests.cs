using System.Text.Json;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Tests.Llm.Http;

namespace Darkraise.Tests.Llm.OpenAiCompatible;

public sealed class OpenAiCompatibleReadTests
{
    private const string End = "data: [DONE]\n\n";

    // Reasoning in both of the forms that OpenRouter sends side by side, then the reason a second time with the usage (F-OR-3).
    private const string OpenRouterStream =
        """data: {"id":"gen-1","model":"m","choices":[{"index":0,"delta":{"role":"assistant","content":"","reasoning":"Let me ","reasoning_details":[{"type":"reasoning.text","text":"Let me ","format":"anthropic-claude-v1","index":0}]},"finish_reason":null}]}"""
        + "\n\n"
        + """data: {"id":"gen-1","model":"m","choices":[{"index":0,"delta":{"content":"","reasoning":"see.","reasoning_details":[{"type":"reasoning.text","text":"see.","index":0},{"type":"reasoning.encrypted","data":"AA==","id":"rs_1","index":1}]},"finish_reason":null}]}"""
        + "\n\n"
        + """data: {"id":"gen-1","model":"m","choices":[{"index":0,"delta":{"content":"","reasoning_details":[{"type":"reasoning.text","signature":"c2ln","index":0}]},"finish_reason":null}]}"""
        + "\n\n"
        + """data: {"id":"gen-1","model":"m","choices":[{"index":0,"delta":{"content":"Yes."},"finish_reason":"stop","native_finish_reason":"end_turn"}]}"""
        + "\n\n"
        + """data: {"id":"gen-1","model":"m","choices":[{"index":0,"delta":{"role":"assistant","content":""},"finish_reason":"stop","native_finish_reason":"end_turn"}],"usage":{"completion_tokens":2,"completion_tokens_details":{"reasoning_tokens":0},"prompt_tokens":194,"prompt_tokens_details":{"cached_tokens":0,"cache_write_tokens":100},"total_tokens":196}}"""
        + "\n\n"
        + End;

    // F-MIS-1 goes on: more of the thinking, its signature, then text as a chunk and as a plain text, and a call with an object.
    private const string MistralStream =
        "data: "
        + ConstructedFixtures.F_MIS_1
        + "\n\n"
        + """data: {"model":"mistral-medium-latest","choices":[{"index":0,"delta":{"content":[{"type":"thinking","thinking":[{"type":"text","text":" It is wrong."}],"signature":"c2ln","closed":true}]},"finish_reason":null}]}"""
        + "\n\n"
        + """data: {"model":"mistral-medium-latest","choices":[{"index":0,"delta":{"content":[{"type":"text","text":"She "},{"type":"reference","reference_ids":[1]}]},"finish_reason":null}]}"""
        + "\n\n"
        + """data: {"model":"mistral-medium-latest","choices":[{"index":0,"delta":{"content":"goes.","tool_calls":[{"id":"D681PevKs","function":{"name":"f","arguments":{"a":1}}},{"id":"xXxXxXxXx","function":{"name":"g","arguments":{}}}]},"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":3,"completion_tokens":4,"total_tokens":7}}"""
        + "\n\n"
        + End;

    // Each update as one line: a letter for its kind, then what it holds.
    public static TheoryData<string, string, string[]> Streams =>
        new()
        {
            { "openai", OfficialFixtures.F_CHAT_S1, ["T Hello", "= Stop 0/0"] },
            {
                "openai",
                ConstructedFixtures.F_CHAT_S2,
                ["C call_abc123 get_current_weather {\"location\":\"Boston, MA\"}", "= ToolCalls 82/17"]
            },
            { "deepseek", TrimmedFixtures.F_DS_S1, ["T Hello", "= Stop 7/11"] },
            { "llamacpp", ConstructedFixtures.F_LCPP_S1, ["R Short answer.", "T Hello", "= Stop 44/48"] },
            { "openrouter", OpenRouterStream, ["R Let me ", "R see.", "T Yes.", "= Stop 194/2"] },
            {
                "mistral",
                MistralStream,
                [
                    "R Check the verb.",
                    "R  It is wrong.",
                    "T She ",
                    "T goes.",
                    "C D681PevKs f {\"a\":1}",
                    "C xXxXxXxXx g {}",
                    "= ToolCalls 3/4",
                ]
            },
        };

    [Theory]
    [MemberData(nameof(Streams))]
    public async Task A_stream_gives_the_same_updates_however_it_is_cut(string server, string stream, string[] expected)
    {
        foreach (var pieceBytes in new[] { int.MaxValue, 7, 1 })
        {
            using var client = Client(new ScriptedProvider().Stream(stream, pieceBytes), server);

            var updates = await ReadAsync(client);

            Assert.Equal(expected, updates.Select(Describe));
            var response = updates[^1].Response!;
            Assert.Equal(string.Concat(updates.Select(update => update.Text)), response.Text);
            Assert.Equal(updates.Select(update => update.ToolCall).OfType<ToolCallPart>(), response.ToolCalls);
            Assert.Equal("chat.completion", JsonText.String(response.Raw!.Value, "object"));
        }
    }

    [Theory]
    [MemberData(nameof(Streams))]
    public async Task A_stream_cut_before_its_end_is_interrupted(string server, string stream, string[] expected)
    {
        var end = stream.LastIndexOf(
            "data: ",
            stream.IndexOf(
                expected[^1].Contains("Tool", StringComparison.Ordinal) ? "\"tool_calls\"}" : "\"stop\"",
                StringComparison.Ordinal
            ),
            StringComparison.Ordinal
        );
        using var client = Client(new ScriptedProvider().Stream(stream[..end]), server);

        var response = (await ReadAsync(client))[^1].Response!;

        Assert.Equal((LlmErrorKind.Interrupted, ChatFinishReason.None), (response.Error?.Kind, response.FinishReason));
    }

    [Fact]
    public async Task The_end_of_the_body_after_a_finish_reason_is_an_end_too()
    {
        using var client = Client(
            new ScriptedProvider().Stream(TrimmedFixtures.F_DS_S1.Replace(End, "", StringComparison.Ordinal)),
            "deepseek"
        );

        Assert.Equal("Hello", (await client.CompleteAsync("Hello?")).Text);
    }

    [Fact]
    public async Task The_rebuilt_object_is_what_the_server_gives_without_a_stream()
    {
        using var client = Client(
            new ScriptedProvider().Stream(ConstructedFixtures.F_CHAT_S2).Stream(MistralStream).Stream(OpenRouterStream)
        );

        AssertJson(
            """{"id":"chatcmpl-123","object":"chat.completion","created":1694268190,"model":"gpt-6-luna","choices":[{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":"{\"location\":\"Boston, MA\"}"}}]},"logprobs":null,"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":82,"completion_tokens":17,"total_tokens":99}}""",
            (await client.CompleteAsync("Hello?")).Raw
        );
        AssertJson(
            """{"role":"assistant","content":[{"type":"thinking","thinking":[{"type":"text","text":"Check the verb. It is wrong."}],"signature":"c2ln","closed":true},{"type":"text","text":"She "},{"type":"reference","reference_ids":[1]},{"type":"text","text":"goes."}],"tool_calls":[{"id":"D681PevKs","function":{"name":"f","arguments":{"a":1}}},{"id":"xXxXxXxXx","function":{"name":"g","arguments":{}}}]}""",
            (await client.CompleteAsync("Hello?")).Message!.Native!.Json
        );
        AssertJson(
            """[{"type":"reasoning.text","text":"Let me see.","format":"anthropic-claude-v1","index":0,"signature":"c2ln"},{"type":"reasoning.encrypted","data":"AA==","id":"rs_1","index":1}]""",
            JsonText.Member(
                (await client.CompleteAsync("Hello?")).Raw!.Value.GetProperty("choices")[0].GetProperty("message"),
                "reasoning_details"
            )
        );
    }

    // Each piece of the first line is one of the stream; the second line has the entries of the message. The index says nothing,
    // because many answers have 0 in all of them; a signature closes its text, and what is encrypted is always whole.
    [Theory]
    [InlineData(
        """{"type":"reasoning.text","text":"A","index":0}|{"type":"reasoning.text","text":"a","signature":"s1","index":0}|{"type":"reasoning.text","text":"B","index":0}|{"type":"reasoning.text","text":"","signature":"s2","index":0}""",
        """[{"type":"reasoning.text","text":"Aa","index":0,"signature":"s1"},{"type":"reasoning.text","text":"B","index":0,"signature":"s2"}]"""
    )]
    [InlineData(
        """{"type":"reasoning.encrypted","data":"AA==","id":"rs_1","index":0}|{"type":"reasoning.encrypted","data":"BB==","id":"rs_2","index":0}""",
        """[{"type":"reasoning.encrypted","data":"AA==","id":"rs_1","index":0},{"type":"reasoning.encrypted","data":"BB==","id":"rs_2","index":0}]"""
    )]
    [InlineData(
        """{"type":"reasoning.text","text":"A","index":0}|{"type":"reasoning.encrypted","data":"AA==","index":0}|{"type":"reasoning.text","text":"B","index":0}""",
        """[{"type":"reasoning.text","text":"A","index":0},{"type":"reasoning.encrypted","data":"AA==","index":0},{"type":"reasoning.text","text":"B","index":0}]"""
    )]
    [InlineData(
        """{"type":"reasoning.summary","summary":"A","id":"rs_1","index":0}|{"type":"reasoning.summary","summary":"a","index":0}|{"type":"reasoning.summary","summary":"B","id":"rs_2","index":0}|{"type":"reasoning.summary","summary":"C","index":1}""",
        """[{"type":"reasoning.summary","summary":"Aa","id":"rs_1","index":0},{"type":"reasoning.summary","summary":"B","id":"rs_2","index":0},{"type":"reasoning.summary","summary":"C","index":1}]"""
    )]
    [InlineData(
        """{"type":"reasoning.text","text":"B","index":1}|{"type":"reasoning.text","text":"A","index":0}""",
        """[{"type":"reasoning.text","text":"B","index":1},{"type":"reasoning.text","text":"A","index":0}]"""
    )]
    public async Task The_details_of_the_reasoning_are_put_together_in_the_order_they_came(string pieces, string expected)
    {
        var stream = string.Concat(
            pieces
                .Split('|')
                .Select(piece => $$$"""data: {"choices":[{"delta":{"reasoning_details":[{{{piece}}}]}}]}""" + "\n\n")
                .Append("""data: {"choices":[{"delta":{"content":"a"},"finish_reason":"stop"}]}""" + "\n\n")
        );
        using var client = Client(new ScriptedProvider().Stream(stream), "openrouter");

        var raw = (await client.CompleteAsync("Hello?")).Raw!.Value;

        AssertJson(expected, JsonText.Member(raw.GetProperty("choices")[0].GetProperty("message"), "reasoning_details"));
    }

    [Fact]
    public async Task Calls_that_are_mixed_are_put_together_by_their_index()
    {
        const string Stream = """
            data: {"choices":[{"delta":{"tool_calls":[{"index":1,"id":"b","type":"function","function":{"name":"g","arguments":"{\"b\""}}]}}]}

            data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"a","type":"function","function":{"name":"f","arguments":""}},{"index":1,"function":{"name":"","arguments":":2}"}}]}}]}

            data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"a","function":{"arguments":"{\"a\":1}"}}]}}]}

            data: {"choices":[{"delta":{},"finish_reason":"stop"}],"x_groq":{"id":"req_1","usage":{"prompt_tokens":1,"completion_tokens":2}}}


            """;
        using var client = Client(new ScriptedProvider().Stream(Stream), "groq");

        var updates = await ReadAsync(client);

        Assert.Equal(["C a f {\"a\":1}", "C b g {\"b\":2}", "= ToolCalls 1/2"], updates.Select(Describe));
    }

    // Other choices come only when the caller asked for them, so they are in the raw answer alone.
    [Fact]
    public async Task The_first_choice_is_the_answer()
    {
        const string Stream = """
            data: {"choices":[{"index":0,"delta":{"content":"a"}},{"index":1,"delta":{"content":"x"}}]}

            data: {"choices":[{"index":1,"delta":{},"finish_reason":"stop"},{"index":0,"delta":{"content":"b"},"finish_reason":"length","logprobs":{"content":[{"token":"b"}]}}]}


            """;
        using var client = Client(new ScriptedProvider().Stream(Stream));

        var updates = await ReadAsync(client);

        Assert.Equal(["T a", "T b", "= Length 0/0"], updates.Select(Describe));
        Assert.Equal(2, updates[^1].Response!.Raw!.Value.GetProperty("choices").GetArrayLength());
    }

    [Theory]
    [InlineData(
        "openai",
        OfficialFixtures.F_CHAT_1,
        "C call_abc123 get_current_weather {\n\"location\": \"Boston, MA\"\n}|= ToolCalls 82/17"
    )]
    [InlineData("deepseek", ConstructedFixtures.F_DS_1, "R Compare 9.80 and 9.11.|T 9.8 is larger.|= Stop 12/20")]
    [InlineData(
        "groq",
        TrimmedFixtures.F_GROQ_2,
        "T Fast language models have gained significant attention in recent years.|= Stop 18/556"
    )]
    [InlineData(
        "openrouter",
        OfficialFixtures.F_OR_2,
        "R Analyzed the problem by breaking it into components|R Let me work through this systematically:\n1. First consideration...\n2. Second consideration...|T Based on my analysis, I recommend the following approach...|= Other 0/0"
    )]
    public async Task An_answer_that_is_no_stream_is_read_whole(string server, string response, string expected)
    {
        using var client = Client(new ScriptedProvider().Answer(200, response), server);

        Assert.Equal(expected.Split('|'), (await ReadAsync(client)).Select(Describe));
    }

    [Fact]
    public async Task Usage_and_the_model_are_read_with_what_the_cache_and_the_reasoning_took()
    {
        using var client = Client(
            new ScriptedProvider()
                .Answer(200, ConstructedFixtures.F_DS_1)
                .Stream("data: " + OfficialFixtures.F_OR_3 + "\n\ndata: {\"choices\":[{\"finish_reason\":\"stop\"}]}\n\n")
                .Answer(
                    200,
                    """{"choices":[{"message":{"content":""}}],"usage":{"prompt_tokens":9,"prompt_cache_hit_tokens":4,"completion_tokens":1.5}}"""
                )
        );

        var first = await client.CompleteAsync("Hello?");
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 12,
                OutputTokens = 20,
                ReasoningTokens = 12,
            },
            first.Usage
        );
        Assert.Equal(("deepseek-flash", "stop"), (first.Model, first.RawFinishReason));
        Assert.Equal(
            new TokenUsage
            {
                InputTokens = 194,
                CacheWriteTokens = 100,
                OutputTokens = 2,
            },
            (await client.CompleteAsync("Hello?")).Usage
        );
        Assert.Equal(new TokenUsage { InputTokens = 9, CacheReadTokens = 4 }, (await client.CompleteAsync("Hello?")).Usage);
    }

    [Theory]
    [InlineData("stop", ChatFinishReason.Stop)]
    [InlineData("length", ChatFinishReason.Length)]
    [InlineData("model_length", ChatFinishReason.Length)]
    [InlineData("tool_calls", ChatFinishReason.ToolCalls)]
    [InlineData("function_call", ChatFinishReason.ToolCalls)]
    [InlineData("something_new", ChatFinishReason.Other)]
    public void Each_finish_reason_has_its_meaning(string reason, ChatFinishReason expected)
    {
        var response = Read($$"""{"choices":[{"message":{"content":"a"},"finish_reason":"{{reason}}"}]}""");

        Assert.Equal((expected, reason, true), (response.FinishReason, response.RawFinishReason, response.IsSuccessful));
    }

    [Theory]
    [InlineData("""{"message":{"content":null,"refusal":"I cannot assist."},"finish_reason":"stop"}""", LlmErrorKind.Refused, "")]
    [InlineData("""{"message":{"content":"Half"},"finish_reason":"content_filter"}""", LlmErrorKind.Refused, "Half")]
    [InlineData("""{"message":{"content":"Half"},"finish_reason":"error"}""", LlmErrorKind.ServerError, "Half")]
    [InlineData("""{"message":{"content":""},"finish_reason":"insufficient_system_resource"}""", LlmErrorKind.ServerError, "")]
    [InlineData("""{"message":{"content":"Half"},"finish_reason":"aborted"}""", LlmErrorKind.Interrupted, "Half")]
    [InlineData("""{"message":{"content":""},"error":{"code":429,"message":"Slow"}}""", LlmErrorKind.RateLimited, "")]
    [InlineData("""{"message":{"tool_calls":[{"id":"a","function":{"arguments":"{}"}}]}}""", LlmErrorKind.InvalidResponse, "")]
    [InlineData("""{"message":7}""", LlmErrorKind.InvalidResponse, "")]
    [InlineData("7", LlmErrorKind.InvalidResponse, "")]
    public void An_answer_that_failed_is_an_error_and_keeps_its_text(string choice, LlmErrorKind expected, string text)
    {
        var response = Read($$"""{"choices":[{{choice}}]}""");

        Assert.Equal((expected, text), (response.Error?.Kind, response.Text));
        Assert.Equal(expected == LlmErrorKind.Refused ? ChatFinishReason.Refusal : ChatFinishReason.None, response.FinishReason);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"choices":[]}""")]
    [InlineData("""{"choices":{"message":{}}}""")]
    public void An_answer_without_a_choice_is_invalid(string response)
    {
        Assert.Equal(LlmErrorKind.InvalidResponse, Read(response).Error?.Kind);
    }

    [Fact]
    public void Calls_without_an_id_get_one_that_their_results_can_name()
    {
        var response = Read(
            """{"choices":[{"message":{"content":[{"type":"unknown"}],"tool_calls":[{"id":"call_1","type":"function","function":{"name":"f","arguments":" "}},{"function":{"name":"g"}},{"id":"","type":"custom","custom":{"name":"h","input":"x"}}]},"finish_reason":"tool_calls"}]}"""
        );

        Assert.Equal([new ToolCallPart("call_1", "f", "{}"), new ToolCallPart("call_2", "g", "{}")], response.ToolCalls);
        AssertJson(
            """{"role":"assistant","content":[{"type":"unknown"}],"tool_calls":[{"id":"call_1","type":"function","function":{"name":"f","arguments":" "}},{"id":"call_2","function":{"name":"g"}},{"id":"call_3","type":"custom","custom":{"name":"h","input":"x"}}]}""",
            response.Message!.Native!.Json
        );
    }

    [Fact]
    public async Task Calls_with_one_id_get_different_ones_in_the_updates_and_in_the_message_that_goes_back()
    {
        const string Stream = """
            data: {"choices":[{"delta":{"tool_calls":[{"index":0,"id":"a","function":{"name":"f","arguments":"{}"}},{"index":1,"id":"a","function":{"name":"g","arguments":"{}"}}]},"finish_reason":"tool_calls"}]}


            """;
        using var client = Client(new ScriptedProvider().Stream(Stream));

        var updates = await ReadAsync(client);

        Assert.Equal(["C a f {}", "C call_1 g {}", "= ToolCalls 0/0"], updates.Select(Describe));
        var calls = updates[^1].Response!.Message!.Native!.Json.GetProperty("tool_calls");
        Assert.Equal(["a", "call_1"], calls.EnumerateArray().Select(call => call.GetProperty("id").GetString()));
    }

    [Theory]
    [InlineData("openrouter", 429, OfficialFixtures.F_OR_1, LlmErrorKind.RateLimited, "Rate limit exceeded")]
    [InlineData("openrouter", 200, OfficialFixtures.F_OR_1, LlmErrorKind.RateLimited, "Rate limit exceeded")]
    [InlineData("groq", 400, OfficialFixtures.F_GROQ_1, LlmErrorKind.InvalidOutput, "Invalid tool call generated")]
    [InlineData(
        "mistral",
        422,
        ConstructedFixtures.F_MIS_2,
        LlmErrorKind.InvalidRequest,
        "Input should be less than or equal to 1.5"
    )]
    [InlineData(
        "mistral",
        200,
        ConstructedFixtures.F_MIS_2,
        LlmErrorKind.InvalidRequest,
        "Input should be less than or equal to 1.5"
    )]
    [InlineData("vllm", 404, ConstructedFixtures.F_VLLM_1, LlmErrorKind.NotFound, "The model `x` does not exist.")]
    [InlineData("llamacpp", 401, OfficialFixtures.F_LCPP_1, LlmErrorKind.Authentication, "Invalid API Key")]
    [InlineData(
        "llamacpp",
        400,
        ConstructedFixtures.F_LCPP_2,
        LlmErrorKind.ContextTooLong,
        "the request exceeds the available context size"
    )]
    public async Task The_error_of_each_server_has_its_kind_and_its_words(
        string server,
        int status,
        string body,
        LlmErrorKind expected,
        string message
    )
    {
        using var client = Client(new ScriptedProvider().Answer(status, body), server, options => options.Retry.MaxRetries = 0);

        var error = (await client.CompleteAsync("Hello?")).Error!;

        Assert.Equal((expected, message), (error.Kind, error.Message));
    }

    [Theory]
    [InlineData(OfficialFixtures.F_OR_S1, LlmErrorKind.RateLimited, "Rate limit exceeded")]
    [InlineData(
        "data: " + ConstructedFixtures.F_LCPP_2 + "\n\n",
        LlmErrorKind.ContextTooLong,
        "the request exceeds the available context size"
    )]
    [InlineData(
        "data: " + ConstructedFixtures.F_MIS_2 + "\n\n",
        LlmErrorKind.InvalidRequest,
        "Input should be less than or equal to 1.5"
    )]
    [InlineData("data: {\"choices\":[{\"error\":{\"code\":502,\"message\":\"Gone\"}}]}\n\n", LlmErrorKind.ServerError, "Gone")]
    [InlineData(
        "data: {\"choices\":[{\"delta\":{},\"finish_reason\":\"stop\"}],\"x_groq\":{\"id\":\"req_1\",\"error\":\"over capacity\"}}\n\n",
        LlmErrorKind.ServerError,
        "over capacity"
    )]
    public async Task An_error_inside_a_stream_ends_it(string rest, LlmErrorKind expected, string message)
    {
        const string Start = "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hel\"}}]}\n\n";
        using var client = Client(new ScriptedProvider().Stream(Start + rest));

        var updates = await ReadAsync(client);

        var response = updates[^1].Response!;
        Assert.Equal((expected, message), (response.Error?.Kind, response.Error?.Message));
        Assert.Equal(("Hel", "Hel"), (updates[0].Text, response.Text));
    }

    [Theory]
    [InlineData("7", null)]
    [InlineData("[]", null)]
    [InlineData("""{"choices":7}""", null)]
    [InlineData(
        """{"choices":[7,{"index":"a","delta":7},{"delta":{"content":{"a":1},"reasoning_details":[7],"tool_calls":[7]}}]}""",
        null
    )]
    [InlineData("""{"choices":[{"delta":{"tool_calls":[{"index":-5,"function":7}]}}]}""", LlmErrorKind.InvalidResponse)]
    [InlineData("""{"choices":[{"index":9223372036854775807,"delta":{}}]}""", LlmErrorKind.Interrupted)]
    public async Task A_piece_of_a_wrong_form_is_left_out_or_makes_the_answer_an_error(string piece, LlmErrorKind? expected)
    {
        const string End = """{"choices":[{"index":0,"delta":{"content":"a"},"finish_reason":"stop"}]}""";
        using var client = Client(new ScriptedProvider().Stream($"data: {piece}\n\ndata: {End}\n\n"));

        var response = (await ReadAsync(client))[^1].Response!;

        Assert.Equal(expected, response.Error?.Kind);
        if (expected is null)
            Assert.Equal("a", response.Text);
    }

    // Each of them takes far more memory than the few bytes that name it.
    [Theory]
    [InlineData("""{"index":0,"delta":{"tool_calls":[""", """{"index":#}""", "]}}")]
    [InlineData("""{"index":0,"delta":{"reasoning_details":[""", "{}", "]}}")]
    [InlineData("""{"index":0,"delta":{"content":[""", "{}", "]}}")]
    [InlineData("", """{"index":#}""", "")]
    public async Task An_answer_of_very_many_parts_is_refused(string start, string part, string end)
    {
        var parts = Enumerable.Range(0, 10_001).Select(i => part.Replace("#", $"{i}", StringComparison.Ordinal));
        var stream = $"data: {{\"choices\":[{start}{string.Join(',', parts)}{end}]}}\n\n";
        using var client = Client(new ScriptedProvider().Stream(stream));

        var error = (await client.CompleteAsync("Hello?")).Error;

        Assert.Equal(
            (LlmErrorKind.InvalidResponse, true),
            (error?.Kind, error?.Message.Contains("10000", StringComparison.Ordinal))
        );
    }

    [Fact]
    public async Task A_member_that_stands_twice_is_an_invalid_response()
    {
        using var client = Client(new ScriptedProvider().Stream("data: {\"choices\":[],\"choices\":[]}\n\n"));

        Assert.Equal(LlmErrorKind.InvalidResponse, (await client.CompleteAsync("Hello?")).Error?.Kind);
    }

    private static string Describe(ChatUpdate update) =>
        update switch
        {
            { Text: { } text } => $"T {text}",
            { Reasoning: { } reasoning } => $"R {reasoning}",
            { ToolCall: { } call } => $"C {call.Id} {call.Name} {call.Arguments}",
            { Response: { IsSuccessful: true } response } =>
                $"= {response.FinishReason} {response.Usage?.InputTokens ?? 0}/{response.Usage?.OutputTokens ?? 0}",
            _ => $"! {update.Response?.Error}",
        };

    private static OpenAiCompatibleClient Client(
        ScriptedProvider provider,
        string server = "llamacpp",
        Action<OpenAiCompatibleOptions>? configure = null
    )
    {
        // Every profile reads the same way; the name decides only the form of the message that goes back.
        var options = new OpenAiCompatibleOptions { Server = CompatibleServer.LlamaCpp with { Name = server }, Model = "m" };
        configure?.Invoke(options);
        return new OpenAiCompatibleClient(options, provider.Clock, provider);
    }

    private static async Task<List<ChatUpdate>> ReadAsync(OpenAiCompatibleClient client)
    {
        var updates = new List<ChatUpdate>();
        await foreach (var update in client.StreamAsync("Hello?"))
            updates.Add(update);
        return updates;
    }

    private static ChatResponse Read(string response) =>
        new ChatCompletionsCodec(CompatibleServer.LlamaCpp, new ErrorReader("")).Read(JsonText.Parse(response));

    private static void AssertJson(string expected, JsonElement? actual) =>
        Assert.True(JsonElement.DeepEquals(JsonText.Parse(expected), actual!.Value), $"Got {actual}");
}
