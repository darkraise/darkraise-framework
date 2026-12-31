namespace Darkraise.Llm;

/// <summary>What is sent to a model: the conversation so far and how to answer it.</summary>
public sealed class ChatRequest
{
    /// <summary>The conversation, oldest message first; the last one is the user's or holds tool results.</summary>
    public required IReadOnlyList<ChatMessage> Messages { get; init; }

    /// <summary>How to answer; null for the defaults of the client and the model.</summary>
    public ChatOptions? Options { get; init; }
}
