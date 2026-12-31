using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.OpenAiCompatible;

/// <summary>The Chat Completions dialect as one server speaks it.</summary>
/// <param name="server">How the server speaks it.</param>
/// <param name="errors">What reads its errors.</param>
internal sealed class ChatCompletionsCodec(CompatibleServer server, ErrorReader errors) : IChatCodec
{
    private readonly HashSet<string> _replayed = [.. server.ReplayedFields];

    /// <inheritdoc/>
    public string Format { get; } = $"openai-chat:{server.Name}";

    /// <inheritdoc/>
    public bool SendsAfterEnd => true;

    /// <inheritdoc/>
    public bool CanStream(ChatRequest request) => server.StreamsStructuredOutput || request.Options?.OutputFormat is null;

    /// <inheritdoc/>
    public WriteResult Write(ChatRequest request, string model, bool stream) =>
        new ChatCompletionsWriter(server, Format).Write(request, model, stream);

    /// <inheritdoc/>
    public IStreamAssembler CreateAssembler() => new ChatCompletionsAssembler(errors);

    /// <inheritdoc/>
    public ChatResponse Read(JsonElement response)
    {
        JsonElement choice = default;
        if (JsonText.Member(response, "choices", JsonValueKind.Array) is { } choices)
            choice = choices.EnumerateArray().FirstOrDefault();

        var reason = JsonText.String(choice, "finish_reason") is { Length: > 0 } word ? word : null;
        ChatMessage? message = null;
        LlmError? error =
            ChatCompletionsJson.IsError(response) ? errors.Read(response)
            : ErrorReader.HasError(choice) ? errors.Read(choice)
            : null;
        if (JsonText.Member(choice, "message", JsonValueKind.Object) is { } answer)
        {
            message = ReadMessage(answer, out var isUsable);
            error ??= ErrorOf(answer, reason);
            if (!isUsable)
                error ??= new LlmError(LlmErrorKind.InvalidResponse, "The answer calls a tool without naming it.");
        }
        else
        {
            error ??= new LlmError(LlmErrorKind.InvalidResponse, "The answer holds no message.");
        }

        return new ChatResponse
        {
            Message = error is null || message?.Parts.Count > 0 ? message : null,
            FinishReason = FinishReasonOf(error, reason, message),
            RawFinishReason = reason,
            Usage = ReadUsage(response),
            Model = JsonText.String(response, "model"),
            Error = error,
        };
    }

    private ChatMessage ReadMessage(JsonElement message, out bool isUsable)
    {
        var content = JsonText.Member(message, "content");
        var calls = ChatCompletionsJson.ReadToolCalls(message, out var ids, out isUsable);
        var parts = new List<ChatPart>();
        int? source = null;
        parts.AddRange(ChatCompletionsJson.ReadReasoning(message, ref source).Select(text => new ReasoningPart(text)));
        if (ChatCompletionsJson.TextOf(content) is { Length: > 0 } text)
            parts.Add(new TextPart(text));
        parts.AddRange(calls);
        return new ChatMessage(ChatRole.Assistant, parts) { Native = new ProviderContent(Format, Cut(message, ids)) };
    }

    // A server refuses members that only an answer has, and OpenAI also an empty list of calls or a message without anything.
    private JsonElement Cut(JsonElement message, string[] ids)
    {
        var cut = new JsonObject { ["role"] = JsonText.String(message, "role") ?? "assistant", ["content"] = null };
        foreach (var member in message.EnumerateObject())
        {
            if (member.Value.ValueKind != JsonValueKind.Null && (member.Name == "content" || _replayed.Contains(member.Name)))
                cut[member.Name] = JsonBody.ToNode(member.Value);
        }
        if (ids.Length == 0)
        {
            cut["content"] ??= "";
            return JsonBody.ToElement(cut);
        }

        var calls = JsonArray.Create(message.GetProperty("tool_calls"))!;
        for (var i = 0; i < ids.Length; i++)
        {
            // The results will name the ids that the caller was given, also where the server gave none.
            if (calls[i] is JsonObject call)
                call["id"] = ids[i];
        }
        cut["tool_calls"] = calls;
        return JsonBody.ToElement(cut);
    }

    private static LlmError? ErrorOf(JsonElement message, string? reason)
    {
        if (JsonText.String(message, "refusal") is { Length: > 0 } refusal)
            return new LlmError(LlmErrorKind.Refused, refusal);
        return reason switch
        {
            "content_filter" => new LlmError(LlmErrorKind.Refused, "A filter of the provider stopped the answer.")
            {
                Code = reason,
            },
            "error" or "insufficient_system_resource" => new LlmError(
                LlmErrorKind.ServerError,
                $"The provider ended the answer with '{reason}'."
            )
            {
                Code = reason,
            },
            "aborted" => new LlmError(LlmErrorKind.Interrupted, "The provider broke the answer off.") { Code = reason },
            _ => null,
        };
    }

    private static ChatFinishReason FinishReasonOf(LlmError? error, string? reason, ChatMessage? message)
    {
        if (error is not null)
            return error.Kind == LlmErrorKind.Refused ? ChatFinishReason.Refusal : ChatFinishReason.None;
        return reason switch
        {
            "length" or "model_length" => ChatFinishReason.Length,
            "tool_calls" or "function_call" => ChatFinishReason.ToolCalls,
            _ when message!.Parts.Any(part => part is ToolCallPart) => ChatFinishReason.ToolCalls,
            "stop" => ChatFinishReason.Stop,
            _ => ChatFinishReason.Other,
        };
    }

    private static TokenUsage? ReadUsage(JsonElement response)
    {
        var usage = JsonText.Member(response, "usage", JsonValueKind.Object);
        if (usage is null && JsonText.Member(response, "x_groq") is { } groq)
            usage = JsonText.Member(groq, "usage", JsonValueKind.Object);
        if (usage is not { } used)
            return null;

        var input = JsonText.Member(used, "prompt_tokens_details") ?? default;
        var output = JsonText.Member(used, "completion_tokens_details") ?? default;
        return new TokenUsage
        {
            InputTokens = JsonText.Long(used, "prompt_tokens") ?? 0,
            CacheReadTokens = JsonText.Long(input, "cached_tokens") ?? JsonText.Long(used, "prompt_cache_hit_tokens") ?? 0,
            CacheWriteTokens = JsonText.Long(input, "cache_write_tokens") ?? 0,
            OutputTokens = JsonText.Long(used, "completion_tokens") ?? 0,
            ReasoningTokens = JsonText.Long(output, "reasoning_tokens") ?? 0,
        };
    }
}
