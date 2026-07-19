namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Optional seam for MVVM apps opened through <see cref="ShowcaseWindows.OpenScreen{TVm}"/>:
/// implemented by a view — or by the ViewModel itself when the view is framework-owned
/// (an <c>AppShellViewModel</c> hosted in the shared <c>AppShellView</c>) — that needs the
/// hosting <see cref="Window"/> after it is shown: window-scoped hotkeys
/// (<see cref="FocusHotkey"/>), context menus, modal dialog hosting, etc.
/// </summary>
public interface IWindowAware
{
    void OnWindowReady(Window window);
}
