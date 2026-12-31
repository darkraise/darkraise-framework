using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Tests.Llm.Http;

namespace Darkraise.Tests.Llm.Anthropic;

// What the tests of the client share: a client over a scripted provider, and the body it sends.
internal static class AnthropicTest
{
    public const string Key = "sk-ant-api03/9f+7Qx==";
    public const string Model = "claude-opus-5-6";

    public static AnthropicClient Client(ScriptedProvider provider, Action<AnthropicOptions>? configure = null)
    {
        var options = new AnthropicOptions { ApiKey = Key, Model = Model };
        configure?.Invoke(options);
        return new AnthropicClient(options, provider.Clock, provider);
    }

    public static ChatRequest Request(ChatOptions? options, params ChatMessage[] messages) =>
        new() { Messages = messages.Length > 0 ? messages : [ChatMessage.User("Say hello.")], Options = options };

    public static async Task<(JsonObject Body, ChatResponse Response)> SendAsync(
        ChatRequest request,
        Action<AnthropicOptions>? configure = null
    )
    {
        var provider = new ScriptedProvider().Stream(AnthropicDocFixtures.A20);
        using var client = Client(provider, configure);

        var response = await client.CompleteAsync(request);

        Assert.True(response.IsSuccessful, response.Error?.Message);
        return (JsonNode.Parse(Assert.Single(provider.Sent).Body!)!.AsObject(), response);
    }

    public static async Task<JsonArray> SendMessagesAsync(params ChatMessage[] messages)
    {
        var (body, response) = await SendAsync(Request(null, messages));
        Assert.Empty(response.Warnings);
        return body["messages"]!.AsArray();
    }

    // Whatever the order of the members.
    public static void AssertJson(string expected, JsonNode? actual) =>
        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expected), actual),
            $"Expected {expected}\nbut got  {actual?.ToJsonString()}"
        );

    public static async Task<List<ChatUpdate>> ReadAsync(IAsyncEnumerable<ChatUpdate> updates)
    {
        var read = new List<ChatUpdate>();
        await foreach (var update in updates)
            read.Add(update);
        return read;
    }
}
