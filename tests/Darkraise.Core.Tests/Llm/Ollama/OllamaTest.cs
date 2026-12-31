using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Ollama;
using Darkraise.Tests.Llm.Http;

namespace Darkraise.Tests.Llm.Ollama;

// What the tests of the client share: a client over a scripted server, and the body it sends.
internal static class OllamaTest
{
    public const string Key = "ollama/9f+7Qx==";
    public const string Model = "qwen3";

    public static OllamaClient Client(ScriptedProvider server, Action<OllamaOptions>? configure = null)
    {
        var options = new OllamaOptions { Model = Model };
        configure?.Invoke(options);
        return new OllamaClient(options, server.Clock, server);
    }

    public static ScriptedProvider Lines(this ScriptedProvider server, string lines, int pieceBytes = int.MaxValue) =>
        server.Answer(200, new StreamFixture(lines, pieceBytes, "application/x-ndjson"));

    public static ChatRequest Request(ChatOptions? options, params ChatMessage[] messages) =>
        new() { Messages = messages.Length > 0 ? messages : [ChatMessage.User("Say hello.")], Options = options };

    public static async Task<(JsonObject Body, ChatResponse Response)> SendAsync(
        ChatRequest request,
        Action<OllamaOptions>? configure = null
    )
    {
        var server = new ScriptedProvider().Lines(OllamaDocFixtures.F_OLL_S1);
        using var client = Client(server, configure);

        var response = await client.CompleteAsync(request);

        Assert.True(response.IsSuccessful, response.Error?.Message);
        return (JsonNode.Parse(Assert.Single(server.Sent).Body!)!.AsObject(), response);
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
