namespace Darkraise.Win32UI.Controls;

/// <summary>
/// The <see cref="StatusBar"/>'s fill. <see cref="Accent"/> is a workspace-state signal
/// (window-shell.md §StatusBar pattern, Variants): the band in the accent colour means a project is open.
/// </summary>
public enum StatusBarTone
{
    Neutral,
    Accent,
}
