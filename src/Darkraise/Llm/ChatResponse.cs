using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Darkraise.Llm;

/// <summary>An answer, or why there is none.</summary>
public class ChatResponse
{
    /// <summary>An answer whose members the client sets.</summary>
    public ChatResponse() { }

    /// <summary>A copy of another answer, of which some members are then set anew.</summary>
    internal ChatResponse(ChatResponse other)
    {
        Message = other.Message;
        FinishReason = other.FinishReason;
        RawFinishReason = other.RawFinishReason;
        Usage = other.Usage;
        Model = other.Model;
        RequestId = other.RequestId;
        Error = other.Error;
        Warnings = other.Warnings;
        Headers = other.Headers;
        Raw = other.Raw;
        HasOpenToolCall = other.HasOpenToolCall;
    }

    /// <summary>Whether there is an answer. One that was cut off is an answer too: see <see cref="FinishReason"/>.</summary>
    [MemberNotNullWhen(true, nameof(Message))]
    [MemberNotNullWhen(false, nameof(Error))]
    public virtual bool IsSuccessful => Error is null;

    /// <summary>The model's message, to be added to the conversation as it is. After a failure null, or the part that arrived.</summary>
    public ChatMessage? Message { get; init; }

    /// <summary>The answer's text; empty when there is none.</summary>
    public string Text => Message?.Text ?? "";

    /// <summary>The tool calls of <see cref="Message"/>.</summary>
    public IReadOnlyList<ToolCallPart> ToolCalls => Message is null ? [] : [.. Message.Parts.OfType<ToolCallPart>()];

    /// <summary>Why the answer ended.</summary>
    public ChatFinishReason FinishReason { get; init; }

    /// <summary>The provider's own word for it.</summary>
    public string? RawFinishReason { get; init; }

    /// <summary>What was used, or null when the provider did not say.</summary>
    public TokenUsage? Usage { get; init; }

    /// <summary>The model that answered, as the provider names it.</summary>
    public string? Model { get; init; }

    /// <summary>The provider's id of the request, for its support, or null.</summary>
    public string? RequestId { get; init; }

    /// <summary>What went wrong, or null.</summary>
    public LlmError? Error { get; init; }

    /// <summary>Options that were not sent because the provider's API has no place for them, each in one sentence.</summary>
    public IReadOnlyList<string> Warnings { get; init; } = [];

    /// <summary>The headers of the HTTP response, rate limits among them; empty for the local engine.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();

    /// <summary>The provider's whole response object, also when it was put together from a stream; null when there is none.</summary>
    public JsonElement? Raw { get; init; }

    /// <summary>Whether a tool call was cut off, which is then not in <see cref="ToolCalls"/>.</summary>
    internal bool HasOpenToolCall { get; init; }
}

/// <summary>An answer read as a <typeparamref name="T"/>.</summary>
public sealed class ChatResponse<T> : ChatResponse
{
    /// <summary>An answer whose members the client sets.</summary>
    public ChatResponse() { }

    /// <summary>A copy of an answer, without a value yet.</summary>
    internal ChatResponse(ChatResponse other)
        : base(other) { }

    /// <inheritdoc/>
    [MemberNotNullWhen(true, nameof(Value))]
    public override bool IsSuccessful => base.IsSuccessful;

    /// <summary>The value; the default of the type when <see cref="IsSuccessful"/> is false.</summary>
    public T? Value { get; init; }
}
