namespace Darkraise.Llm;

/// <summary>What a tool gives the model.</summary>
/// <param name="Parts">Texts, and files where the provider takes them in a tool result.</param>
/// <param name="IsError">Whether the tool failed. The model reads the parts and can react.</param>
public sealed record ToolOutput(IReadOnlyList<ChatPart> Parts, bool IsError = false)
{
    /// <summary>A result of one text.</summary>
    public static ToolOutput FromText(string text) => new([new TextPart(text)]);

    /// <summary>What the model reads when a handler returned null.</summary>
    internal static ToolOutput NoResult => FromError("The tool returned no result.");

    /// <summary>A failure the model can read.</summary>
    public static ToolOutput FromError(string message) => new([new TextPart(message)], IsError: true);
}
