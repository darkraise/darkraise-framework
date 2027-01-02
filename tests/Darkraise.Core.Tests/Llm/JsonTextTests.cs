using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm;

namespace Darkraise.Tests.Llm;

public sealed class JsonTextTests
{
    // The tool call of the function calling guide of Chat Completions, F-CHAT-1.
    private const string ToolCallResponse = """
        {"id":"chatcmpl-abc123","object":"chat.completion","created":1699896916,"model":"gpt-6-luna","choices":[{"index":0,"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call_abc123","type":"function","function":{"name":"get_current_weather","arguments":"{\n\"location\": \"Boston, MA\"\n}"}}]},"logprobs":null,"finish_reason":"tool_calls"}],"usage":{"prompt_tokens":82,"completion_tokens":17,"total_tokens":99,"completion_tokens_details":{"reasoning_tokens":0,"accepted_prediction_tokens":0,"rejected_prediction_tokens":0}}}
        """;

    [Fact]
    public void Members_OfAResponseAreRead()
    {
        var response = JsonText.Parse(ToolCallResponse);

        var choice = Assert.Single(JsonText.Member(response, "choices", JsonValueKind.Array)!.Value.EnumerateArray());
        var message = JsonText.Member(choice, "message", JsonValueKind.Object)!.Value;
        var call = Assert.Single(JsonText.Member(message, "tool_calls")!.Value.EnumerateArray());
        var function = JsonText.Member(call, "function")!.Value;
        var arguments = JsonText.Parse(JsonText.String(function, "arguments")!);

        Assert.Equal("gpt-6-luna", JsonText.String(response, "model"));
        Assert.Null(JsonText.Member(message, "content"));
        Assert.Equal("Boston, MA", JsonText.String(arguments, "location"));
        Assert.Equal(17L, JsonText.Long(JsonText.Member(response, "usage")!.Value, "completion_tokens"));
    }

    [Fact]
    public void Members_ThatAreMissingOrOfAnotherKindAreNull()
    {
        var element = JsonText.Parse(
            """{"text":"a","number":7,"fraction":1.5,"huge":9223372036854775808,"none":null,"list":[1]}"""
        );
        var list = JsonText.Member(element, "list")!.Value;

        Assert.Null(JsonText.String(element, "missing"));
        Assert.Null(JsonText.String(element, "number"));
        Assert.Null(JsonText.String(element, "none"));
        Assert.Null(JsonText.String(list, "text"));
        Assert.Null(JsonText.Long(element, "missing"));
        Assert.Null(JsonText.Long(element, "text"));
        Assert.Null(JsonText.Long(element, "fraction"));
        Assert.Null(JsonText.Long(element, "huge"));
        Assert.Null(JsonText.Member(element, "none"));
        Assert.Null(JsonText.Member(list, "text"));
        Assert.Null(JsonText.Member(default, "text"));
        Assert.Null(JsonText.Member(element, "list", JsonValueKind.Object));
    }

    [Theory]
    [InlineData("")]
    [InlineData("I'm sorry, but")]
    [InlineData("""{"a":1""")]
    [InlineData("""{"a":1} {"a":2}""")]
    [InlineData("""\ud83d""")]
    [InlineData("""{"a":1,"a":2}""")]
    [InlineData("""{"a":1,"\u0061":2}""")]
    [InlineData("""{"b":[{"a":1,"a":2}]}""")]
    public void Parse_RefusesWhatIsNoJsonOrHasAMemberTwice(string json)
    {
        AssertRefused(json);
    }

    [Theory]
    [InlineData("""{"a":"\ud83d"}""")]
    [InlineData("""{"a":"\uD83D x"}""")]
    [InlineData("""{"a":"\ude00"}""")]
    [InlineData("""{"a":"\ude00\ud83d"}""")]
    [InlineData("""{"a":"\ud83d\n"}""")]
    [InlineData("""{"a":"\ud83d\u0041"}""")]
    [InlineData("""{"a":"\\\ud83d"}""")]
    [InlineData("""{"a\ud83d":1,"b":2}""")]
    public void Parse_RefusesALoneSurrogate(string json)
    {
        AssertRefused(json);
    }

    [Fact]
    public void Parse_RefusesALoneSurrogateThatIsNotEscaped()
    {
        Assert.Throws<JsonException>(() => JsonText.Parse("\"" + '\ud83d' + "\""));
    }

    [Theory]
    [InlineData("""{"a":"\ud83d\ude00"}""", "\U0001F600")]
    [InlineData("""{"a":"\ud83d\ude00\ud83d\ude01"}""", "\U0001F600\U0001F601")]
    [InlineData("""{"a":"😀"}""", "\U0001F600")]
    [InlineData("""{"a":"\\ud83d"}""", @"\ud83d")]
    [InlineData("""{"a":"\u041f\u0440\u0438\u0432\u0435\u0442\\"}""", @"Привет\")]
    public void Parse_KeepsWholeCharacters(string json, string expected)
    {
        Assert.Equal(expected, JsonText.String(JsonText.Parse(json), "a"));
        Assert.Equal(expected, JsonText.String(JsonText.Parse(Encoding.UTF8.GetBytes(json)), "a"));
    }

    [Fact]
    public void Parse_RefusesBytesThatAreNoUtf8()
    {
        Assert.Throws<JsonException>(() => JsonText.Parse([(byte)'"', 0xD0, (byte)'"']));
    }

    [Fact]
    public void Parse_RefusesADepthOver64()
    {
        Assert.Equal(JsonValueKind.Array, JsonText.Parse(Nested(64)).ValueKind);
        AssertRefused(Nested(65));
    }

    // What a codec does with a response: it is taken apart, put into a request and written.
    [Fact]
    public void Parse_GivesAnElementThatCanBeWrittenBack()
    {
        var response = JsonText.Parse(ToolCallResponse);

        var body = new JsonObject { ["message"] = JsonObject.Create(response) };

        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(ToolCallResponse), JsonNode.Parse(body.ToJsonString())!["message"]));
    }

    private static string Nested(int depth) => new string('[', depth) + new string(']', depth);

    private static void AssertRefused(string json)
    {
        Assert.ThrowsAny<JsonException>(() => JsonText.Parse(json));
        Assert.ThrowsAny<JsonException>(() => JsonText.Parse(Encoding.UTF8.GetBytes(json)));
    }
}
