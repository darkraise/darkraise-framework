namespace Darkraise.Win32UI.Controls;

/// <summary>
/// How <see cref="Window.Show"/> puts a window on screen.
/// </summary>
public enum WindowShowMode
{
    /// <summary>Shown and given foreground activation. The normal way an app opens its window.</summary>
    Activated,

    /// <summary>
    /// Shown maximized and activated, in one step. Not the same as <see cref="Activated"/> followed by
    /// <see cref="Window.Maximize"/>: that shows and paints the window at its normal size first, so the
    /// user watches it appear small and then grow — and the whole of the root ViewModel's activation
    /// runs in between. The window's created size stays its restore size.
    /// </summary>
    Maximized,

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
