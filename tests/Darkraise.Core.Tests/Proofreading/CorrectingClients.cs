using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Darkraise.Llm;
using Darkraise.Llm.Anthropic;
using Darkraise.Llm.OpenAiCompatible;

namespace Darkraise.Tests.Proofreading;

/// <summary>Chat clients that correct a text by a function: the real ones of hosted providers, and one that runs in the process.</summary>
internal static class CorrectingClients
{
    internal static IChatClient Create(string provider, Func<string, string> correct) =>
        provider switch
        {
            "anthropic" => new AnthropicClient(
                new AnthropicOptions { ApiKey = "key", Model = "model" },
                null,
                new Server(body => Anthropic(correct(LastText(body))))
            ),
            "openai-compatible" => new OpenAiCompatibleClient(
                new OpenAiCompatibleOptions
                {
                    Server = CompatibleServer.At("http://localhost:1/v1"),
                    ApiKey = "key",
                    Model = "model",
                },
                null,
                new Server(body => OpenAi(correct(LastText(body))))
            ),
            _ => new InProcess(correct),
        };

    private static string LastText(JsonObject body)
    {
        JsonNode content = body["messages"]!.AsArray()[^1]!["content"]!;
        return content is JsonArray parts ? parts[^1]!["text"]!.GetValue<string>() : content.GetValue<string>();
    }

    private static JsonObject Anthropic(string text) =>
        new()
        {
            ["id"] = "msg_1",
            ["type"] = "message",
            ["role"] = "assistant",
            ["model"] = "model",
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
            ["stop_reason"] = "end_turn",
            ["usage"] = new JsonObject { ["input_tokens"] = 1, ["output_tokens"] = 1 },
        };

    private static JsonObject OpenAi(string text) =>
        new()
        {
            ["id"] = "1",
            ["object"] = "chat.completion",
            ["model"] = "model",
            ["choices"] = new JsonArray(
                new JsonObject
                {
                    ["index"] = 0,
                    ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = text },
                    ["finish_reason"] = "stop",
                }
            ),
        };

    private sealed class Server(Func<JsonObject, JsonObject> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            JsonObject body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!.AsObject();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(answer(body).ToJsonString(), null, "application/json"),
                RequestMessage = request,
            };
        }
    }

    private sealed class InProcess(Func<string, string> correct) : IChatClient
    {
        public string Provider => "local";

        public string Model => "local";

        public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken = default) =>
            ChatUpdates.ReadResponseAsync(StreamAsync(request, cancellationToken), cancellationToken);

        public async IAsyncEnumerable<ChatUpdate> StreamAsync(
            ChatRequest request,
            [EnumeratorCancellation] CancellationToken cancellationToken = default
        )
        {
            ChatRequests.Validate(request, Model);
            await Task.Yield();
            yield return new ChatUpdate
            {
                Response = new ChatResponse
                {
                    Message = ChatMessage.Assistant(correct(request.Messages[^1].Text)),
                    FinishReason = ChatFinishReason.Stop,
                },
            };
        }

        public void Dispose() { }
    }
}
