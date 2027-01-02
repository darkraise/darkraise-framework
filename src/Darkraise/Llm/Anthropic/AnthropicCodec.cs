using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Anthropic;

/// <summary>The JSON of the Messages API.</summary>
/// <param name="version">The version of the API.</param>
/// <param name="defaultMaxOutputTokens">The token limit of a request that sets none.</param>
/// <param name="errors">What reads the errors inside a stream.</param>
internal sealed class AnthropicCodec(string version, int defaultMaxOutputTokens, ErrorReader errors) : IChatCodec
{
    internal const string ContentFormat = "anthropic";

    // From this version on every model refuses the sampling options.
    private const string VersionWithoutSampling = "2026-10-21";

    // The counting call refuses every other member.
    private static readonly FrozenSet<string> MembersOfCount = FrozenSet.Create(
        StringComparer.Ordinal,
        "messages",
        "model",
        "output_config",
        "speed",
        "system",
        "thinking",
        "tool_choice",
        "tools"
    );

    private readonly bool _takesSampling = string.CompareOrdinal(version, VersionWithoutSampling) < 0;

    public string Format => ContentFormat;

    public WriteResult Write(ChatRequest request, string model, bool stream) =>
        new AnthropicRequestWriter(request, model).Write(defaultMaxOutputTokens, _takesSampling, stream);

    /// <summary>Writes the call that counts the tokens of a request.</summary>
    internal static WriteResult WriteCount(ChatRequest request, string model) =>
        new AnthropicRequestWriter(request, model).WriteCount();

    /// <summary>The part of the extra members that the counting call takes.</summary>
    internal static JsonObject? ExtraBodyOfCount(JsonObject? extra) =>
        extra is null
            ? null
            : new JsonObject(
                extra
                    .Where(member => MembersOfCount.Contains(member.Key))
                    .Select(member => KeyValuePair.Create(member.Key, member.Value?.DeepClone()))
            );

    public ChatResponse Read(JsonElement response)
    {
        if (JsonText.Member(response, "content", JsonValueKind.Array) is not { } content)
            return Invalid("The answer holds no content.");

        var parts = new List<ChatPart>();
        foreach (var block in content.EnumerateArray())
        {
            switch (JsonText.String(block, "type"))
            {
                case "text" when JsonText.String(block, "text") is { Length: > 0 } text:
                    parts.Add(new TextPart(text));
                    break;
                case "thinking" when JsonText.String(block, "thinking") is { Length: > 0 } thinking:
                    parts.Add(new ReasoningPart(thinking));
                    break;
                case "tool_use":
                    var input = JsonText.Member(block, "input") is { } given ? JsonBody.ToNode(given) : null;
                    if (ToCall(block, input) is not { } call)
                        return Invalid("The answer calls a tool without an id or without a name.");
                    parts.Add(call);
                    break;
            }
        }

        var reason = JsonText.String(response, "stop_reason");
        var (finish, error) = Judge(response, reason, parts.OfType<ToolCallPart>().Any());
        return new ChatResponse
        {
            Message = new ChatMessage(ChatRole.Assistant, parts) { Native = new ProviderContent(ContentFormat, content) },
            FinishReason = finish,
            RawFinishReason = reason,
            Usage = ReadUsage(response),
            Model = JsonText.String(response, "model"),
            Error = error,
        };
    }

    public IStreamAssembler CreateAssembler() => new AnthropicAssembler(errors);

    /// <summary>Makes the neutral part of a <c>tool_use</c> block, alike for a streamed and for a whole answer.</summary>
    /// <returns>The call, or null when the block has no id or no name.</returns>
    internal static ToolCallPart? ToCall(JsonElement block, JsonNode? input) =>
        JsonText.String(block, "id") is { Length: > 0 } id && JsonText.String(block, "name") is { Length: > 0 } name
            ? new ToolCallPart(id, name, input is null ? "{}" : JsonBody.ToText(input))
            : null;

    private static (ChatFinishReason Finish, LlmError? Error) Judge(JsonElement response, string? reason, bool hasCalls) =>
        reason switch
        {
            "tool_use" => (ChatFinishReason.ToolCalls, null),
            "end_turn" or "stop_sequence" => (hasCalls ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop, null),
            "max_tokens" or "model_context_window_exceeded" or "server_timeout" => (ChatFinishReason.Length, null),
            "refusal" => (ChatFinishReason.Refusal, ReadRefusal(response)),
            "schema_enforcement_failed" => (
                ChatFinishReason.Other,
                new LlmError(LlmErrorKind.InvalidOutput, "The model did not keep to the JSON Schema.") { Code = reason }
            ),
            _ => (ChatFinishReason.Other, null),
        };

    private static LlmError ReadRefusal(JsonElement response)
    {
        var details = JsonText.Member(response, "stop_details") ?? default;
        return new LlmError(LlmErrorKind.Refused, JsonText.String(details, "explanation") ?? "The model refused to answer.")
        {
            Code = JsonText.String(details, "category"),
        };
    }

    // The provider counts the parts of the prompt that were read from the cache or written to it apart from the rest.
    private static TokenUsage? ReadUsage(JsonElement response)
    {
        if (JsonText.Member(response, "usage", JsonValueKind.Object) is not { } usage)
            return null;
        var read = JsonText.Long(usage, "cache_read_input_tokens") ?? 0;
        var written = JsonText.Long(usage, "cache_creation_input_tokens") ?? 0;
        return new TokenUsage
        {
            InputTokens = (JsonText.Long(usage, "input_tokens") ?? 0) + read + written,
            CacheReadTokens = read,
            CacheWriteTokens = written,
            OutputTokens = JsonText.Long(usage, "output_tokens") ?? 0,
            ReasoningTokens = JsonText.Member(usage, "output_tokens_details") is { } details
                ? JsonText.Long(details, "thinking_tokens") ?? 0
                : 0,
        };
    }

    private static ChatResponse Invalid(string message) => new() { Error = new LlmError(LlmErrorKind.InvalidResponse, message) };
}
