using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;

namespace Darkraise.Remote.Ssh;

// What a reconnecting connection logs, all of it at Information: each state as it is entered, which is the link that was lost,
// each attempt, the reconnect and the end. A failure that is not the module's own is named by its type alone, because its words
// are the application's and may hold what no line may.
[Experimental("DRREMOTE001")]
internal static class SshReconnectLog
{
    public static void Entering(ISimpleLogger? logger, RemoteEndpoint endpoint, SshReconnectEventArgs change)
    {
        if (!RemoteDiagnostics.IsEnabled(logger, LogLevel.Information))
        {
            return;
        }

        switch (change.State)
        {
            case SshReconnectState.Waiting:
                Write(
                    logger,
                    $"There is no connection to {endpoint}. {Describe(change.Failure)} Attempt {change.Attempt} to connect again starts in {change.Delay.TotalSeconds:0.###} s."
                );
                break;
            case SshReconnectState.Connecting:
                Write(logger, $"Connecting to {endpoint} again, attempt {change.Attempt}.");
                break;
            case SshReconnectState.Connected:
                Write(logger, $"The connection to {endpoint} is back after attempt {change.Attempt}.");
                break;
            default:
                Write(logger, $"The connection to {endpoint} will not be made again. {Describe(change.Failure)}");
                break;
        }
    }

    private static string Describe(Exception? failure) =>
        failure switch
        {
            null => "It was ended by this side.",
            RemoteException => failure.Message,
            _ => $"It met an unexpected {failure.GetType().Name}.",
        };

    private static void Write(ISimpleLogger? logger, FormattableString message) =>
        RemoteDiagnostics.Log(logger, LogLevel.Information, message.ToString(CultureInfo.InvariantCulture));
}
