namespace Darkraise.Llm;

/// <summary>One step of an answer. Exactly one of the members is set.</summary>
public sealed record ChatUpdate
{
    /// <summary>The next piece of the answer's text, so <c>Console.Write(update.Text)</c> shows the answer alone.</summary>
    public string? Text { get; init; }

    /// <summary>The next piece of the reasoning.</summary>
    public string? Reasoning { get; init; }

    /// <summary>A complete tool call. <see cref="ChatSession"/> runs it only after the whole answer has arrived.</summary>
    public ToolCallPart? ToolCall { get; init; }

    /// <summary>The result of a tool that <see cref="ChatSession"/> ran.</summary>
    public ToolResultPart? ToolResult { get; init; }

    /// <summary>The whole answer or the failure; the last update.</summary>
    public ChatResponse? Response { get; init; }
}
