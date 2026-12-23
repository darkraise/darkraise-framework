using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;

namespace Darkraise.Remote.Sftp.Protocol;

// What the SFTP client logs. A line is built only when its level is on, paths and the server's words are escaped in it, and no
// line holds a byte of a file. Nobody calls this while he holds a lock.
[Experimental("DRREMOTE001")]
internal static class SftpLog
{
    public static void Opened(SftpSessionSettings settings, SftpHello hello)
    {
        if (IsEnabled(settings, LogLevel.Debug))
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"SFTP to {NameOf(settings)} is open. The server gives up to {hello.MaxReadLength} bytes a READ, takes"
                    + $" {hello.MaxWriteLength} a WRITE and {hello.MaxRequestLength} a message."
                    + $" Its extensions: {hello.Extensions}."
            );
            RemoteDiagnostics.Log(settings.Logger, LogLevel.Debug, message);
        }
    }

    // Null: this side closed the session. A limit that was passed is a warning, for the connection goes on and says nothing.
    public static void Ended(SftpSessionSettings settings, RemoteException? failure)
    {
        if (failure is RemoteProtocolException { Limit: not null } && IsEnabled(settings, LogLevel.Warning))
        {
            RemoteDiagnostics.Log(
                settings.Logger,
                LogLevel.Warning,
                $"{failure.Message} It ends the SFTP session with {NameOf(settings)}."
            );
        }

        if (IsEnabled(settings, LogLevel.Debug))
        {
            string reason = failure is null ? "by this side." : $"because of a failure: {failure.Message}";
            RemoteDiagnostics.Log(
                settings.Logger,
                LogLevel.Debug,
                $"The SFTP session with {NameOf(settings)} was closed {reason}"
            );
        }
    }

    // A limit that ends one call and not the session, such as those of a listing.
    public static void LimitPassed(SftpSessionSettings settings, string path, RemoteProtocolException breach)
    {
        if (IsEnabled(settings, LogLevel.Warning))
        {
            RemoteDiagnostics.Log(
                settings.Logger,
                LogLevel.Warning,
                $"{breach.Message} It ends the work on {Quote(path)} on {NameOf(settings)}."
            );
        }
    }

    // The answer to a request that nobody waits for, such as the CLOSE of a handle that is done with. A success is no line.
    public static void PostAnswered(SftpSessionSettings settings, SftpMessageType request, ReadOnlySpan<byte> status)
    {
        if (IsEnabled(settings, LogLevel.Debug) && SftpAnswers.Code(status, settings.Endpoint) != SftpError.None)
        {
            SftpException refusal = SftpAnswers.Refusal(status, $"carry out {request}", path: null, settings.Endpoint);
            RemoteDiagnostics.Log(
                settings.Logger,
                LogLevel.Debug,
                $"Nobody waited for this answer of {NameOf(settings)}. {refusal.Message}"
            );
        }
    }

    // The end of one file, with its failure when it did not arrive whole. The paths are in the order in which the bytes went.
    public static void TransferEnded(
        SftpSessionSettings settings,
        string source,
        string target,
        long bytes,
        long resumedFrom,
        TimeSpan time,
        Exception? failure = null
    )
    {
        if (IsEnabled(settings, LogLevel.Debug))
        {
            string outcome = failure is null ? "is done" : $"has failed ({Describe(failure)})";
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"The transfer of {Quote(source)} to {Quote(target)} with {NameOf(settings)} {outcome}: {bytes} bytes in"
                    + $" {time.TotalSeconds:F3} s, resumed from {resumedFrom}."
            );
            RemoteDiagnostics.Log(settings.Logger, LogLevel.Debug, message);
        }
    }

    // `reason` ends the sentence, as in "it is longer than its source".
    public static void PartialNotUsed(SftpSessionSettings settings, string path, string reason)
    {
        if (IsEnabled(settings, LogLevel.Debug))
        {
            RemoteDiagnostics.Log(
                settings.Logger,
                LogLevel.Debug,
                $"The partial file {Quote(path)} is not used: {RemoteText.Escape(reason)}."
            );
        }
    }

    // What nobody can be told any more, because the synchronous Dispose of a stream waits for nothing.
    public static void FailedAfterDispose(SftpSessionSettings settings, string path, Exception failure)
    {
        if (IsEnabled(settings, LogLevel.Warning))
        {
            RemoteDiagnostics.Log(
                settings.Logger,
                LogLevel.Warning,
                $"{Quote(path)} on {NameOf(settings)} was disposed before its last writes were acknowledged, and one has failed:"
                    + $" {Describe(failure)}"
            );
        }
    }

    // A file of a tree whose replacement in several steps stopped between two of them, which alone throws a RemoteException of no
    // other type. Its message names the files that are left, and the failure itself can be lost: with the result of the tree,
    // behind the first failure that ended it, or among more problems than are kept. Any other failure is no line.
    public static void ReplacementStopped(SftpSessionSettings settings, Exception failure)
    {
        if (failure.GetType() == typeof(RemoteException) && IsEnabled(settings, LogLevel.Warning))
        {
            RemoteDiagnostics.Log(settings.Logger, LogLevel.Warning, $"SFTP: {failure.Message}");
        }
    }

    // `message` begins with the header. Its length is the one that stands there, which leaves out its own four bytes.
    public static void Sent(SftpSessionSettings settings, ReadOnlySpan<byte> message) => Trace(settings, "Sent to", message);

    public static void Received(SftpSessionSettings settings, ReadOnlySpan<byte> message) =>
        Trace(settings, "Received from", message);

    // INIT and VERSION have their version where others have the id.
    private static void Trace(SftpSessionSettings settings, string direction, ReadOnlySpan<byte> message)
    {
        if (IsEnabled(settings, LogLevel.Trace))
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(message);
            var type = (SftpMessageType)message[SftpSessionReceiver.TypeOffset];
            uint id = BinaryPrimitives.ReadUInt32BigEndian(message[SftpSessionReceiver.IdOffset..]);
            string line = string.Create(
                CultureInfo.InvariantCulture,
                $"{direction} {NameOf(settings)}: SFTP message {type}, id {id}, length {length}."
            );
            RemoteDiagnostics.Log(settings.Logger, LogLevel.Trace, line);
        }
    }

    private static bool IsEnabled(SftpSessionSettings settings, LogLevel level) =>
        RemoteDiagnostics.IsEnabled(settings.Logger, level);

    private static string NameOf(SftpSessionSettings settings) => settings.Endpoint?.ToString() ?? "a server without an address";

    private static string Quote(string path) => $"\"{RemoteText.Escape(path, path.Length)}\"";

    // The module's own messages are escaped already. Those of the local file system hold paths as they are.
    private static string Describe(Exception failure) =>
        failure is RemoteException ? failure.Message : RemoteText.Escape(failure.Message, failure.Message.Length);
}
