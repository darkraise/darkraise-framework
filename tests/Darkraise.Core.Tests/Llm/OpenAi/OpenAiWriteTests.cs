using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Http;
using Darkraise.Llm.OpenAi;

namespace Darkraise.Tests.Llm.OpenAi;

public sealed class OpenAiWriteTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47];

    [Fact]
    public void The_smallest_request_asks_not_to_be_stored_and_sends_no_default()
    {
        var call = Write([ChatMessage.User("Hello")]);

        Assert.Equal("responses", call.Path);
        Assert.Empty(call.Warnings);
        Assert.Equal(
            """{"model":"gpt-6.2-sol","input":[{"role":"user","content":[{"type":"input_text","text":"Hello"}]}],"store":false,"include":["reasoning.encrypted_content"],"stream":true}""",
            JsonBody.ToText(call.Body!)
        );
        Assert.False(
            new ResponsesCodec(new ErrorReader(""))
                .Write(new ChatRequest { Messages = [ChatMessage.User("Hello")] }, "gpt-6.2-sol", stream: false)
                .Body!.ContainsKey("stream")
        );
    }

    [Fact]
    public void Each_option_has_its_member()
    {
        AssertWritten(new() { System = "Be brief." }, """{"instructions":"Be brief."}""");
        AssertWritten(new() { MaxOutputTokens = 100 }, """{"max_output_tokens":100}""");
        AssertWritten(new() { Temperature = 0.5, TopP = 0.9 }, """{"temperature":0.5,"top_p":0.9}""");
        AssertWritten(new() { ShowReasoning = true }, """{"reasoning":{"summary":"auto"}}""");
        AssertWritten(new() { PromptCache = PromptCache.Brief }, "{}");
        AssertWritten(new() { PromptCache = PromptCache.Extended }, """{"prompt_cache_options":{"ttl":"12h"}}""");
    }

    public static TheoryData<ChatToolChoice, string> ToolChoices =>
        new()
        {
            { ChatToolChoice.Auto, "\"auto\"" },
            { ChatToolChoice.None, "\"none\"" },
            { ChatToolChoice.Required, "\"required\"" },
            { ChatToolChoice.ForTool("get_current_weather"), """{"type":"function","name":"get_current_weather"}""" },
        };

    [Theory]
    [MemberData(nameof(ToolChoices))]
    public void The_choice_of_a_tool_goes_with_the_tools(ChatToolChoice choice, string expected)
    {
        var options = new ChatOptions
        {
            Tools = [OpenAiEndToEndTests.WeatherTool()],
            ToolChoice = choice,
            ParallelToolCalls = false,
        };

        var body = Write([ChatMessage.User("Hello")], options).Body!;

        Assert.Equal(expected, JsonBody.ToText(body["tool_choice"]!));
        Assert.False(body["parallel_tool_calls"]!.GetValue<bool>());
    }

    [Fact]
    public void Without_tools_nothing_is_said_of_their_choice()
    {
        AssertWritten(new() { ToolChoice = ChatToolChoice.Auto, ParallelToolCalls = false }, "{}");
        AssertWritten(new() { ToolChoice = ChatToolChoice.Required }, """{"tool_choice":"required"}""");
    }

    [Theory]
    [InlineData(ReasoningEffort.None, "none")]
    [InlineData(ReasoningEffort.Minimal, "minimal")]
    [InlineData(ReasoningEffort.Low, "low")]
    [InlineData(ReasoningEffort.Medium, "medium")]
    [InlineData(ReasoningEffort.High, "high")]
    [InlineData(ReasoningEffort.ExtraHigh, "xhigh")]
    [InlineData(ReasoningEffort.Maximum, "max")]
    public void Each_level_of_reasoning_has_its_word(ReasoningEffort effort, string word)
    {
        AssertWritten(new() { Reasoning = effort }, $$$"""{"reasoning":{"effort":"{{{word}}}"}}""");
        AssertWritten(
            new() { Reasoning = effort, ShowReasoning = true },
            $$$"""{"reasoning":{"effort":"{{{word}}}","summary":"auto"}}"""
        );
    }

    [Fact]
    public void Options_without_a_place_are_named_and_not_sent()
    {
        var call = Write(
            [ChatMessage.User("Hello")],
            new()
            {
                TopK = 1,
                MinP = 0.1,
                RepetitionPenalty = 1.1,
                Seed = 7,
            }
        );

        Assert.Equal(["TopK", "MinP", "RepetitionPenalty", "Seed"], call.Warnings.Select(warning => warning.Split(' ')[0]));
        Assert.Equal(["model", "input", "store", "include", "stream"], call.Body!.Select(member => member.Key));
    }

    [Fact]
    public void A_tool_is_written_flat_and_says_whether_it_is_strict()
    {
        var documented = JsonNode.Parse(OpenAiDocFixtures.F_RESP_4_Request)!["tools"]![0]!.AsObject();
        var tool = new ChatTool(
            "get_current_weather",
            "Get the current weather in a given location",
            documented["parameters"]!.DeepClone().AsObject(),
            (_, _) => Task.FromResult(ToolOutput.FromText(""))
        );
        documented["strict"] = false;

        var written = Write([ChatMessage.User("Hello")], new() { Tools = [tool, OpenAiEndToEndTests.WeatherTool()] }).Body![
            "tools"
        ]!;

        Assert.True(JsonNode.DeepEquals(documented, written[0]));
        Assert.True(written[1]!["strict"]!.GetValue<bool>());
    }

    [Fact]
    public void A_schema_is_written_as_the_strict_format_of_the_text()
    {
        var documented = JsonNode.Parse(OpenAiComposedFixtures.F_RESP_5)!["text"]!;
        var format = new ChatOutputFormat("proofread", documented["format"]!["schema"]!.DeepClone().AsObject());

        var body = Write([ChatMessage.User("She go to school.")], new() { OutputFormat = format }).Body!;

        Assert.True(JsonNode.DeepEquals(documented, body["text"]));
        Assert.Null(format.Schema.Parent);
    }

    [Fact]
    public void Files_go_as_data_or_as_an_address()
    {
        var written = Input(
            ChatMessage.User(
                new TextPart("Look:"),
                new FilePart(Png, "image/png"),
                new FilePart(new Uri("https://example.com/a b.jpg"), "image/jpeg"),
                new FilePart(Png, "application/pdf"),
                new FilePart(Png, "text/plain; charset=utf-8"),
                new FilePart(Png, "application/vnd.ms-excel") { FileName = "книга.xls" },
                new FilePart(Png, "application/x-7z"),
                new FilePart(new Uri("https://example.com/a.pdf"), "application/pdf"),
                new ProviderPart(new("openai", JsonText.Parse("""{"type":"input_file","file_id":"file-1"}""")))
            )
        );

        Assert.Equal(
            """[{"role":"user","content":[{"type":"input_text","text":"Look:"},{"type":"input_image","image_url":"data:image/png;base64,iVBORw=="},{"type":"input_image","image_url":"https://example.com/a%20b.jpg"},{"type":"input_file","file_data":"data:application/pdf;base64,iVBORw==","filename":"file.pdf"},{"type":"input_file","file_data":"data:text/plain; charset=utf-8;base64,iVBORw==","filename":"file.txt"},{"type":"input_file","file_data":"data:application/vnd.ms-excel;base64,iVBORw==","filename":"книга.xls"},{"type":"input_file","file_data":"data:application/x-7z;base64,iVBORw==","filename":"file"},{"type":"input_file","file_url":"https://example.com/a.pdf"},{"type":"input_file","file_id":"file-1"}]}]""",
            written
        );
    }

    [Fact]
    public void The_name_of_a_picture_is_not_dropped_in_silence()
    {
        var picture = new FilePart(Png, "image/png") { FileName = "a.png" };

        var call = Write([ChatMessage.User(picture, picture)]);

        Assert.StartsWith("The name of a picture was not sent", Assert.Single(call.Warnings));
    }

    [Fact]
    public void A_message_of_another_provider_is_written_from_its_parts_with_ids_that_fit()
    {
        var other = new ProviderContent("anthropic", JsonText.Parse("""[{"type":"thinking","signature":"s"}]"""));
        var answer = new ChatMessage(
            ChatRole.Assistant,
            [
                new ReasoningPart("Hm."),
                new TextPart("I "),
                new TextPart("look."),
                new ToolCallPart("functions.find:0", "find", """{"term":"рейнджер"}"""),
                new TextPart("And again."),
                new ToolCallPart("call_1", "find", "{}"),
            ]
        )
        {
            Native = other,
        };

        var written = Input(
            ChatMessage.User("Who?"),
            answer,
            ChatMessage.ToolResults(
                new ToolResultPart("functions.find:0", "find", ToolOutput.FromText("ranger")),
                new ToolResultPart("call_1", "find", ToolOutput.FromError("not found"))
            ),
            ChatMessage.Assistant("A ranger."),
            ChatMessage.User("Thanks.")
        );

        Assert.Equal(
            """[{"role":"user","content":[{"type":"input_text","text":"Who?"}]},{"role":"assistant","content":"I look."},{"type":"function_call","call_id":"call_2","name":"find","arguments":"{\"term\":\"рейнджер\"}"},{"role":"assistant","content":"And again."},{"type":"function_call","call_id":"call_1","name":"find","arguments":"{}"},{"type":"function_call_output","call_id":"call_2","output":"ranger"},{"type":"function_call_output","call_id":"call_1","output":"Error: not found"},{"role":"assistant","content":"A ranger."},{"role":"user","content":[{"type":"input_text","text":"Thanks."}]}]""",
            written
        );
    }

    [Fact]
    public void A_result_of_several_parts_is_a_list()
    {
        ToolOutput[] outputs =
        [
            new([]),
            new([new TextPart("Seen:"), new FilePart(Png, "image/png")]),
            new([new TextPart("Half:"), new FilePart(Png, "image/png")], IsError: true),
            new([], IsError: true),
        ];
        var calls = outputs.Select((_, i) => new ToolCallPart($"c{i}", "look", "{}")).ToArray();
        var call = Write([
            ChatMessage.User("Look."),
            new ChatMessage(ChatRole.Assistant, calls),
            ChatMessage.ToolResults([.. outputs.Select((output, i) => new ToolResultPart($"c{i}", "look", output))]),
        ]);

        Assert.Equal(
            """["",[{"type":"input_text","text":"Seen:"},{"type":"input_image","image_url":"data:image/png;base64,iVBORw=="}],[{"type":"input_text","text":"Error: Half:"},{"type":"input_image","image_url":"data:image/png;base64,iVBORw=="}],"Error: the tool failed."]""",
            JsonBody.ToText(
                new JsonArray([.. call.Body!["input"]!.AsArray().Skip(5).Select(item => item!["output"]!.DeepClone())])
            )
        );
    }

    [Fact]
    public void What_the_model_said_goes_back_unchanged_and_in_order()
    {
        var documented = JsonNode.Parse(OpenAiComposedFixtures.F_RESP_2)!["input"]!.AsArray();
        var items = new JsonArray(documented[1]!.DeepClone(), documented[2]!.DeepClone());
        var response = JsonText.Parse($$"""{"status":"completed","output":{{items.ToJsonString()}}}""");
        var answer = new ResponsesCodec(new ErrorReader("")).Read(response);

        var call = Assert.Single(answer.ToolCalls);
        var input = Write([
            ChatMessage.User("What is the weather like in Boston today?"),
            answer.Message!,
            ChatMessage.ToolResults(
                new ToolResultPart(call.Id, call.Name, ToolOutput.FromText("""{"temperature":7,"unit":"celsius"}"""))
            ),
        ]).Body!["input"]!;

        Assert.Equal(4, input.AsArray().Count);
        for (var i = 1; i < 4; i++)
            Assert.True(JsonNode.DeepEquals(documented[i], input[i]), $"Item {i}");
    }

    [Fact]
    public void Every_item_of_an_answer_goes_back_also_an_unknown_one()
    {
        var output = JsonText.Parse(OpenAiComposedFixtures.TurnResponse).GetProperty("output");
        var answer = new ResponsesCodec(new ErrorReader("")).Read(JsonText.Parse(OpenAiComposedFixtures.TurnResponse));

        var input = Write([
            ChatMessage.User("Weather?"),
            answer.Message!,
            ChatMessage.ToolResults([
                .. answer.ToolCalls.Select(call => new ToolResultPart(call.Id, call.Name, ToolOutput.FromText("7"))),
            ]),
        ]);
        var sent = JsonText.Parse(JsonBody.Write(input.Body!)).GetProperty("input").EnumerateArray().ToArray();

        Assert.True(output.EnumerateArray().SequenceEqual(sent[1..6], JsonElementComparer));
        Assert.Equal(["call_a", "call_b"], sent[6..].Select(item => JsonText.String(item, "call_id")));
    }

    [Fact]
    public void What_would_change_the_meaning_is_refused()
    {
        var foreign = new ProviderPart(new("gemini", JsonText.Parse("{}")));
        ChatMessage hello = ChatMessage.User("Hello");

        AssertRefused("stop sequences", [hello], new() { StopSequences = ["END"] });
        AssertRefused("'gemini'", [ChatMessage.User(foreign)]);
        AssertRefused("'gemini'", [hello, new(ChatRole.Assistant, [foreign]), hello]);
        AssertRefused("no file", [hello, new(ChatRole.Assistant, [new FilePart(Png, "image/png")]), hello]);
        AssertRefused("not absolute", [ChatMessage.User(new FilePart(new Uri("a.png", UriKind.Relative), "image/png"))]);
    }

    private static IEqualityComparer<JsonElement> JsonElementComparer { get; } =
        EqualityComparer<JsonElement>.Create(JsonElement.DeepEquals);

    private static WriteResult Write(IReadOnlyList<ChatMessage> messages, ChatOptions? options = null) =>
        new ResponsesCodec(new ErrorReader("")).Write(
            new ChatRequest { Messages = messages, Options = options },
            "gpt-6.2-sol",
            stream: true
        );

    private static string Input(params ChatMessage[] messages)
    {
        var call = Write(messages);
        Assert.Null(call.Error);
        return JsonBody.ToText(call.Body!["input"]!);
    }

    private static void AssertWritten(ChatOptions options, string members)
    {
        var call = Write([ChatMessage.User("Hello")], options);
        var plain = Write([ChatMessage.User("Hello")]).Body!;

        Assert.Empty(call.Warnings);
        foreach (var name in plain.Select(member => member.Key))
            call.Body!.Remove(name);
        Assert.Equal(members, JsonBody.ToText(call.Body!));
    }

    private static void AssertRefused(string words, IReadOnlyList<ChatMessage> messages, ChatOptions? options = null)
    {
        var call = Write(messages, options);

        Assert.Equal(LlmErrorKind.Unsupported, call.Error?.Kind);
        Assert.Contains(words, call.Error!.Message);
        Assert.Null(call.Body);
    }
}
