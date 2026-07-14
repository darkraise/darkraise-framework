namespace Darkraise.Win32UI.Controls;

public enum ButtonVariant
{
    Primary,
    Secondary,
    Destructive,
    Ghost,
    Outline,

    /// <summary>Solid <c>Tokens.Warning</c> fill, on-color text, no border — mirrors
    /// <see cref="Destructive"/>'s recipe for the risky-but-recoverable AlertDialog verb button
    /// (modals.md §AlertDialog "Warning" variant).</summary>
    Warning,
}
