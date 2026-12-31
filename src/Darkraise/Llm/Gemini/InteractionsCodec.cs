using System.Text.Json;
using Darkraise.Llm.Http;

namespace Darkraise.Llm.Gemini;

/// <summary>The JSON of the Interactions API.</summary>
/// <param name="errors">Reads the error of an answer that failed.</param>
internal sealed class InteractionsCodec(ErrorReader errors) : IChatCodec
{
    internal const string ContentFormat = "gemini";

    /// <inheritdoc/>
    public string Format => ContentFormat;

    /// <inheritdoc/>
    public WriteResult Write(ChatRequest request, string model, bool stream) =>
        new InteractionsWriter(request, model).Write(stream);

    /// <inheritdoc/>
    public IStreamAssembler CreateAssembler() => new InteractionsAssembler(errors);

    /// <inheritdoc/>
    public ChatResponse Read(JsonElement response)
    {
        var status = JsonText.String(response, "status");
        // An empty list may be left out.
        var member = JsonText.Member(response, "steps");
        if (member is { ValueKind: not JsonValueKind.Array } || (member is null && status is null))
            return new ChatResponse
            {
                Error = new LlmError(LlmErrorKind.InvalidResponse, "The answer holds no steps."),
                Model = JsonText.String(response, "model"),
                Usage = ReadUsage(response),
            };

        JsonElement[] steps = member is { } list ? [.. list.EnumerateArray()] : [];
        var parts = new List<ChatPart>();
        var hasBrokenCall = false;
        foreach (var step in steps)
        {
            parts.AddRange(ThoughtsOf(step).Select(thought => new ReasoningPart(thought)));
            parts.AddRange(TextsOf(step).Select(text => new TextPart(text)));
            if (CallOf(step) is { } call)
                parts.Add(call);
            else
                hasBrokenCall |= IsCall(step);
        }

        var (finish, error) = ReadEnd(response, status, parts.OfType<ToolCallPart>().Any());
        if (error is null && hasBrokenCall)
            (finish, error) = (
                ChatFinishReason.None,
                new LlmError(LlmErrorKind.InvalidResponse, "The answer calls a tool without an id or without a name.")
            );
        var isEnded = status is not ("failed" or "cancelled" or "in_progress" or "queued");
        return new ChatResponse
        {
            Message =
                error is not null && steps.Length == 0
                    ? null
                    : new ChatMessage(ChatRole.Assistant, parts)
                    {
                        // Half a step is not what the provider made, so an answer that did not end goes back as its parts.
                        Native = isEnded && member is { } own ? new ProviderContent(ContentFormat, own) : null,
                    },
            FinishReason = finish,
            RawFinishReason = status,
            Usage = ReadUsage(response),
            Model = JsonText.String(response, "model"),
            Error = error,
        };
    }

    /// <summary>Gives the texts of a step that are part of the answer, in their order.</summary>
    internal static IEnumerable<string> TextsOf(JsonElement step) => TextsOf(step, "model_output", "content");

    /// <summary>Gives the texts of a step that summarize the reasoning, in their order.</summary>
    internal static IEnumerable<string> ThoughtsOf(JsonElement step) => TextsOf(step, "thought", "summary");

    /// <summary>Whether a step is a call of a function of the program.</summary>
    internal static bool IsCall(JsonElement step) => JsonText.String(step, "type") == "function_call";

    /// <summary>Reads a step as a call of a function of the program.</summary>
    /// <returns>The call, or null when the step is none or has no id or no name.</returns>
    internal static ToolCallPart? CallOf(JsonElement step) =>
        IsCall(step) && JsonText.String(step, "id") is { Length: > 0 } id && JsonText.String(step, "name") is { Length: > 0 } name
            ? new ToolCallPart(
                id,
                name,
                JsonText.Member(step, "arguments") is { } arguments ? JsonBody.ToText(JsonBody.ToNode(arguments)!) : "{}"
            )
            : null;

    private static IEnumerable<string> TextsOf(JsonElement step, string stepType, string member) =>
        JsonText.String(step, "type") == stepType && JsonText.Member(step, member, JsonValueKind.Array) is { } items
            ? items
                .EnumerateArray()
                .Where(item => JsonText.String(item, "type") == "text")
                .Select(item => JsonText.String(item, "text") ?? "")
                .Where(text => text.Length > 0)
            : [];

    private (ChatFinishReason Finish, LlmError? Error) ReadEnd(JsonElement response, string? status, bool hasCalls)
    {
        switch (status)
        {
            case "completed":
                return (hasCalls ? ChatFinishReason.ToolCalls : ChatFinishReason.Stop, null);
            case "requires_action":
                return (ChatFinishReason.ToolCalls, null);
            // Going on after requires_continuation needs a conversation that the provider has stored.
            case "incomplete" or "requires_continuation":
                return (ChatFinishReason.Length, null);
            case "cancelled" or "in_progress" or "queued":
                return (
                    ChatFinishReason.None,
                    new LlmError(LlmErrorKind.Interrupted, $"The answer is not finished: its status is '{status}'.")
                );
            case "failed":
                var first = JsonText.Member(response, "errors", JsonValueKind.Array) is { } all
                    ? all.EnumerateArray().FirstOrDefault()
                    : default;
                var error = errors.Read(first);
                return (error.Kind == LlmErrorKind.Refused ? ChatFinishReason.Refusal : ChatFinishReason.None, error);
            default:
                return (ChatFinishReason.Other, null);
        }
    }

    // The provider counts the reasoning apart from the rest of the answer.
    private static TokenUsage? ReadUsage(JsonElement response)
    {
        if (JsonText.Member(response, "usage", JsonValueKind.Object) is not { } usage)
            return null;
        var reasoning = JsonText.Long(usage, "total_thought_tokens") ?? 0;
        return new TokenUsage
        {
            InputTokens = JsonText.Long(usage, "total_input_tokens") ?? 0,
            CacheReadTokens = JsonText.Long(usage, "total_cached_tokens") ?? 0,
            OutputTokens = (JsonText.Long(usage, "total_output_tokens") ?? 0) + reasoning,
            ReasoningTokens = reasoning,
        };
    }
}
