namespace Darkraise.Win32UI.Core;

/// <summary>
/// Raised via <see cref="MessageLoop.UnhandledDispatchException"/> when an exception escapes
/// UI-thread dispatch (a window message handler, paint, layout, or marshaled callback).
/// Set <see cref="Handled"/> to true to swallow the exception and keep the application running;
/// left unhandled, the message loop shuts down and the exception is rethrown out of
/// <see cref="MessageLoop.Run"/>.
/// </summary>
public sealed class DispatchExceptionEventArgs(Exception exception) : EventArgs
{
    public Exception Exception { get; } = exception;

    public bool Handled { get; set; }
}
