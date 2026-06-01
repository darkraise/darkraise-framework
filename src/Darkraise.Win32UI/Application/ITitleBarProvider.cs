namespace Darkraise.Win32UI.Application;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Implemented by a root view (or its ViewModel) to declare a custom
/// <see cref="WindowTitleBar"/> for the hosting <see cref="Window"/>. The
/// bootstrapper queries this interface after the view tree is built and,
/// when present, installs the supplied bar in place of the native OS caption.
/// Implementers can also customize the surrounding
/// <see cref="WindowChrome"/> by overriding <see cref="ConfigureChrome"/>.
/// </summary>
public interface ITitleBarProvider
{
    /// <summary>
    /// Build the title bar for the hosting window. Return a fresh
    /// <see cref="WindowTitleBar"/> — assignment to
    /// <see cref="Window.TitleBar"/> will reparent it.
    /// </summary>
    WindowTitleBar CreateTitleBar();

    /// <summary>
    /// Customize the surrounding <see cref="WindowChrome"/> — border, shadow,
    /// caption colors, system-button styles, corner radius, etc. Default
    /// implementation does nothing. Called once before the window is shown.
    /// </summary>
    void ConfigureChrome(WindowChrome chrome) { }
}
