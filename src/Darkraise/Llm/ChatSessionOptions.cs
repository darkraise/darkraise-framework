namespace Darkraise.Llm;

/// <summary>Settings of a <see cref="ChatSession"/>. They are read when the session is made.</summary>
public sealed class ChatSessionOptions
{
    /// <summary>How every request of the conversation is answered: the instructions, the tools and the rest.</summary>
    public ChatOptions Chat { get; set; } = new();

    /// <summary>Messages the conversation begins with, such as a saved one.</summary>
    public IReadOnlyList<ChatMessage> History { get; set; } = [];

    /// <summary>How often in one turn the model may be sent tool results; 10 by default.</summary>
    public int MaxToolRounds { get; set; } = 10;

    /// <summary>How many tools one turn may run; 50 by default.</summary>
    public int MaxToolCalls { get; set; } = 50;

    /// <summary>How long one tool may run before the model is told that it failed; one minute by default.</summary>
    public TimeSpan ToolTimeout { get; set; } = TimeSpan.FromMinutes(1);
}
