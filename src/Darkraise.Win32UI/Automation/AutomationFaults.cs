using System.Diagnostics;

namespace Darkraise.Win32UI.Automation;

/// <summary>
/// Central reporting point for exceptions thrown by user callbacks that automation invokes
/// from a timer, a thread-pool work item, or a native hook procedure. Letting those escape
/// would terminate the process, so they are caught and reported here instead.
/// </summary>
public static class AutomationFaults
{
    /// <summary>
    /// Gets or sets the handler invoked when a user callback throws. The first argument
    /// describes the call site. When no handler is set, the fault goes to <see cref="Trace"/>.
    /// </summary>
    public static Action<string, Exception>? Handler { get; set; }

    /// <summary>
    /// Reports a user callback fault. Never throws, whatever the handler or a trace listener does.
    /// </summary>
    /// <param name="source">A description of the call site that invoked the callback.</param>
    /// <param name="exception">The exception the callback threw.</param>
    public static void Report(string source, Exception exception)
    {
        try
        {
            var handler = Handler;
            if (handler is null)
            {
                // Trace rather than Debug: these faults must stay visible in release builds.
                Trace.WriteLine($"{source} failed: {exception}");
                return;
            }

            try
            {
                handler(source, exception);
            }
            catch (Exception handlerException)
            {
                Trace.WriteLine($"{nameof(AutomationFaults)}.{nameof(Handler)} threw: {handlerException}");
            }
        }
        catch (Exception)
        {
            // A trace listener failed, such as one that writes to a full disk. The fault is lost; the caller goes on.
        }
    }
}
