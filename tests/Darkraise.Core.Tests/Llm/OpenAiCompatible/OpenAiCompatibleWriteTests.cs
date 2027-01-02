using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Llm.OpenAiCompatible;
using Darkraise.Tests.Llm.Sessions;

namespace Darkraise.Tests.Llm.OpenAiCompatible;

public sealed class OpenAiCompatibleWriteTests
{
    private static readonly ChatOutputFormat Proofread = new(
        "proofread",
        Json("""{"type":"object","properties":{"right":{"type":"string"}},"required":["right"],"additionalProperties":false}""")
    );

    [Fact]
    public void A_request_with_a_tool_is_that_of_the_documentation()
    {
        var tool = new ChatTool(
            "get_current_weather",
            "Get the current weather in a given location",
            Json(
                """{"type":"object","properties":{"location":{"type":"string","description":"The city and state, e.g. San Francisco, CA"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location"]}"""
            ),
            (_, _) => throw new NotSupportedException()
        );

        var body = Body(
            CompatibleServer.OpenAi,
            new ChatOptions
            {
                Tools = [tool],
                ToolChoice = ChatToolChoice.Auto,
                Reasoning = ReasoningEffort.None,
            },
            stream: false,
            ChatMessage.User("What is the weather like in Boston today?")
        );

        AssertJson(OfficialFixtures.F_CHAT_1_REQUEST, body);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_turn_after_a_tool_call_sends_the_call_and_its_result(bool isNative)
    {
        var answer = Read(CompatibleServer.OpenAi, OfficialFixtures.F_CHAT_1).Message!;
        if (!isNative)
            answer = answer with { Parts = answer.Parts };

        var body = Body(
            CompatibleServer.OpenAi,
            new ChatOptions { Reasoning = ReasoningEffort.None },
            stream: false,
            ChatMessage.User("What is the weather like in Boston today?"),
            answer,
            ChatMessage.ToolResults(
                new ToolResultPart(
                    "call_abc123",
                    "get_current_weather",
                    ToolOutput.FromText("""{"temperature":7,"unit":"celsius"}""")
                )
            )
        );

        AssertJson(ConstructedFixtures.F_CHAT_2, body);
    }

    [Fact]
    public void A_schema_goes_into_the_response_format()
    {
        var body = Write(
            CompatibleServer.OpenAi,
            new ChatOptions { OutputFormat = Proofread },
            false,
            "gpt-6.2-sol",
            ChatMessage.User("She go to school.")
        ).Body!;

        AssertJson(ConstructedFixtures.F_CHAT_3, body);
    }

    // The members beside the model and the messages.
    public static TheoryData<string, string, int> SamplingOfEachServer =>
        new()
        {
            { "openai", """{"max_completion_tokens":9,"temperature":0.5,"top_p":0.25,"seed":7,"stop":["END"]}""", 3 },
            {
                "openrouter",
                """{"max_tokens":9,"temperature":0.5,"top_p":0.25,"top_k":40,"min_p":0.125,"repetition_penalty":1.5,"seed":7,"stop":["END"]}""",
                0
            },
            { "deepseek", """{"max_tokens":9,"temperature":0.5,"top_p":0.25,"stop":["END"]}""", 4 },
            { "groq", """{"max_completion_tokens":9,"temperature":0.5,"top_p":0.25,"seed":7,"stop":["END"]}""", 3 },
            { "mistral", """{"max_tokens":9,"temperature":0.5,"top_p":0.25,"random_seed":7,"stop":["END"]}""", 3 },
            {
                "vllm",
                """{"max_completion_tokens":9,"temperature":0.5,"top_p":0.25,"top_k":40,"min_p":0.125,"repetition_penalty":1.5,"seed":7,"stop":["END"]}""",
                0
            },
            {
                "lmstudio",
                """{"max_tokens":9,"temperature":0.5,"top_p":0.25,"top_k":40,"repeat_penalty":1.5,"seed":7,"stop":["END"]}""",
                1
            },
            {
                "llamacpp",
                """{"max_tokens":9,"temperature":0.5,"top_p":0.25,"top_k":40,"min_p":0.125,"repeat_penalty":1.5,"seed":7,"stop":["END"]}""",
                0
            },
            { "localhost:11434", """{"max_tokens":9,"temperature":0.5,"top_p":0.25,"seed":7,"stop":["END"]}""", 3 },
        };

    [Theory]
    [MemberData(nameof(SamplingOfEachServer))]
    public void Sampling_has_the_names_of_the_server_and_what_it_lacks_is_a_warning(string server, string expected, int warnings)
    {
        var options = new ChatOptions
        {
            MaxOutputTokens = 9,
            Temperature = 0.5,
            TopP = 0.25,
            TopK = 40,
            MinP = 0.125,
            RepetitionPenalty = 1.5,
            Seed = 7,
            StopSequences = ["END"],
        };

        var written = Write(Server(server), options, stream: false);

        AssertJson(expected, Options(written.Body!));
        Assert.Equal(warnings, written.Warnings.Count);
        Assert.All(written.Warnings, warning => Assert.StartsWith($"{server} has no option for ", warning));
        if (server == "deepseek")
            Assert.Contains("deepseek has no option for Seed, so it was not sent.", written.Warnings);
    }

    [Theory]
    [InlineData("openai", true)]
    [InlineData("openrouter", false)]
    [InlineData("deepseek", false)]
    [InlineData("groq", false)]
    [InlineData("mistral", false)]
    [InlineData("vllm", true)]
    [InlineData("lmstudio", true)]
    [InlineData("llamacpp", true)]
    [InlineData("localhost:11434", true)]
    public void A_stream_asks_for_its_usage_where_the_server_wants_to_be_asked(string server, bool asks)
    {
        AssertJson(
            asks ? """{"stream":true,"stream_options":{"include_usage":true}}""" : """{"stream":true}""",
            Options(Body(Server(server), null, stream: true))
        );
        AssertJson("{}", Options(Body(Server(server), null, stream: false)));
    }

    [Theory]
    [InlineData("openai", ReasoningEffort.None, """{"reasoning_effort":"none"}""", null)]
    [InlineData("openai", ReasoningEffort.Minimal, """{"reasoning_effort":"minimal"}""", null)]
    [InlineData("openai", ReasoningEffort.Low, """{"reasoning_effort":"low"}""", null)]
    [InlineData("openai", ReasoningEffort.Medium, """{"reasoning_effort":"medium"}""", null)]
    [InlineData("openai", ReasoningEffort.High, """{"reasoning_effort":"high"}""", null)]
    [InlineData("openai", ReasoningEffort.ExtraHigh, """{"reasoning_effort":"xhigh"}""", null)]
    [InlineData("openai", ReasoningEffort.Maximum, """{"reasoning_effort":"max"}""", null)]
    [InlineData("vllm", ReasoningEffort.None, """{"chat_template_kwargs":{"enable_thinking":false}}""", null)]
    [InlineData("vllm", ReasoningEffort.Low, """{"reasoning_effort":"low"}""", null)]
    [InlineData("deepseek", ReasoningEffort.None, """{"reasoning_effort":"none"}""", null)]
    [InlineData("deepseek", ReasoningEffort.High, """{"reasoning_effort":"high"}""", null)]
    [InlineData("deepseek", ReasoningEffort.Medium, """{"reasoning_effort":"low"}""", "Medium, so Low")]
    [InlineData("deepseek", ReasoningEffort.ExtraHigh, """{"reasoning_effort":"high"}""", "ExtraHigh, so High")]
    public void A_reasoning_level_that_the_server_lacks_becomes_the_next_lower_one(
        string server,
        ReasoningEffort asked,
        string expected,
        string? warning
    )
    {
        var written = Write(Server(server), new ChatOptions { Reasoning = asked }, stream: false);

        AssertJson(expected, Options(written.Body!));
        Assert.Equal(warning is null ? [] : [$"{server} has no reasoning level {warning} was sent."], written.Warnings);
    }

    [Fact]
    public void Below_the_lowest_reasoning_level_the_lowest_is_sent()
    {
        var server = CompatibleServer.OpenAi with { ReasoningEfforts = [ReasoningEffort.High, ReasoningEffort.Low] };

        var written = Write(server, new ChatOptions { Reasoning = ReasoningEffort.None }, stream: false);

        AssertJson("""{"reasoning_effort":"low"}""", Options(written.Body!));
        Assert.Single(written.Warnings);
    }

    [Theory]
    [InlineData("openai", """{"type":"json_schema"}""", false, true)]
    [InlineData("openrouter", """{"type":"json_schema"}""", false, true)]
    [InlineData("groq", """{"type":"json_schema"}""", false, false)]
    [InlineData("deepseek", """{"type":"json_object"}""", true, true)]
    [InlineData("prompt", null, true, true)]
    public void A_schema_goes_where_the_server_reads_it(string name, string? format, bool isInPrompt, bool streams)
    {
        var server =
            name == "prompt"
                ? CompatibleServer.LmStudio with
                {
                    StructuredOutput = StructuredOutputSupport.PromptOnly,
                }
                : Server(name);
        var options = new ChatOptions { System = "Be strict.", OutputFormat = Proofread };

        var body = Body(server, options, stream: false);

        var sent = body["response_format"]?.DeepClone().AsObject();
        sent?.Remove("json_schema");
        Assert.True(JsonNode.DeepEquals(format is null ? null : JsonNode.Parse(format), sent));
        var system = body["messages"]![0]!["content"]!.GetValue<string>();
        Assert.StartsWith("Be strict.", system);
        Assert.Equal(isInPrompt, system.Contains("\"right\":{\"type\":\"string\"}", StringComparison.Ordinal));
        Assert.Equal(name == "openrouter", JsonNode.DeepEquals(body["provider"], Json("""{"require_parameters":true}""")));
        var codec = new ChatCompletionsCodec(server, new ErrorReader(""));
        Assert.Equal(streams, codec.CanStream(Request(options, ChatMessage.User("Hello?"))));
        Assert.True(codec.CanStream(Request(null, ChatMessage.User("Hello?"))));
    }

    [Fact]
    public void Only_a_typed_tool_asks_to_be_held_to_its_schema_and_only_where_the_server_can()
    {
        var typed = ChatTool.Create("typed", "", SessionJson.Default.WeatherQuery, (_, _) => Task.FromResult(""));
        var options = new ChatOptions { Tools = [typed, Free("free")] };

        Assert.Equal([true, null], Strict(CompatibleServer.OpenAi));
        Assert.Equal([null, null], Strict(CompatibleServer.DeepSeek));

        bool?[] Strict(CompatibleServer server) =>
            [
                .. Body(server, options, stream: false)["tools"]!
                    .AsArray()
                    .Select(tool => tool!["function"]!["strict"]?.GetValue<bool>()),
            ];
    }

    public static TheoryData<ChatToolChoice, string> ToolChoices =>
        new()
        {
            { ChatToolChoice.Auto, "\"auto\"" },
            { ChatToolChoice.None, "\"none\"" },
            { ChatToolChoice.Required, "\"required\"" },
            { ChatToolChoice.ForTool("x"), """{"type":"function","function":{"name":"x"}}""" },
        };

    [Theory]
    [MemberData(nameof(ToolChoices))]
    public void A_tool_choice_has_the_nested_form(ChatToolChoice choice, string expected)
    {
        var options = new ChatOptions
        {
            Tools = [Free("x")],
            ToolChoice = choice,
            ParallelToolCalls = false,
        };

        var body = Options(Body(CompatibleServer.OpenAi, options, stream: false));

        Assert.True(body.Remove("tools"));
        AssertJson($$"""{"tool_choice":{{expected}},"parallel_tool_calls":false}""", body);
    }

    // The server refuses both members in a request that has no tools. Those of ExtraBody are tools too.
    [Fact]
    public void Without_tools_nothing_is_said_of_their_choice()
    {
        var options = new ChatOptions { ToolChoice = ChatToolChoice.None, ParallelToolCalls = false };
        var own = options with { ExtraBody = new() { ["tools"] = new JsonArray(new JsonObject { ["type"] = "web_search" }) } };

        AssertJson("{}", Options(Body(CompatibleServer.OpenAi, options, stream: false)));
        AssertJson(
            """{"tool_choice":"none","parallel_tool_calls":false}""",
            Options(Body(CompatibleServer.OpenAi, own, stream: false))
        );
        AssertJson(
            """{"tool_choice":"required"}""",
            Options(Body(CompatibleServer.OpenAi, new ChatOptions { ToolChoice = ChatToolChoice.Required }, stream: false))
        );
    }

    [Fact]
    public void A_server_that_cannot_be_strict_is_not_asked_to_be()
    {
        var options = new ChatOptions { OutputFormat = Proofread };

        Assert.True(IsStrict(CompatibleServer.Groq));
        Assert.Null(IsStrict(CompatibleServer.Groq with { StrictSchemas = false }));

        bool? IsStrict(CompatibleServer server) =>
            Body(server, options, stream: false)["response_format"]!["json_schema"]!["strict"]?.GetValue<bool>();
    }

    // DeepSeek refuses a request with tools in which a message of the model has no reasoning, whoever wrote that message.
    [Fact]
    public void With_tools_every_message_of_the_model_has_the_reasoning_that_the_server_wants()
    {
        var own = Read(CompatibleServer.DeepSeek, ConstructedFixtures.F_DS_1).Message!;
        var silent = Read(CompatibleServer.DeepSeek, """{"choices":[{"message":{"content":"Yes."},"finish_reason":"stop"}]}""");
        ChatMessage[] history =
        [
            ChatMessage.User("a"),
            own,
            silent.Message!,
            new ChatMessage(ChatRole.Assistant, [new ReasoningPart("Think"), new ReasoningPart("more."), new TextPart("Yes.")]),
            .. Turn("call_1", ToolOutput.FromText("c")),
        ];
        var withTools = new ChatOptions { Tools = [Free("x")] };

        Assert.Equal(["Compare 9.80 and 9.11.", " ", "Think\nmore.", " "], Reasoning(CompatibleServer.DeepSeek, withTools));
        Assert.Equal(["Compare 9.80 and 9.11.", null, null, null], Reasoning(CompatibleServer.DeepSeek, new ChatOptions()));
        Assert.Equal(
            ["Compare 9.80 and 9.11.", null, null, null],
            Reasoning(CompatibleServer.DeepSeek, withTools with { Reasoning = ReasoningEffort.None })
        );
        Assert.Equal([null, null, null, null], Reasoning(CompatibleServer.OpenAi, withTools));

        string?[] Reasoning(CompatibleServer server, ChatOptions options) =>
            [
                .. Body(server, options, stream: false, history)["messages"]!
                    .AsArray()
                    .Where(message => message!["role"]!.GetValue<string>() == "assistant")
                    .Select(message => message!["reasoning_content"]?.GetValue<string>()),
            ];
    }

    // Older models of Mistral take nothing but nine letters and digits.
    [Fact]
    public void The_ids_of_calls_have_the_length_that_the_server_wants()
    {
        ChatMessage[] history =
        [
            ChatMessage.User("a"),
            .. Turn("D681PevKs", ToolOutput.FromText("b")),
            .. Turn("toolu_01A", ToolOutput.FromText("c")),
        ];

        var messages = Write(CompatibleServer.Mistral, null, false, "m", history).Body!["messages"]!;

        Assert.Equal("D681PevKs", messages[1]!["tool_calls"]![0]!["id"]!.GetValue<string>());
        Assert.Equal("D681PevKs", messages[2]!["tool_call_id"]!.GetValue<string>());
        Assert.Equal("000000001", messages[3]!["tool_calls"]![0]!["id"]!.GetValue<string>());
        Assert.Equal("000000001", messages[4]!["tool_call_id"]!.GetValue<string>());
    }

    [Fact]
    public void The_long_time_of_the_prompt_cache_is_a_warning_and_the_short_one_is_what_happens_anyway()
    {
        var brief = Write(CompatibleServer.OpenAi, new ChatOptions { PromptCache = PromptCache.Brief }, stream: false);
        var extended = Write(CompatibleServer.OpenAi, new ChatOptions { PromptCache = PromptCache.Extended }, stream: false);

        Assert.Empty(brief.Warnings);
        Assert.Equal(["openai has no option for PromptCache.Extended, so it was not sent."], extended.Warnings);
        AssertJson("{}", Options(extended.Body!));
    }

    [Fact]
    public void Texts_pictures_and_documents_are_chunks_of_the_message()
    {
        var body = Body(
            CompatibleServer.OpenAi,
            null,
            stream: false,
            ChatMessage.User(
                new TextPart("Read these."),
                new FilePart(new byte[] { 1, 2, 3 }, "image/png"),
                new FilePart(new Uri("https://example.org/ü.jpg"), "image/jpeg"),
                new FilePart(new byte[] { 0xFB, 0xFF }, "application/pdf"),
                new FilePart(new byte[] { 4 }, "text/plain") { FileName = "notes.txt" },
                new ProviderPart(
                    new ProviderContent(
                        "openai-chat:openai",
                        JsonText.Parse("""{"type":"input_audio","input_audio":{"data":"AQID","format":"wav"}}""")
                    )
                )
            )
        );

        AssertJson(
            """
            [
              {"type":"text","text":"Read these."},
              {"type":"image_url","image_url":{"url":"data:image/png;base64,AQID"}},
              {"type":"image_url","image_url":{"url":"https://example.org/%C3%BC.jpg"}},
              {"type":"file","file":{"filename":"document.pdf","file_data":"data:application/pdf;base64,+/8="}},
              {"type":"file","file":{"filename":"notes.txt","file_data":"data:text/plain;base64,BA=="}},
              {"type":"input_audio","input_audio":{"data":"AQID","format":"wav"}}
            ]
            """,
            body["messages"]![0]!["content"]
        );
    }

    [Fact]
    public void The_name_of_a_picture_is_not_dropped_in_silence()
    {
        var picture = new FilePart(new byte[] { 1 }, "image/png") { FileName = "a.png" };

        var written = Write(CompatibleServer.OpenAi, null, false, "m", ChatMessage.User(picture, picture));

        Assert.StartsWith("The name of a picture was not sent", Assert.Single(written.Warnings));
    }

    public static TheoryData<ChatMessage> WhatNoServerTakes =>
        [
            ChatMessage.User(new FilePart(new Uri("https://example.org/a.pdf"), "application/pdf")),
            ChatMessage.User(new FilePart(new Uri("a.png", UriKind.Relative), "image/png")),
            ChatMessage.User(new ProviderPart(new ProviderContent("anthropic", JsonText.Parse("{}")))),
            new ChatMessage(ChatRole.Assistant, [new FilePart(new byte[] { 1 }, "image/png")]),
        ];

    [Theory]
    [MemberData(nameof(WhatNoServerTakes))]
    public void What_the_dialect_has_no_place_for_fails_the_request(ChatMessage message)
    {
        var written = Write(CompatibleServer.OpenAi, null, false, "m", message, ChatMessage.User("?"));

        Assert.Equal(LlmErrorKind.Unsupported, written.Error?.Kind);
        Assert.Null(written.Body);
    }

    [Fact]
    public void A_file_in_the_result_of_a_tool_fails_the_request()
    {
        var output = new ToolOutput([new FilePart(new byte[] { 1 }, "image/png")]);

        var written = Write(CompatibleServer.OpenAi, null, false, "m", [.. Turn("a", output)]);

        Assert.Equal(LlmErrorKind.Unsupported, written.Error?.Kind);
    }

    [Fact]
    public void A_history_of_another_provider_is_written_from_its_parts()
    {
        ChatMessage[] history =
        [
            ChatMessage.User("Hello?"),
            new ChatMessage(
                ChatRole.Assistant,
                [
                    new ReasoningPart("Think."),
                    new TextPart("One "),
                    new TextPart("moment."),
                    new ToolCallPart("id with blanks", "f", ""),
                    new ToolCallPart("call_1", "g", """{"a":1}"""),
                ]
            )
            {
                Native = new ProviderContent("anthropic", JsonText.Parse("[]")),
            },
            ChatMessage.ToolResults(
                new ToolResultPart("id with blanks", "f", new ToolOutput([new TextPart("a"), new TextPart("b")])),
                new ToolResultPart("call_1", "g", ToolOutput.FromError("It broke."))
            ),
            .. Turn("call_1", ToolOutput.FromText("c")),
        ];

        var body = Write(CompatibleServer.DeepSeek, new ChatOptions { System = "Be brief." }, false, "m", history).Body!;

        AssertJson(
            """
            [
              {"role":"system","content":"Be brief."},
              {"role":"user","content":"Hello?"},
              {"role":"assistant","content":"One moment.","tool_calls":[
                {"id":"call_2","type":"function","function":{"name":"f","arguments":"{}"}},
                {"id":"call_1","type":"function","function":{"name":"g","arguments":"{\"a\":1}"}}
              ]},
              {"role":"tool","tool_call_id":"call_2","content":"a\nb"},
              {"role":"tool","tool_call_id":"call_1","content":"Error: It broke."},
              {"role":"assistant","content":null,"tool_calls":[
                {"id":"call_3","type":"function","function":{"name":"f","arguments":"{}"}}
              ]},
              {"role":"tool","tool_call_id":"call_3","content":"c"}
            ]
            """,
            body["messages"]
        );
    }

    // What each server wants to see again of its own message, and what it would refuse.
    [Theory]
    [InlineData(
        "deepseek",
        ConstructedFixtures.F_DS_1,
        """{"role":"assistant","content":"9.8 is larger.","reasoning_content":"Compare 9.80 and 9.11."}"""
    )]
    [InlineData("openai", ConstructedFixtures.F_DS_1, """{"role":"assistant","content":"9.8 is larger."}""")]
    [InlineData(
        "openrouter",
        OfficialFixtures.F_OR_2,
        """{"role":"assistant","content":"Based on my analysis, I recommend the following approach...","reasoning_details":[{"type":"reasoning.summary","summary":"Analyzed the problem by breaking it into components","id":"reasoning-summary-1","index":0},{"type":"reasoning.text","text":"Let me work through this systematically:\n1. First consideration...\n2. Second consideration...","signature":null,"id":"reasoning-text-1","index":1}]}"""
    )]
    [InlineData(
        "vllm",
        """{"choices":[{"message":{"role":"assistant","content":null,"refusal":null,"annotations":null,"tool_calls":[],"reasoning":"Hm."},"finish_reason":"length"}]}""",
        """{"role":"assistant","content":"","reasoning":"Hm."}"""
    )]
    public void Its_own_message_goes_back_to_a_server_as_it_was_received(string server, string response, string expected)
    {
        var answer = Read(Server(server), response).Message!;

        var body = Write(Server(server), null, false, "m", ChatMessage.User("a"), answer, ChatMessage.User("b")).Body!;

        AssertJson(expected, body["messages"]![1]);
        Assert.Equal($"openai-chat:{server}", answer.Native!.Format);
    }

    [Fact]
    public void Another_server_gets_the_parts_and_not_the_message_of_the_first()
    {
        var answer = Read(CompatibleServer.DeepSeek, ConstructedFixtures.F_DS_1).Message!;

        var body = Write(CompatibleServer.Vllm, null, false, "m", ChatMessage.User("a"), answer, ChatMessage.User("b")).Body!;

        AssertJson("""{"role":"assistant","content":"9.8 is larger."}""", body["messages"]![1]);
    }

    private static IEnumerable<ChatMessage> Turn(string id, ToolOutput output) =>
        [
            new ChatMessage(ChatRole.Assistant, [new ToolCallPart(id, "f", "{}")]),
            ChatMessage.ToolResults(new ToolResultPart(id, "f", output)),
        ];

    private static CompatibleServer Server(string name) =>
        name.Contains(':', StringComparison.Ordinal)
            ? CompatibleServer.At($"http://{name}/v1")
            : Servers.Single(s => s.Name == name);

    private static readonly CompatibleServer[] Servers =
    [
        CompatibleServer.OpenAi,
        CompatibleServer.OpenRouter,
        CompatibleServer.DeepSeek,
        CompatibleServer.Groq,
        CompatibleServer.Mistral,
        CompatibleServer.Vllm,
        CompatibleServer.LmStudio,
        CompatibleServer.LlamaCpp,
    ];

    private static ChatResponse Read(CompatibleServer server, string response) =>
        new ChatCompletionsCodec(server, new ErrorReader("")).Read(JsonText.Parse(response));

    private static ChatRequest Request(ChatOptions? options, params ChatMessage[] messages) =>
        new() { Messages = messages, Options = options };

    private static WriteResult Write(CompatibleServer server, ChatOptions? options, bool stream) =>
        Write(server, options, stream, "m", ChatMessage.User("Hello?"));

    private static WriteResult Write(
        CompatibleServer server,
        ChatOptions? options,
        bool stream,
        string model,
        params ChatMessage[] messages
    ) => new ChatCompletionsCodec(server, new ErrorReader("")).Write(Request(options, messages), model, stream);

    private static JsonObject Body(CompatibleServer server, ChatOptions? options, bool stream, params ChatMessage[] messages)
    {
        var written = Write(server, options, stream, "gpt-6-luna", messages.Length > 0 ? messages : [ChatMessage.User("Hello?")]);
        Assert.Null(written.Error);
        Assert.Equal("chat/completions", written.Path);
        return written.Body!;
    }

    private static ChatTool Free(string name) =>
        new(name, "", Json("""{"type":"object"}"""), (_, _) => throw new NotSupportedException());

    private static JsonObject Options(JsonObject body)
    {
        var options = body.DeepClone().AsObject();
        options.Remove("model");
        options.Remove("messages");
        return options;
    }

    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static void AssertJson(string expected, JsonNode? actual) =>
        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expected), actual),
            $"Got {(actual is null ? "null" : JsonBody.ToText(actual))}"
        );
}
