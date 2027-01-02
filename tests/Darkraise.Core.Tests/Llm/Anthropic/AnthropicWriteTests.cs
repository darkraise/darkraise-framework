using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Tests.Llm.Http;
using static Darkraise.Tests.Llm.Anthropic.AnthropicTest;

namespace Darkraise.Tests.Llm.Anthropic;

public sealed class AnthropicWriteTests
{
    private const string OldVersion = "2023-06-01";
    private const string WeatherSchema =
        """{"type":"object","properties":{"location":{"type":"string"},"unit":{"type":"string","enum":["celsius","fahrenheit"]}},"required":["location","unit"],"additionalProperties":false}""";

    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgo=");

    [Fact]
    public async Task A_short_request_is_that_of_the_documentation()
    {
        var request = Request(new ChatOptions { System = "Answer in one word.", MaxOutputTokens = 1024 });

        var (body, response) = await SendAsync(request);

        var expected = JsonNode.Parse(AnthropicComposedFixtures.A01)!;
        expected["stream"] = true;
        expected["messages"]![0]!["content"] = JsonNode.Parse("""[{"type":"text","text":"Say hello."}]""");
        AssertJson(expected.ToJsonString(), body);
        Assert.Empty(response.Warnings);
    }

    public static TheoryData<ChatOptions, string> Options =>
        new()
        {
            {
                new() { Model = "claude-haiku-5-5" },
                """{"model":"claude-haiku-5-5"}"""
            },
            {
                new() { StopSequences = ["\n\n", "END"] },
                """{"stop_sequences":["\n\n","END"]}"""
            },
            {
                new() { Reasoning = ReasoningEffort.None },
                """{"thinking":{"type":"disabled"}}"""
            },
            {
                new() { Reasoning = ReasoningEffort.None, ShowReasoning = true },
                """{"thinking":{"type":"disabled"}}"""
            },
            {
                new() { ShowReasoning = true },
                """{"thinking":{"type":"adaptive","display":"summarized"}}"""
            },
            {
                new() { Reasoning = ReasoningEffort.Low, ShowReasoning = true },
                """{"thinking":{"type":"adaptive","display":"summarized"},"output_config":{"effort":"low"}}"""
            },
            {
                new() { Reasoning = ReasoningEffort.Medium },
                Effort("medium")
            },
            {
                new() { Reasoning = ReasoningEffort.High },
                Effort("high")
            },
            {
                new() { Reasoning = ReasoningEffort.ExtraHigh },
                Effort("xhigh")
            },
            {
                new() { Reasoning = ReasoningEffort.Maximum },
                Effort("max")
            },
            {
                new() { PromptCache = PromptCache.Brief, System = "You translate game text." },
                """{"system":[{"type":"text","text":"You translate game text.","cache_control":{"type":"ephemeral","ttl":"5m"}}],"cache_control":{"type":"ephemeral","ttl":"5m"}}"""
            },
            {
                new() { PromptCache = PromptCache.Extended },
                """{"cache_control":{"type":"ephemeral","ttl":"1h"}}"""
            },
            {
                new()
                {
                    System = " ",
                    ToolChoice = ChatToolChoice.None,
                    ParallelToolCalls = false,
                },
                "{}"
            },
            {
                new() { ToolChoice = ChatToolChoice.Required },
                """{"tool_choice":{"type":"any"}}"""
            },
            {
                new()
                {
                    ExtraBody = new()
                    {
                        ["max_tokens"] = 5,
                        ["metadata"] = new JsonObject { ["user_id"] = "u" },
                    },
                },
                """{"max_tokens":5,"metadata":{"user_id":"u"}}"""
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

    [Fact]
    public async Task The_schema_of_an_answer_stands_beside_the_effort()
    {
        var expected = JsonNode.Parse(AnthropicDocFixtures.A08)!["output_config"]!;
        var schema = expected["format"]!["schema"]!.DeepClone().AsObject();
        expected["effort"] = "high";

        var (body, _) = await SendAsync(
            Request(new ChatOptions { OutputFormat = new("contact", schema), Reasoning = ReasoningEffort.High })
        );

        AssertJson(expected.ToJsonString(), body["output_config"]);
    }

    public static TheoryData<ChatOptions, string, string> Dropped =>
        new()
        {
            {
                new() { Reasoning = ReasoningEffort.Minimal },
                Effort("low"),
                "Reasoning"
            },
            {
                new() { Temperature = 1 },
                "{}",
                "Temperature"
            },
            {
                new() { TopP = 0.99 },
                "{}",
                "TopP"
            },
            {
                new() { TopK = 40 },
                "{}",
                "TopK"
            },
            {
                new() { MinP = 0.1 },
                "{}",
                "MinP"
            },
            {
                new() { RepetitionPenalty = 1.1 },
                "{}",
                "RepetitionPenalty"
            },
            {
                new() { Seed = 7 },
                "{}",
                "Seed"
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

    [Fact]
    public async Task An_older_version_takes_the_sampling_options()
    {
        var options = new ChatOptions
        {
            Temperature = 0.5,
            TopP = 0.9,
            TopK = 40,
            Seed = 7,
        };

        var (body, response) = await SendAsync(Request(options), settings =>
        {
            settings.Version = OldVersion;
            settings.DefaultMaxOutputTokens = 100;
        });

        AssertBody("""{"max_tokens":100,"temperature":0.5,"top_p":0.9,"top_k":40}""", body);
        Assert.StartsWith("Seed", Assert.Single(response.Warnings));
    }

    [Fact]
    public async Task A_tool_is_that_of_the_documentation()
    {
        var expected = JsonNode.Parse(AnthropicComposedFixtures.A11)!["tools"]!;
        expected[0]!.AsObject().Remove("strict");
        var tool = Weather();

        var (body, _) = await SendAsync(Request(new ChatOptions { Tools = [tool] }));

        AssertJson(expected.ToJsonString(), body["tools"]);
        Assert.False(body.ContainsKey("tool_choice"));
        AssertJson(WeatherSchema, tool.InputSchema);
    }

    [Fact]
    public async Task A_typed_tool_is_strict_and_the_last_tool_takes_the_mark_of_the_cache()
    {
        var typed = ChatTool.Create("typed", "Has a type.", AnthropicJson.Default.City, (city, _) => Task.FromResult(city.Name));
        var options = new ChatOptions { Tools = [typed, Weather()], PromptCache = PromptCache.Brief };

        var (bare, _) = await SendAsync(Request(options));
        var (instructed, _) = await SendAsync(Request(options with { System = "Be brief." }));

        Assert.True(bare["tools"]![0]!["strict"]!.GetValue<bool>());
        Assert.Null(bare["tools"]![0]!["cache_control"]);
        AssertJson("""{"type":"ephemeral","ttl":"5m"}""", bare["tools"]![1]!["cache_control"]);
        AssertJson("""{"type":"ephemeral","ttl":"5m"}""", bare["cache_control"]);
        Assert.Null(instructed["tools"]![1]!["cache_control"]);
        AssertJson("""{"type":"ephemeral","ttl":"5m"}""", instructed["system"]![0]!["cache_control"]);
    }

    public static TheoryData<ChatToolChoice?, bool?, string?> Choices =>
        new()
        {
            { null, null, null },
            { null, true, null },
            { null, false, """{"type":"auto","disable_parallel_tool_use":true}""" },
            { ChatToolChoice.Auto, null, """{"type":"auto"}""" },
            { ChatToolChoice.None, false, """{"type":"none"}""" },
            { ChatToolChoice.Required, false, """{"type":"any","disable_parallel_tool_use":true}""" },
            { ChatToolChoice.ForTool("get_weather"), null, """{"type":"tool","name":"get_weather"}""" },
        };

    [Theory]
    [MemberData(nameof(Choices))]
    public async Task The_choice_of_a_tool_also_says_whether_there_may_be_several(
        ChatToolChoice? choice,
        bool? parallel,
        string? expected
    )
    {
        var options = new ChatOptions
        {
            Tools = [Weather()],
            ToolChoice = choice,
            ParallelToolCalls = parallel,
        };

        var (body, _) = await SendAsync(Request(options));

        if (expected is null)
            Assert.False(body.ContainsKey("tool_choice"));
        else
            AssertJson(expected, body["tool_choice"]);
    }

    [Fact]
    public async Task A_picture_goes_as_base64()
    {
        var messages = await SendMessagesAsync(
            ChatMessage.User(new FilePart(Png, "IMAGE/PNG"), new TextPart("What is in this picture?"))
        );

        AssertJson(AnthropicComposedFixtures.A04, messages[0]);
    }

    [Fact]
    public async Task Documents_and_addresses_have_a_source_of_their_own()
    {
        var messages = await SendMessagesAsync(
            ChatMessage.User(
                new FilePart("%PDF-1.7"u8.ToArray(), "application/pdf") { FileName = "book.pdf" },
                new FilePart(Encoding.UTF8.GetBytes("\uFEFFТрава зелёная."), "text/plain; charset=utf-8")
                {
                    FileName = "My Document",
                },
                new FilePart(new Uri("https://example.com/a b.pdf"), "application/pdf"),
                new FilePart(new Uri("https://example.com/ant.jpg"), "image/jpeg")
            )
        );

        AssertJson(
            """
            [
              {"type":"document","source":{"type":"base64","media_type":"application/pdf","data":"JVBERi0xLjc="},"title":"book.pdf"},
              {"type":"document","source":{"type":"text","media_type":"text/plain","data":"Трава зелёная."},"title":"My Document"},
              {"type":"document","source":{"type":"url","url":"https://example.com/a%20b.pdf"}},
              {"type":"image","source":{"type":"url","url":"https://example.com/ant.jpg"}}
            ]
            """,
            messages[0]!["content"]
        );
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
            { new FilePart(Png, "audio/wav"), "audio/wav" },
            { new FilePart(Png, "image/bmp"), "image/bmp" },
            { new FilePart(new byte[] { 0xCF, 0xF0, 0xE8 }, "text/plain"), "UTF-8" },
            { new FilePart(new Uri("https://example.com/a.txt"), "text/plain"), "text file" },
            { new ProviderPart(new ProviderContent("gemini", JsonText.Parse("""{"type":"text"}"""))), "gemini" },
        };

    [Theory]
    [MemberData(nameof(Unsupported))]
    public async Task What_would_change_the_meaning_and_has_no_place_is_not_sent(ChatPart part, string named)
    {
        var provider = new ScriptedProvider();
        using var client = Client(provider);
        var inResult = ChatMessage.ToolResults(new ToolResultPart("toolu_1", "look", new ToolOutput([part])));
        var call = new ChatMessage(ChatRole.Assistant, [new ToolCallPart("toolu_1", "look", "")]);

        foreach (
            var request in new[] { Request(null, ChatMessage.User(part)), Request(null, ChatMessage.User("?"), call, inResult) }
        )
        {
            var error = (await client.CompleteAsync(request)).Error!;
            Assert.Equal(LlmErrorKind.Unsupported, error.Kind);
            Assert.Contains(named, error.Message);
            Assert.Equal(LlmErrorKind.Unsupported, (await client.CountTokensAsync(request)).Error?.Kind);
        }

        Assert.Empty(provider.Sent);
    }

    [Fact]
    public async Task Calls_and_their_results_are_those_of_the_documentation()
    {
        const string Failure = "ConnectionError: the weather service API is not available (HTTP 500)";
        var picture = new FilePart(Convert.FromBase64String("/9j/4AAQSkZJRg=="), "image/jpeg");

        var messages = await SendMessagesAsync(
            ChatMessage.User("How is the weather?"),
            new ChatMessage(
                ChatRole.Assistant,
                [
                    new ToolCallPart("toolu_01", "get_weather", """{"location":"Paris","unit":"celsius"}"""),
                    new ToolCallPart("toolu_02", "get_weather", """{"location":"London","unit":"celsius"}"""),
                ]
            ),
            ChatMessage.ToolResults(
                Result("toolu_01", ToolOutput.FromText("15 degrees")),
                Result("toolu_02", ToolOutput.FromError("Not executed: the preceding call failed."))
            ),
            ChatMessage.Assistant("I look again."),
            new ChatMessage(ChatRole.Assistant, [Call("toolu_01A09q90qw90lq917835lq9"), Call("b"), Call("c")]),
            ChatMessage.ToolResults(
                Result("toolu_01A09q90qw90lq917835lq9", new ToolOutput([new TextPart("15 degrees"), picture])),
                Result("b", ToolOutput.FromError(Failure)),
                Result("c", ToolOutput.FromText(""))
            ),
            ChatMessage.User("And tomorrow?")
        );

        var parallel = JsonNode.Parse(AnthropicComposedFixtures.A15)!;
        AssertJson(parallel[0]!.ToJsonString(), messages[1]);
        AssertJson(parallel[1]!.ToJsonString(), messages[2]);
        Assert.Equal(5, messages.Count);
        var results = messages[4]!["content"]!;
        var withPicture = JsonNode.Parse(AnthropicDocFixtures.A13)!["content"]![0]!;
        withPicture["content"]![1]!["source"]!["data"] = "/9j/4AAQSkZJRg==";
        AssertJson(withPicture.ToJsonString(), results[0]);
        var failed = JsonNode.Parse(AnthropicDocFixtures.A14)!["content"]![0]!;
        failed["tool_use_id"] = "b";
        AssertJson(failed.ToJsonString(), results[1]);
        AssertJson("""{"type":"tool_result","tool_use_id":"c"}""", results[2]);
        AssertJson("""{"type":"text","text":"And tomorrow?"}""", results[3]);
    }

    // The provider refuses a failure without content.
    [Theory]
    [InlineData("")]
    [InlineData(" \n")]
    public async Task A_failed_tool_that_says_nothing_still_has_a_text(string text)
    {
        var messages = await SendMessagesAsync(
            ChatMessage.User("How is the weather?"),
            new ChatMessage(ChatRole.Assistant, [Call("a")]),
            ChatMessage.ToolResults(Result("a", ToolOutput.FromError(text)))
        );

        AssertJson(
            """[{"type":"tool_result","tool_use_id":"a","content":"The tool failed.","is_error":true}]""",
            messages[2]!["content"]
        );
    }

    [Theory]
    [InlineData("", "{}")]
    [InlineData("  ", "{}")]
    [InlineData("""{"a":"\u0416"}""", """{"a":"Ж"}""")]
    [InlineData("""{"a":""", """{"INVALID_JSON":"{\"a\":"}""")]
    [InlineData("[1]", """{"INVALID_JSON":"[1]"}""")]
    [InlineData("""{"a":1,"a":2}""", """{"INVALID_JSON":"{\"a\":1,\"a\":2}"}""")]
    public async Task The_input_of_a_call_is_an_object_whatever_the_model_wrote(string arguments, string input)
    {
        var messages = await SendMessagesAsync(
            ChatMessage.User("?"),
            new ChatMessage(ChatRole.Assistant, [new ToolCallPart("a", "tool", arguments)]),
            ChatMessage.ToolResults(Result("a", ToolOutput.FromText("ok")))
        );

        AssertJson(input, messages[1]!["content"]![0]!["input"]);
    }

    [Theory]
    [InlineData(AnthropicDocFixtures.A03)]
    [InlineData(AnthropicDocFixtures.A12)]
    [InlineData(AnthropicDocFixtures.A16)]
    public async Task An_answer_goes_back_as_it_came(string answer)
    {
        var provider = new ScriptedProvider().Answer(200, answer).Stream(AnthropicDocFixtures.A20);
        using var client = Client(provider);
        var message = (await client.CompleteAsync(Request(null))).Message!;
        ToolResultPart[] results =
        [
            .. message.Parts.OfType<ToolCallPart>().Select(call => Result(call.Id, ToolOutput.FromText("ok"))),
        ];

        await client.CompleteAsync(
            Request(
                null,
                ChatMessage.User("?"),
                message,
                results.Length > 0 ? ChatMessage.ToolResults(results) : ChatMessage.User("Go on.")
            )
        );

        var sent = JsonText.Parse(provider.Sent[1].Body!).GetProperty("messages")[1];
        Assert.True(
            JsonElement.DeepEquals(JsonText.Parse(answer).GetProperty("content"), sent.GetProperty("content")),
            sent.GetRawText()
        );
    }

    [Fact]
    public async Task Content_that_the_program_wrote_for_this_provider_is_sent()
    {
        var part = JsonNode.Parse(AnthropicDocFixtures.A05)!["content"]![0]!;

        var messages = await SendMessagesAsync(
            ChatMessage.User(new ProviderPart(new ProviderContent("anthropic", JsonText.Parse(part.ToJsonString()))))
        );

        AssertJson(part.ToJsonString(), messages[0]!["content"]![0]);
    }

    [Fact]
    public async Task The_history_of_another_provider_is_sent_without_its_reasoning_and_with_ids_that_fit()
    {
        var other = new ProviderContent("gemini", JsonText.Parse("""[{"type":"thought","signature":"abc"}]"""));

        var messages = await SendMessagesAsync(
            ChatMessage.User("?"),
            new ChatMessage(
                ChatRole.Assistant,
                [new ReasoningPart("Hm."), new TextPart("\n\n"), new ToolCallPart("functions.look:0", "look", "{}")]
            )
            {
                Native = other,
            },
            ChatMessage.ToolResults(Result("functions.look:0", ToolOutput.FromText("ok"))),
            new ChatMessage(ChatRole.Assistant, [new ReasoningPart("Nothing to say.")]) { Native = other },
            ChatMessage.User("Well?")
        );

        AssertJson(
            """
            [
              {"role":"user","content":[{"type":"text","text":"?"}]},
              {"role":"assistant","content":[{"type":"tool_use","id":"call_1","name":"look","input":{}}]},
              {"role":"user","content":[{"type":"tool_result","tool_use_id":"call_1","content":"ok"},{"type":"text","text":"Well?"}]}
            ]
            """,
            messages
        );
    }

    private static string Effort(string effort) =>
        $$$"""{"thinking":{"type":"adaptive"},"output_config":{"effort":"{{{effort}}}"}}""";

    private static ChatTool Weather() =>
        new("get_weather", "Get the current weather in a given location", JsonNode.Parse(WeatherSchema)!.AsObject(), (_, _) =>
            Task.FromResult(ToolOutput.FromText("15 degrees"))
        );

    private static ToolCallPart Call(string id) => new(id, "get_weather", "{}");

    private static ToolResultPart Result(string id, ToolOutput output) => new(id, "get_weather", output);

    // The body of the shortest request with some members added or replaced.
    private static void AssertBody(string added, JsonObject body)
    {
        var expected = JsonNode
            .Parse(
                $$"""{"model":"{{Model}}","max_tokens":32000,"stream":true,"messages":[{"role":"user","content":[{"type":"text","text":"Say hello."}]}]}"""
            )!
            .AsObject();
        foreach (var (name, value) in JsonNode.Parse(added)!.AsObject())
            expected[name] = value?.DeepClone();
        AssertJson(expected.ToJsonString(), body);
    }
}
