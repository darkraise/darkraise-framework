using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Sockets;
using Darkraise.Logging;

namespace Darkraise.Remote.Telnet;

// The lines that both terminals write. A line is built only when its level is on. It says how much went through a session and
// never what. Of an exception that a stream or the system threw it has the name of the code or of the type, and not the text,
// which could hold anything in any language.
[Experimental("DRREMOTE001")]
internal static class TerminalLog
{
    public static void Connected(TerminalDialer dialer)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Information))
        {
            RemoteDiagnostics.Log(
                dialer.Logger,
                LogLevel.Information,
                $"Connected to {dialer.Endpoint} over {dialer.Protocol}; the session is not encrypted."
            );
        }
    }

    // Without a cause one of the two sides has closed the session in order.
    public static void Ended(TerminalDialer dialer, RemoteException? cause, bool isDisposed)
    {
        if (cause is RemoteProtocolException { Limit: not null })
        {
            RemoteDiagnostics.Log(
                dialer.Logger,
                LogLevel.Warning,
                $"{cause.Message} It ends the {dialer.Protocol} session with {dialer.Endpoint}."
            );
        }

        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Information))
        {
            string reason =
                cause is not null ? cause.Message
                : isDisposed ? "This side closed it."
                : "The far end closed it.";
            RemoteDiagnostics.Log(
                dialer.Logger,
                LogLevel.Information,
                $"The {dialer.Protocol} session with {dialer.Endpoint} has ended. {reason}"
            );
        }
    }

    // The lengths are those on the wire, commands included.
    public static void Received(TerminalDialer dialer, int length) => Trace(dialer, "Received", length, "from");

    public static void Sent(TerminalDialer dialer, int length) => Trace(dialer, "Sent", length, "to");

    public static void OptionRefused(TerminalDialer dialer, string option, Exception error)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(
                dialer.Logger,
                LogLevel.Debug,
                $"The system does not take {option} for the connection to {dialer.Endpoint}: {ReasonOf(error)}."
            );
        }
    }

    public static void CloseFailed(TerminalDialer dialer, Exception error)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(
                dialer.Logger,
                LogLevel.Debug,
                $"The connection to {dialer.Endpoint} failed as it was closed: {ReasonOf(error)}."
            );
        }
    }

    // What the system said about a failure, its own code or that of the exception in it, or null when it said nothing. The code
    // is the same on every system and in every language.
    public static SocketError? CodeOf(Exception error) =>
        (error as SocketException ?? error.InnerException as SocketException)?.SocketErrorCode;

    public static string ReasonOf(Exception error) => CodeOf(error)?.ToString() ?? error.GetType().Name;

    private static void Trace(TerminalDialer dialer, string verb, int length, string preposition)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Trace))
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"{verb} {length} bytes {preposition} {dialer.Endpoint}."
            );
            RemoteDiagnostics.Log(dialer.Logger, LogLevel.Trace, message);
        }
    }
}
