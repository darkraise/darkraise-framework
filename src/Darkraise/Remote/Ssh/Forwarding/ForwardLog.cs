using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.Sockets;
using Darkraise.Logging;

namespace Darkraise.Remote.Ssh.Forwarding;

// What the forwards log. At Information that one listens or was stopped; at Warning that one failed, that a server goes on
// listening, and the first channel that a server opens for nobody; at Debug the connections and what would only repeat a warning.
// No line holds a byte of the data, and what a server or a program has named is escaped. Nobody calls it under a lock.
[Experimental("DRREMOTE001")]
internal static class ForwardLog
{
    // An address as a message or a line shows it: the path of a socket may hold anything.
    public static string Show(SshForwardAddress address) => RemoteText.EscapeShort(address.ToString());

    public static void Listens(SshForward forward, SshForwardAddress boundTo) =>
        Write(forward.Logger, LogLevel.Information, $"{Name(forward.Request)} listens on {Show(boundTo)}.");

    public static void Stopped(SshForward forward, SshForwardAddress boundTo) =>
        Write(forward.Logger, LogLevel.Information, $"{Name(forward.Request)} has stopped. It listened on {Show(boundTo)}.");

    // `isKnown`: it is another try that failed like the last one.
    public static void Failed(SshForward forward, RemoteException failure, bool isKnown = false) =>
        Write(
            forward.Logger,
            isKnown ? LogLevel.Debug : LogLevel.Warning,
            $"{Name(forward.Request)} at {Show(forward.Request.Listen)} does not listen. {failure.Message}"
        );

    public static void IsKept(SshForward forward, SshForwardAddress boundTo, string why) =>
        Write(
            forward.Logger,
            LogLevel.Warning,
            $"{Name(forward.Request)} has stopped, but the server may still listen on {Show(boundTo)}: {why}. What connects there is refused."
        );

    // `place` is escaped.
    public static void Unasked(
        ISimpleLogger? logger,
        LogLevel level,
        RemoteEndpoint endpoint,
        string channelType,
        string place
    ) =>
        Write(
            logger,
            level,
            $"{endpoint} opened a channel of the type {channelType} for {place}, where no forward listens. It was refused."
        );

    public static void Begins(SshForward forward, SshForwardConnection connection) =>
        Write(forward.Logger, LogLevel.Debug, $"{Name(connection)} has come through {Name(forward.Request, isInside: true)}.");

    public static void Ended(SshForward forward, SshForwardConnection connection, Exception? end)
    {
        string how = end switch
        {
            null => "",
            OperationCanceledException => " It was cut off, because the forward was stopped or has failed.",
            RemoteException => $" {end.Message}",
            _ => $" It was cut off by {Describe(end)}.",
        };
        string target = connection.Target is { } address ? $" to {Show(address)}" : "";
        Write(
            forward.Logger,
            LogLevel.Debug,
            $"{Name(connection)}{target} has ended after {connection.BytesSent} bytes sent and {connection.BytesReceived} received.{how}"
        );
    }

    public static void HandlerFailed(SshForward forward, string name, Exception error) =>
        RemoteDiagnostics.Log(
            forward.Logger,
            LogLevel.Warning,
            $"A handler of {name} for {Name(forward.Request, isInside: true)} has thrown.",
            error
        );

    private static string Name(SshForwardRequest request, bool isInside = false)
    {
        string article = isInside ? "the" : "The";
        string target = request.Target is { } address ? $" to {Show(address)}" : "";
        return request.Kind switch
        {
            SshForwardKind.Local => $"{article} local forward{target}",
            SshForwardKind.Remote => $"{article} remote forward{target}",
            _ => $"{article} dynamic forward",
        };
    }

    private static string Name(SshForwardConnection connection) =>
        connection.Originator.Length == 0 ? "A connection over a socket" : $"The connection from {connection.Originator}";

    // The words of an exception that is not the module's own may hold what no line may.
    private static string Describe(Exception error) =>
        error switch
        {
            SocketException failure => failure.SocketErrorCode.ToString(),
            { InnerException: SocketException failure } => failure.SocketErrorCode.ToString(),
            _ => error.GetType().Name,
        };

    private static void Write(ISimpleLogger? logger, LogLevel level, FormattableString message)
    {
        if (RemoteDiagnostics.IsEnabled(logger, level))
        {
            RemoteDiagnostics.Log(logger, level, message.ToString(CultureInfo.InvariantCulture));
        }
    }
}
