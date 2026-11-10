namespace Darkraise.Imaging.Editor.Input;

/// <summary>The one wording for a command that cannot run now (v0.32, D75).</summary>
public static class Unavailable
{
    public static string Message(CommandId id, string? reason) =>
        $"{CommandLabels.MenuLabel(id)} isn't available {reason ?? "right now"}.";
}
