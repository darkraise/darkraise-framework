using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh;

// What agent forwarding logs, at Debug but for one line. A line says what kind of request the server made of the agent, and
// nothing of what was in it.
[Experimental("DRREMOTE001")]
internal static class SshAgentForwarderLog
{
    // The type is one of the two that have a handler, so it is no text of the server.
    public static void Unasked(ISshPacketLink link, LogLevel level, string channelType) =>
        Write(link, level, $"{link.Endpoint} wanted the agent ({channelType}), which no session forwards, and was refused.");

    public static void SessionRefused(ISshPacketLink link) =>
        Write(link, LogLevel.Debug, $"The server {link.Endpoint} refused to forward the agent. The session goes on.");

    public static void Connected(ISshPacketLink link, bool isBound)
    {
        string binding = isBound ? "has bound the connection to the session" : "does not bind a connection to a session";
        Write(link, LogLevel.Debug, $"The agent is connected for {link.Endpoint} and {binding}.");
    }

    public static void NotConnected(ISshPacketLink link, Exception error) =>
        Write(link, LogLevel.Debug, $"The agent cannot be reached for {link.Endpoint}: {WordsOf(error)}");

    public static void Asked(ISshPacketLink link, byte type, bool isPassedOn)
    {
        string outcome = isPassedOn ? "was passed on" : "was refused";
        Write(link, LogLevel.Debug, $"A request of {link.Endpoint} to the agent, of type {type}, {outcome}.");
    }

    public static void Broken(ISshPacketLink link, Exception error) =>
        Write(link, LogLevel.Debug, $"A channel of {link.Endpoint} to the agent broke off: {WordsOf(error)}");

    // The module's own exceptions say in safe words what failed. Of one from elsewhere only the type is named.
    private static string WordsOf(Exception error) => error is RemoteException ? error.Message : $"{error.GetType().Name}.";

    private static void Write(ISshPacketLink link, LogLevel level, FormattableString message)
    {
        if (RemoteDiagnostics.IsEnabled(link.Logger, level))
        {
            RemoteDiagnostics.Log(link.Logger, level, message.ToString(CultureInfo.InvariantCulture));
        }
    }
}
