namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public static partial class View
{
    /// <summary>Creates an empty state: an icon, one line of what belongs here, and an optional action.</summary>
    public static Controls.EmptyState EmptyState(string text, IconKind? icon = null, string? actionText = null) =>
        new()
        {
            Text = text,
            Icon = icon,
            ActionText = actionText,
        };
}
