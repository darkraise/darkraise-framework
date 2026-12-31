using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Gemini;
using Darkraise.Llm.Http;

namespace Darkraise.Tests.Llm.Gemini;

public sealed class GeminiWriteTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47];

    [Fact]
    public void The_smallest_request_asks_not_to_be_stored_and_sends_no_default()
    {
        var call = Write([ChatMessage.User("Hello")]);

        Assert.Equal("interactions", call.Path);
        Assert.Empty(call.Warnings);
        Assert.Equal(
            """{"model":"gemini-helium","input":[{"type":"user_input","content":[{"type":"text","text":"Hello"}]}],"store":false,"stream":true}""",
            JsonBody.ToText(call.Body!)
        );
        Assert.False(
            new InteractionsCodec(new ErrorReader(""))
                .Write(new ChatRequest { Messages = [ChatMessage.User("Hello")] }, "gemini-helium", stream: false)
                .Body!.ContainsKey("stream")
        );
    }

    [Fact]
    public void A_conversation_is_written_as_the_documentation_shows_it()
    {
        var input = Input(
            ChatMessage.User("Hello!"),
            ChatMessage.Assistant("Hi there! How can I help you today?"),
            ChatMessage.User("What is the capital of France?")
        );

        AssertJson(JsonNode.Parse(GeminiDocFixtures.G02)!["input"], input);
    }

    [Fact]
    public void Each_option_has_its_member()
    {
        AssertWritten(new() { System = "Be brief." }, """{"system_instruction":"Be brief."}""");
        AssertWritten(new() { MaxOutputTokens = 100 }, """{"generation_config":{"max_output_tokens":100}}""");
        AssertWritten(new() { StopSequences = ["END", "."] }, """{"generation_config":{"stop_sequences":["END","."]}}""");
        AssertWritten(new() { Seed = 7 }, """{"generation_config":{"seed":7}}""");
        AssertWritten(new() { ShowReasoning = true }, """{"generation_config":{"thinking_summaries":"auto"}}""");
        AssertWritten(new() { ParallelToolCalls = true }, "{}");
        AssertWritten(new() { PromptCache = PromptCache.Brief }, "{}");
        AssertWritten(new() { ToolChoice = ChatToolChoice.None }, "{}");
        AssertWritten(new() { ToolChoice = ChatToolChoice.Required }, """{"generation_config":{"tool_choice":"any"}}""");
    }

    public static TheoryData<ChatToolChoice, string> ToolChoices =>
        new()
        {
            { ChatToolChoice.Auto, "\"auto\"" },
            { ChatToolChoice.None, "\"none\"" },
            { ChatToolChoice.Required, "\"any\"" },
            { ChatToolChoice.ForTool("get_weather"), """{"allowed_tools":{"mode":"any","tools":["get_weather"]}}""" },
        };

    [Theory]
    [MemberData(nameof(ToolChoices))]
    public void The_choice_of_a_tool_goes_with_the_tools(ChatToolChoice choice, string expected)
    {
        var tool = new ChatTool("get_weather", "", new() { ["type"] = "object" }, (_, _) => throw new NotSupportedException());

        var body = Write([ChatMessage.User("Hello")], new() { Tools = [tool], ToolChoice = choice }).Body!;

        Assert.Equal(expected, JsonBody.ToText(body["generation_config"]!["tool_choice"]!));
    }

    [Theory]
    [InlineData(ReasoningEffort.None, "minimal", "Reasoning")]
    [InlineData(ReasoningEffort.Minimal, "minimal", null)]
    [InlineData(ReasoningEffort.Low, "low", null)]
    [InlineData(ReasoningEffort.Medium, "medium", null)]
    [InlineData(ReasoningEffort.High, "high", null)]
    [InlineData(ReasoningEffort.ExtraHigh, "xhigh", null)]
    [InlineData(ReasoningEffort.Maximum, "xhigh", "Reasoning")]
    public void Each_level_of_reasoning_has_its_word(ReasoningEffort effort, string word, string? warned)
    {
        var call = Write([ChatMessage.User("Hello")], new() { Reasoning = effort });

        Assert.Equal(word, call.Body!["generation_config"]!["thinking_level"]!.GetValue<string>());
        Assert.Equal(warned, call.Warnings.SingleOrDefault()?.Split(' ')[0]);
    }

    [Fact]
    public void Options_without_a_place_are_named_and_not_sent()
    {
        var call = Write(
            [ChatMessage.User("Hello")],
            new()
            {
                Temperature = 0.5,
                TopP = 0.9,
                TopK = 1,
                MinP = 0.1,
                RepetitionPenalty = 1.1,
                ParallelToolCalls = false,
                PromptCache = PromptCache.Extended,
            }
        );

        Assert.Equal(
            ["Temperature", "TopP", "TopK", "MinP", "RepetitionPenalty", "ParallelToolCalls", "PromptCache"],
            call.Warnings.Select(warning => warning.Split(' ')[0])
        );
        Assert.Equal(["model", "input", "store", "stream"], call.Body!.Select(member => member.Key));
    }

    [Fact]
    public void A_tool_and_a_schema_are_written_as_the_documentation_shows_them()
    {
        var tools = JsonNode.Parse(GeminiDocFixtures.G07)!["tools"]!;
        var format = JsonNode.Parse(GeminiComposedFixtures.G06)!["response_format"]!;
        var tool = new ChatTool(
            "get_weather",
            "Get the current weather in a given location",
            tools[0]!["parameters"]!.DeepClone().AsObject(),
            (_, _) => Task.FromResult(ToolOutput.FromText(""))
        );

        var body = Write(
            [ChatMessage.User("What is the weather like in Boston, MA?")],
            new() { Tools = [tool], OutputFormat = new("Contact", format["schema"]!.DeepClone().AsObject()) }
        ).Body!;

        AssertJson(tools, body["tools"]);
        AssertJson(format, body["response_format"]);
        Assert.Null(tool.InputSchema.Parent);
    }

    [Fact]
    public void Files_go_as_data_or_as_an_address()
    {
        var documented = JsonNode.Parse(GeminiComposedFixtures.G05)!["input"]!;
        AssertJson(
            documented,
            Input(
                ChatMessage.User(
                    new FilePart("RIFF"u8.ToArray(), "audio/wav"),
                    new FilePart(new Uri("https://generativelanguage.googleapis.com/v1beta/files/abc123"), "application/pdf"),
                    new TextPart("Compare the recording with the document.")
                )
            )
        );
        AssertJson(
            JsonNode.Parse(
                """[{"type":"user_input","content":[{"type":"image","mime_type":"image/png","data":"iVBORw=="},{"type":"video","mime_type":"Video/mp4","uri":"https://example.com/a%20b.mp4"},{"type":"document","mime_type":"text/csv","data":"iVBORw=="},{"type":"document","uri":"files/1"}]}]"""
            ),
            Input(
                ChatMessage.User(
                    new FilePart(Png, "image/png"),
                    new FilePart(new Uri("https://example.com/a b.mp4"), "Video/mp4"),
                    new FilePart(Png, "text/csv"),
                    new ProviderPart(new("gemini", JsonText.Parse("""{"type":"document","uri":"files/1"}""")))
                )
            )
        );
    }

    [Fact]
    public void The_name_of_a_file_is_not_dropped_in_silence()
    {
        var file = new FilePart(Png, "image/png") { FileName = "a.png" };

        Assert.StartsWith("The name of a file is not sent", Assert.Single(Write([ChatMessage.User(file, file)]).Warnings));
    }

    [Fact]
    public void The_steps_of_the_model_go_back_unchanged_before_their_results()
    {
        var documented = JsonNode.Parse(GeminiComposedFixtures.G09)!["input"]!.AsArray();
        var steps = new JsonArray([.. documented.Skip(1).Take(3).Select(step => step!.DeepClone())]);
        var answer = Read($$"""{"status":"requires_action","steps":{{steps.ToJsonString()}}}""");

        var input = Input(
            ChatMessage.User("Weather in Paris and London?"),
            answer.Message!,
            ChatMessage.ToolResults(
                new ToolResultPart("call_1", "get_weather", ToolOutput.FromText("15 degrees")),
                new ToolResultPart("call_2", "get_weather", ToolOutput.FromError("timeout"))
            )
        );

        Assert.Equal(["call_1", "call_2"], answer.ToolCalls.Select(call => call.Id));
        AssertJson(new JsonArray([.. documented.Skip(1).Select(step => step!.DeepClone())]), WithoutFirst(input));
    }

    [Fact]
    public void Every_step_of_an_answer_goes_back_also_an_unknown_one_but_not_the_question()
    {
        var steps = JsonNode.Parse(GeminiComposedFixtures.TurnResponse)!["steps"]!.AsArray();
        var repeated = steps.DeepClone().AsArray();
        repeated.Insert(0, JsonNode.Parse("""{"type":"user_input","content":[{"type":"text","text":"Weather?"}]}"""));
        var answer = Read($$"""{"status":"requires_action","steps":{{repeated.ToJsonString()}}}""");

        var input = Input(
            ChatMessage.User("Weather?"),
            answer.Message!,
            ChatMessage.ToolResults([
                .. answer.ToolCalls.Select(call => new ToolResultPart(call.Id, call.Name, ToolOutput.FromText("7"))),
            ])
        );

        Assert.Equal(steps.Count + 3, input.Count);
        AssertJson(steps, new JsonArray([.. input.Skip(1).Take(steps.Count).Select(step => step!.DeepClone())]));
    }

    [Fact]
    public void A_message_of_another_provider_is_written_from_its_parts_with_ids_that_fit()
    {
        var answer = new ChatMessage(
            ChatRole.Assistant,
            [
                new ReasoningPart("Hm."),
                new TextPart("I "),
                new TextPart("look."),
                new ToolCallPart("functions.find:0", "find", """{"term":"рейнджер"}"""),
                new TextPart(""),
                new ToolCallPart("call_1", "find", ""),
                new ToolCallPart("c", "find", "[1"),
                new ProviderPart(new("gemini", JsonText.Parse("""{"type":"url_context_call","id":"u"}"""))),
            ]
        )
        {
            Native = new ProviderContent("anthropic", JsonText.Parse("""[{"type":"thinking","signature":"s"}]""")),
        };

        var written = Input(
            ChatMessage.User("Who?"),
            answer,
            ChatMessage.ToolResults(
                new ToolResultPart("functions.find:0", "find", ToolOutput.FromText("ranger")),
                new ToolResultPart("call_1", "find", new([new TextPart("Seen:"), new FilePart(Png, "image/png")])),
                new ToolResultPart("c", "find", new([]))
            ),
            ChatMessage.Assistant(""),
            ChatMessage.User("Thanks.")
        );

        Assert.Equal(
            """[{"type":"user_input","content":[{"type":"text","text":"Who?"}]},{"type":"model_output","content":[{"type":"text","text":"I "},{"type":"text","text":"look."}]},{"type":"function_call","id":"call_2","name":"find","arguments":{"term":"рейнджер"}},{"type":"function_call","id":"call_1","name":"find","arguments":{}},{"type":"function_call","id":"c","name":"find","arguments":{"INVALID_JSON":"[1"}},{"type":"url_context_call","id":"u"},{"type":"function_result","call_id":"call_2","name":"find","result":[{"type":"text","text":"ranger"}]},{"type":"function_result","call_id":"call_1","name":"find","result":[{"type":"text","text":"Seen:"},{"type":"image","mime_type":"image/png","data":"iVBORw=="}]},{"type":"function_result","call_id":"c","name":"find","result":[]},{"type":"user_input","content":[{"type":"text","text":"Thanks."}]}]""",
            JsonBody.ToText(written)
        );
    }

    [Fact]
    public void What_would_change_the_meaning_is_refused()
    {
        var foreign = new ProviderPart(new("anthropic", JsonText.Parse("{}")));
        var hello = ChatMessage.User("Hello");

        AssertRefused("'anthropic'", ChatMessage.User(foreign));
        AssertRefused("'anthropic'", hello, new(ChatRole.Assistant, [foreign]), hello);
        AssertRefused("not absolute", ChatMessage.User(new FilePart(new Uri("a.png", UriKind.Relative), "image/png")));
        AssertRefused(
            "inside a tool result",
            hello,
            new(ChatRole.Assistant, [new ToolCallPart("c", "find", "{}")]),
            ChatMessage.ToolResults(new ToolResultPart("c", "find", new([new ToolCallPart("d", "find", "{}")])))
        );
    }

    private static WriteResult Write(IReadOnlyList<ChatMessage> messages, ChatOptions? options = null) =>
        new InteractionsCodec(new ErrorReader("")).Write(
            new ChatRequest { Messages = messages, Options = options },
            "gemini-helium",
            stream: true
        );

    private static ChatResponse Read(string body) => new InteractionsCodec(new ErrorReader("")).Read(JsonText.Parse(body));

    private static JsonArray Input(params ChatMessage[] messages)
    {
        var call = Write(messages);
        Assert.Null(call.Error);
        Assert.Empty(call.Warnings);
        return JsonNode.Parse(JsonBody.Write(call.Body!))!["input"]!.DeepClone().AsArray();
    }

    private static JsonArray WithoutFirst(JsonArray steps)
    {
        steps.RemoveAt(0);
        return steps;
    }

    private static void AssertWritten(ChatOptions options, string members)
    {
        var call = Write([ChatMessage.User("Hello")], options);

        Assert.Empty(call.Warnings);
        foreach (var name in Write([ChatMessage.User("Hello")]).Body!.Select(member => member.Key))
            call.Body!.Remove(name);
        Assert.Equal(members, JsonBody.ToText(call.Body!));
    }

    private static void AssertRefused(string words, params ChatMessage[] messages)
    {
        var call = Write(messages);

        Assert.Equal(LlmErrorKind.Unsupported, call.Error?.Kind);
        Assert.Contains(words, call.Error!.Message);
        Assert.Null(call.Body);
    }

    // Whatever the order of the members.
    private static void AssertJson(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected {expected}\nbut got  {actual}");
}
