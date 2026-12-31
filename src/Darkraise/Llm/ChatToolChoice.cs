namespace Darkraise.Llm;

/// <summary>Whether a model has to call a tool.</summary>
public sealed record ChatToolChoice
{
    private ChatToolChoice(string mode, string? toolName) => (Mode, ToolName) = (mode, toolName);

    internal string Mode { get; }

    /// <summary>The tool that has to be called; null when none is named.</summary>
    public string? ToolName { get; }

    /// <summary>The model decides.</summary>
    public static ChatToolChoice Auto { get; } = new("auto", null);

    /// <summary>The model calls none.</summary>
    public static ChatToolChoice None { get; } = new("none", null);

    /// <summary>The model calls at least one. Several current models refuse this.</summary>
    public static ChatToolChoice Required { get; } = new("required", null);

    /// <summary>The model calls the named tool. Several current models refuse this.</summary>
    public static ChatToolChoice ForTool(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return new("tool", name);
    }
}
