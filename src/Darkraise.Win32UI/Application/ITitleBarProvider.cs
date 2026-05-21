namespace Darkraise.Win32UI.Application;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Implemented by a root view that wants to install a custom title bar
/// in place of the native window caption. The bootstrapper picks up the
/// titlebar via <see cref="GetTitleBar"/> on view creation and assigns
/// it to <see cref="Window.TitleBar"/> before the rest of the view is
/// added — so the host can be a regular Control composed in the view's
/// BuildView pass.
/// </summary>
public interface ITitleBarProvider
{
    /// <summary>
    /// Return the title-bar control or null to keep the native caption.
    /// </summary>
    Control? GetTitleBar();

    /// <summary>
    /// Height in pixels of the drag region. Defaults to 32.
    /// </summary>
    int GetTitleBarHeight() => 32;
}
