using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Remote;

// The one door to the application's logger and progress. Both are code of the application that the module calls from its
// own loops, so whatever they throw is caught here: a sink with a full disk ends no connection. Nothing calls this while
// it holds a lock.
[Experimental("DRREMOTE001")]
internal static class RemoteDiagnostics
{
    // For a caller whose message costs something to build.
    public static bool IsEnabled([NotNullWhen(true)] ISimpleLogger? logger, LogLevel level)
    {
        if (logger is null)
        {
            return false;
        }

        try
        {
            return logger.IsEnabled(level);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void Log(ISimpleLogger? logger, LogLevel level, string message, Exception? exception = null)
    {
        if (!IsEnabled(logger, level))
        {
            return;
        }

        try
        {
            logger.Log(level, message, exception);
        }
        catch (Exception) { }
    }

    public static void Report(IProgress<RemoteProgress>? progress, RemotePhase phase, RemoteEndpoint endpoint)
    {
        try
        {
            progress?.Report(new RemoteProgress(phase, endpoint));
        }
        catch (Exception) { }
    }
}
