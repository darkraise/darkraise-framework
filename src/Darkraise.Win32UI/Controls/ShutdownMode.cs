namespace Darkraise.Win32UI.Controls;

/// <summary>
/// Controls when the application's message loop exits in response to windows closing.
/// Configure via <c>ApplicationConfiguration.ShutdownMode</c> or <see cref="Window.ShutdownMode"/>.
/// </summary>
public enum ShutdownMode
{
    /// <summary>Exit when the last open window closes (default).</summary>
    OnLastWindowClose,

    /// <summary>Exit when <see cref="Window.MainWindow"/> closes, regardless of other windows.</summary>
    OnMainWindowClose,

    /// <summary>Exit only on an explicit <c>DarkraiseApplication.Shutdown()</c> / <c>MessageLoop.Exit()</c>.</summary>
    OnExplicitShutdown,
}
