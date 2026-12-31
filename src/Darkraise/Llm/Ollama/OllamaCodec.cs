using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Ollama;

/// <summary>The JSON of Ollama's native API.</summary>
/// <param name="errors">What reads the errors inside a stream.</param>
internal sealed class OllamaCodec(ErrorReader errors) : IChatCodec
{
    internal const string MessageFormat = "ollama";

    /// <summary>The tokens the model sees at once, or null.</summary>
    internal int? ContextLength { get; init; }

    /// <summary>How long the model stays loaded, or null.</summary>
    internal TimeSpan? KeepAlive { get; init; }

    /// <summary>Whether the server can be held to a schema; else the schema stands in the instructions alone.</summary>
    internal bool TakesFormat { get; init; } = true;

    public string Format => MessageFormat;

    public ChatStreamFormat StreamFormat => ChatStreamFormat.JsonLines;

    public WriteResult Write(ChatRequest request, string model, bool stream)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["stream"] = stream,
            // Without these two the server drops old messages, and later the beginning, and tells nobody.
            ["truncate"] = false,
            ["shift"] = false,
        };
        AddLoading(body);
        return new OllamaRequestWriter(request).Write(body, TakesFormat);
    }

    /// <summary>Writes the call that turns texts into vectors.</summary>
    internal JsonObject WriteEmbedding(IReadOnlyList<string> texts, string model, int? dimensions)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["input"] = new JsonArray([.. texts.Select(text => JsonValue.Create(text))]),
            ["truncate"] = false,
        };
        AddLoading(body);
        if (dimensions is not null)
            body["dimensions"] = dimensions;
        return body;
    }

    public ChatResponse Read(JsonElement response)
    {
        if (JsonText.Member(response, "message", JsonValueKind.Object) is not { } message)
            return Invalid("The answer holds no message.");

        var parts = new List<ChatPart>();
        if (JsonText.String(message, "thinking") is { Length: > 0 } thinking)
            parts.Add(new ReasoningPart(thinking));
        if (JsonText.String(message, "content") is { Length: > 0 } text)
            parts.Add(new TextPart(text));
        var calls = 0;
        foreach (var entry in CallsOf(message))
        {
            if (ToCall(entry, calls++) is not { } call)
                return Invalid("The answer calls a tool without a name or with arguments that are no object.");
            parts.Add(call);
        }

        var isDone = JsonText.Member(response, "done", JsonValueKind.True) is not null;
        var reason = JsonText.String(response, "done_reason");
        return new ChatResponse
        {
            Message = new ChatMessage(ChatRole.Assistant, parts) { Native = new ProviderContent(MessageFormat, message) },
            FinishReason = isDone ? Judge(reason, calls > 0) : ChatFinishReason.None,
            RawFinishReason = reason,
            Usage = ReadUsage(response),
            Model = JsonText.String(response, "model"),
            Error = isDone ? null : new LlmError(LlmErrorKind.Interrupted, "The answer has no end mark."),
        };
    }

    public IStreamAssembler CreateAssembler() => new OllamaAssembler(errors);

    /// <summary>The entries of a message's list of tool calls; none when there is no list.</summary>
    internal static IEnumerable<JsonElement> CallsOf(JsonElement message) =>
        JsonText.Member(message, "tool_calls", JsonValueKind.Array) is { } calls ? calls.EnumerateArray() : [];

    /// <summary>Makes the neutral part of a tool call, alike for a streamed and for a whole answer.</summary>
    /// <param name="entry">The entry of the list.</param>
    /// <param name="index">Its place among all calls of the answer, which gives it an id when the server gave none.</param>
    /// <returns>The call, or null when the entry is none.</returns>
    internal static ToolCallPart? ToCall(JsonElement entry, int index)
    {
        var function = JsonText.Member(entry, "function") ?? default;
        if (JsonText.String(function, "name") is not { Length: > 0 } name)
            return null;
        var arguments = JsonText.Member(function, "arguments");
        if (arguments is { ValueKind: not JsonValueKind.Object })
            return null;
        return new ToolCallPart(
            IdOf(entry) ?? string.Create(CultureInfo.InvariantCulture, $"call_{index + 1}"),
            name,
            arguments is { } given ? JsonBody.ToText(JsonBody.ToNode(given)!) : "{}"
        );
    }

    /// <summary>The id that the server gave a call, or null.</summary>
    internal static string? IdOf(JsonElement entry) => JsonText.String(entry, "id") is { Length: > 0 } id ? id : null;

    /// <summary>Reads the counters, of which the server leaves out those that are 0.</summary>
    internal static TokenUsage? ReadUsage(JsonElement response)
    {
        var input = JsonText.Long(response, "prompt_eval_count");
        var output = JsonText.Long(response, "eval_count");
        if (input is null && output is null)
            return null;
        return new TokenUsage
        {
            InputTokens = input ?? 0,
            CacheReadTokens = JsonText.Long(response, "prompt_eval_cached_count") ?? 0,
            OutputTokens = output ?? 0,
        };
    }

    // An answer with calls ends with "stop" too.
    private static ChatFinishReason Judge(string? reason, bool hasCalls) =>
        reason switch
        {
            "length" => ChatFinishReason.Length,
            _ when hasCalls => ChatFinishReason.ToolCalls,
            null or "stop" => ChatFinishReason.Stop,
            _ => ChatFinishReason.Other,
        };

    // The same for chat and embeddings: a model that is asked for with another context length is loaded anew.
    private void AddLoading(JsonObject body)
    {
        if (KeepAlive is { } time)
            // The server counts in nanoseconds, so a number of seconds without a bound overflows there.
            body["keep_alive"] = time == Timeout.InfiniteTimeSpan ? -1 : Math.Min(time.TotalSeconds, int.MaxValue);
        if (ContextLength is not null)
            body["options"] = new JsonObject { ["num_ctx"] = ContextLength };
    }

    private static ChatResponse Invalid(string message) => new() { Error = new LlmError(LlmErrorKind.InvalidResponse, message) };
}
