using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;

namespace Darkraise.Win32UI.Remote;

// The one door to the application's logger. It is code of the application that a terminal calls from its own tasks, so whatever
// it throws is caught here: a sink with a full disk ends no terminal. Nothing calls this while it holds a lock.
[Experimental("DRREMOTE001")]
internal static class SerialTerminalLog
{
    public static void Write(ISimpleLogger? logger, LogLevel level, FormattableString message)
    {
        try
        {
            if (logger is not null && logger.IsEnabled(level))
            {
                logger.Log(level, FormattableString.Invariant(message));
            }
        }
        catch (Exception) { }
    }
}
