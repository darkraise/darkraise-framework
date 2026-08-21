namespace Darkraise.Win32UI.Controls;

/// <summary>
/// How <see cref="Window.Show"/> puts a window on screen.
/// </summary>
public enum WindowShowMode
{
    /// <summary>Shown and given foreground activation. The normal way an app opens its window.</summary>
    Activated,

    /// <summary>
    /// Shown but never activated, so the window appears without taking focus from whatever the user
    /// is doing. Note this still puts the window ON SCREEN — <c>SW_SHOWNOACTIVATE</c> suppresses
    /// activation, not visibility. Use <see cref="Hidden"/> for a run that must not be seen at all.
    /// </summary>
    Inactive,

    /// <summary>
    /// Fully realized — handle created, children built, message loop served — but never made visible.
    /// For runs that need a live window to dispatch against yet must not paint anything on screen.
    /// </summary>
    Hidden,
}
