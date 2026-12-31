using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.Ollama.OllamaTest;

namespace Darkraise.Tests.Llm.Ollama;

public sealed class OllamaWriteTests
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgo=");

    [Fact]
    public async Task A_structured_request_is_that_of_the_documentation_with_the_schema_in_the_instructions_too()
    {
        var expected = JsonNode.Parse(OllamaDocFixtures.F_OLL_1_REQUEST)!;
        var schema = expected["format"]!.DeepClone().AsObject();
        var question = expected["messages"]![0]!["content"]!.GetValue<string>();
        expected["stream"] = true;
        expected["truncate"] = false;
        expected["shift"] = false;
        expected["messages"]!
            .AsArray()
            .Insert(
                0,
                new JsonObject
                {
                    ["role"] = "system",
                    ["content"] =
                        "Be brief.\n\nAnswer with one JSON value that fits this JSON Schema, and with nothing else:\n"
                        + schema.ToJsonString(),
                }
            );
        var options = new ChatOptions
        {
            Model = "llama3.1",
            System = "Be brief.",
            Temperature = 0,
            OutputFormat = new("person", schema),
        };

        var (body, response) = await SendAsync(Request(options, ChatMessage.User(question)));

        AssertJson(expected.ToJsonString(), body);
        Assert.Empty(response.Warnings);
    }

    [Theory]
    [InlineData("https://ollama.com/api", false)]
    [InlineData("http://192.168.0.7:11434/api", true)]
    public async Task The_cloud_gets_the_schema_in_the_instructions_alone(string address, bool hasFormat)
    {
        var options = new ChatOptions { OutputFormat = new("any", new JsonObject { ["type"] = "object" }) };

        var (body, _) = await SendAsync(Request(options), settings => settings.BaseUrl = new Uri(address));

        Assert.Equal(hasFormat, body.ContainsKey("format"));
        Assert.EndsWith("""{"type":"object"}""", body["messages"]![0]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_conversation_with_a_tool_is_that_of_the_documentation()
    {
        var expected = JsonNode.Parse(OllamaDocFixtures.F_OLL_2_REQUEST)!;
        expected["stream"] = true;
        expected["truncate"] = false;
        expected["shift"] = false;
        var native = expected["messages"]![1]!;
        var function = expected["tools"]![0]!["function"]!;
        var tool = new ChatTool(
            "get_weather",
            function["description"]!.GetValue<string>(),
            function["parameters"]!.DeepClone().AsObject(),
            (_, _) => Task.FromResult(ToolOutput.FromText(""))
        );
        var answer = new JsonObject { ["message"] = native.DeepClone(), ["done"] = true };
        var server = new ScriptedProvider().Answer(200, answer.ToJsonString()).Lines(OllamaDocFixtures.F_OLL_S1);
        using var client = Client(server, options => options.Model = "llama3.2");
        var question = ChatMessage.User("what is the weather in Toronto?");
        var options = new ChatOptions { Tools = [tool] };

        var called = await client.CompleteAsync(Request(options, question));
        var result = new ToolResultPart(
            called.ToolCalls[0].Id,
            called.ToolCalls[0].Name,
            ToolOutput.FromText("11 degrees celsius")
        );
        await client.CompleteAsync(Request(options, question, called.Message!, ChatMessage.ToolResults(result)));

        AssertJson(expected.ToJsonString(), JsonNode.Parse(server.Sent[1].Body!));
    }

    public static TheoryData<ChatOptions, string> Options =>
        new()
        {
            {
                new() { Model = "gemma4" },
                """{"model":"gemma4"}"""
            },
            {
                new() { MaxOutputTokens = 100 },
                """{"options":{"num_predict":100}}"""
            },
            {
                new()
                {
                    Temperature = 0.5,
                    TopP = 0.9,
                    TopK = 40,
                    MinP = 0.05,
                    RepetitionPenalty = 1.1,
                    Seed = 7,
                    StopSequences = ["\n\n", "END"],
                },
                """{"options":{"temperature":0.5,"top_p":0.9,"top_k":40,"min_p":0.05,"repeat_penalty":1.1,"seed":7,"stop":["\n\n","END"]}}"""
            },
            {
                new() { Reasoning = ReasoningEffort.None },
                """{"think":false}"""
            },
            {
                new() { Reasoning = ReasoningEffort.Low },
                """{"think":"low"}"""
            },
            {
                new() { Reasoning = ReasoningEffort.Medium },
                """{"think":"medium"}"""
            },
            {
                new() { Reasoning = ReasoningEffort.High },
                """{"think":"high"}"""
            },
            {
                new() { Reasoning = ReasoningEffort.Maximum },
                """{"think":"max"}"""
            },
            {
                new()
                {
                    ShowReasoning = true,
                    PromptCache = PromptCache.Brief,
                    ParallelToolCalls = true,
                    ToolChoice = ChatToolChoice.Auto,
                    System = " ",
                },
                "{}"
            },
            {
                new() { Tools = [Look()], ToolChoice = ChatToolChoice.None },
                "{}"
            },
            {
                new()
                {
                    Seed = 7,
                    ExtraBody = new()
                    {
                        ["truncate"] = true,
                        ["options"] = new JsonObject { ["num_gpu"] = 0 },
                    },
                },
                """{"truncate":true,"options":{"seed":7,"num_gpu":0}}"""
            },
        };

    [Theory]
    [MemberData(nameof(Options))]
    public async Task An_option_has_its_place_in_the_body(ChatOptions options, string added)
    {
        var (body, response) = await SendAsync(Request(options));

        AssertBody(added, body);
        Assert.Empty(response.Warnings);
    }

    public static TheoryData<ChatOptions, string, string> Dropped =>
        new()
        {
            {
                new() { Reasoning = ReasoningEffort.Minimal },
                """{"think":"low"}""",
                "Reasoning"
            },
            {
                new() { Reasoning = ReasoningEffort.ExtraHigh },
                """{"think":"high"}""",
                "Reasoning"
            },
            {
                new() { ParallelToolCalls = false },
                "{}",
                "ParallelToolCalls"
            },
            {
                new() { PromptCache = PromptCache.Extended },
                "{}",
                "PromptCache"
            },
        };

    [Theory]
    [MemberData(nameof(Dropped))]
    public async Task What_only_tunes_and_has_no_place_is_named_in_a_warning(ChatOptions options, string added, string name)
    {
        var (body, response) = await SendAsync(Request(options));

        AssertBody(added, body);
        Assert.StartsWith(name + " is ", Assert.Single(response.Warnings));
    }

    [Theory]
    [InlineData(300, "300")]
    [InlineData(0.5, "0.5")]
    [InlineData(0, "0")]
    [InlineData(-0.001, "-1")]
    [InlineData(1e10, "2147483647")]
    public async Task The_settings_of_the_client_stand_beside_the_options_of_the_request(double seconds, string written)
    {
        var (body, _) = await SendAsync(Request(new ChatOptions { TopK = 40 }), settings =>
        {
            settings.ContextLength = 16384;
            settings.KeepAlive = TimeSpan.FromSeconds(seconds);
        });

        AssertBody($$$"""{"keep_alive":{{{written}}},"options":{"num_ctx":16384,"top_k":40}}""", body);
    }

    [Fact]
    public async Task Pictures_stand_beside_the_text()
    {
        var messages = await SendMessagesAsync(
            ChatMessage.User(
                new TextPart("What is "),
                new FilePart(Png, "IMAGE/PNG"),
                new FilePart(new byte[] { 0xFF, 0xD8 }, "image/jpeg"),
                new TextPart("this?")
            )
        );

        AssertJson("""[{"role":"user","content":"What is this?","images":["iVBORw0KGgo=","/9g="]}]""", messages);
    }

    [Fact]
    public async Task The_name_of_a_picture_is_named_in_a_warning_once()
    {
        var picture = new FilePart(Png, "image/png") { FileName = "a.png" };

        var (_, response) = await SendAsync(Request(null, ChatMessage.User(picture, picture)));

        Assert.Single(response.Warnings);
    }

    public static TheoryData<ChatPart, string> Unsupported =>
        new()
        {
            { new FilePart("%PDF-1.7"u8.ToArray(), "application/pdf"), "application/pdf" },
            { new FilePart(new Uri("https://example.com/ant.jpg"), "image/jpeg"), "fetches no pictures" },
            { new ProviderPart(new ProviderContent("gemini", JsonText.Parse("""{"type":"text"}"""))), "gemini" },
            { new ProviderPart(new ProviderContent("ollama", JsonText.Parse("[1]"))), "ollama" },
        };

    [Theory]
    [MemberData(nameof(Unsupported))]
    public async Task What_would_change_the_meaning_and_has_no_place_is_not_sent(ChatPart part, string named)
    {
        var server = new ScriptedProvider();
        using var client = Client(server);
        var call = new ChatMessage(ChatRole.Assistant, [new ToolCallPart("a", "look", "")]);
        var inResult = ChatMessage.ToolResults(new ToolResultPart("a", "look", new ToolOutput([part])));

        foreach (
            var request in new[] { Request(null, ChatMessage.User(part)), Request(null, ChatMessage.User("?"), call, inResult) }
        )
        {
            var error = (await client.CompleteAsync(request)).Error!;
            Assert.Equal(LlmErrorKind.Unsupported, error.Kind);
            Assert.Contains(named, error.Message);
        }

        Assert.Empty(server.Sent);
    }

    [Fact]
    public async Task A_tool_cannot_be_forced()
    {
        var server = new ScriptedProvider();
        using var client = Client(server);

        foreach (var choice in new[] { ChatToolChoice.Required, ChatToolChoice.ForTool("look") })
        {
            var response = await client.CompleteAsync(Request(new ChatOptions { Tools = [Look()], ToolChoice = choice }));
            Assert.Equal(LlmErrorKind.Unsupported, response.Error?.Kind);
        }

        Assert.Empty(server.Sent);
    }

    [Fact]
    public async Task The_history_of_another_provider_is_sent_without_its_reasoning_and_with_ids_that_fit()
    {
        var messages = await SendMessagesAsync(
            ChatMessage.User("?"),
            new ChatMessage(
                ChatRole.Assistant,
                [
                    new ReasoningPart("Hm."),
                    new TextPart("I look."),
                    new ToolCallPart("functions.look:0", "look", """{"at":"Земля"}"""),
                    new ToolCallPart("b", "look", ""),
                ]
            )
            {
                Native = new ProviderContent("gemini", JsonText.Parse("""{"type":"thought","signature":"abc"}""")),
            },
            ChatMessage.ToolResults(
                Result("functions.look:0", new ToolOutput([new TextPart("Seen: "), new FilePart(Png, "image/png")])),
                Result("b", ToolOutput.FromError("The tool is busy."))
            )
        );

        AssertJson(
            """
            [
              {"role":"user","content":"?"},
              {"role":"assistant","content":"I look.","tool_calls":[
                {"id":"call_1","function":{"name":"look","arguments":{"at":"Земля"}}},
                {"id":"b","function":{"name":"look","arguments":{}}}
              ]},
              {"role":"tool","content":"Seen: ","images":["iVBORw0KGgo="],"tool_name":"look","tool_call_id":"call_1"},
              {"role":"tool","content":"Error: The tool is busy.","tool_name":"look","tool_call_id":"b"}
            ]
            """,
            messages
        );
    }

    [Theory]
    [InlineData("""{"a":""")]
    [InlineData("[1]")]
    [InlineData("""{"a":1,"a":2}""")]
    public async Task The_arguments_of_a_call_are_an_object_whatever_the_model_wrote(string arguments)
    {
        var messages = await SendMessagesAsync(
            ChatMessage.User("?"),
            new ChatMessage(ChatRole.Assistant, [new ToolCallPart("a", "look", arguments)]),
            ChatMessage.ToolResults(Result("a", ToolOutput.FromText("ok")))
        );

        AssertJson(
            new JsonObject { ["INVALID_JSON"] = arguments }.ToJsonString(),
            messages[1]!["tool_calls"]![0]!["function"]!["arguments"]
        );
    }

    // The second call has an id of the server's own; the first has only the one that the client made.
    [Fact]
    public async Task An_answer_goes_back_as_it_came_and_its_results_name_only_the_ids_of_the_server()
    {
        const string Message =
            """{"role":"assistant","content":"","thinking":"Two places.","tool_calls":[{"function":{"index":0,"name":"look","arguments":{"n":1.50}}},{"id":"call_v1x","function":{"index":1,"name":"look","arguments":{}}}],"mood":"good"}""";
        var server = new ScriptedProvider()
            .Answer(200, $$"""{"message":{{Message}},"done":true}""")
            .Lines(OllamaDocFixtures.F_OLL_S1);
        using var client = Client(server);
        var message = (await client.CompleteAsync(Request(null))).Message!;

        await client.CompleteAsync(
            Request(
                null,
                ChatMessage.User("?"),
                message,
                ChatMessage.ToolResults(
                    Result("call_1", ToolOutput.FromText("one")),
                    Result("call_v1x", ToolOutput.FromText("two"))
                )
            )
        );

        var sent = JsonText.Parse(server.Sent[1].Body!).GetProperty("messages");
        Assert.True(JsonElement.DeepEquals(JsonText.Parse(Message), sent[1]), sent[1].GetRawText());
        Assert.Null(JsonText.Member(sent[2], "tool_call_id"));
        Assert.Equal("call_v1x", JsonText.String(sent[3], "tool_call_id"));
    }

    [Fact]
    public async Task What_the_program_wrote_for_this_server_are_members_of_the_message()
    {
        var own = new ProviderPart(new ProviderContent("ollama", JsonText.Parse("""{"thinking":"Hm.","mood":"good"}""")));

        var messages = await SendMessagesAsync(ChatMessage.User(new TextPart("Hi"), own));

        AssertJson("""[{"role":"user","content":"Hi","thinking":"Hm.","mood":"good"}]""", messages);
    }

    private static ChatTool Look() =>
        new("look", "Looks.", new JsonObject { ["type"] = "object" }, (_, _) => Task.FromResult(ToolOutput.FromText("")));

    private static ToolResultPart Result(string id, ToolOutput output) => new(id, "look", output);

    // The body of the shortest request with some members added or replaced.
    private static void AssertBody(string added, JsonObject body)
    {
        var expected = JsonNode
            .Parse(
                $$"""{"model":"{{Model}}","stream":true,"truncate":false,"shift":false,"messages":[{"role":"user","content":"Say hello."}]}"""
            )!
            .AsObject();
        foreach (var (name, value) in JsonNode.Parse(added)!.AsObject())
            expected[name] = value?.DeepClone();
        AssertJson(expected.ToJsonString(), body);
    }
}
