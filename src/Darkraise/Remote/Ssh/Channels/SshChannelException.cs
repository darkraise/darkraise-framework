using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

/// <summary>
/// A channel was not opened, the server refused a request on one, or the server has closed it. It is transient when
/// <see cref="Reason"/> is <see cref="SshChannelOpenFailure.ConnectFailed"/> or
/// <see cref="SshChannelOpenFailure.ResourceShortage"/>, and never else.
/// </summary>
/// <remarks>
/// It concerns one channel: the connection and its other channels go on. Where the message quotes the server, the control
/// characters of the quoted text are escaped.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshChannelException : RemoteException
{
    internal SshChannelException(
        string message,
        SshChannelOpenFailure? reason,
        RemoteEndpoint? endpoint,
        Exception? innerException = null
    )
        : base(
            message,
            reason is SshChannelOpenFailure.ConnectFailed or SshChannelOpenFailure.ResourceShortage,
            endpoint,
            innerException
        ) => Reason = reason;

    /// <summary>
    /// Why the channel was not opened. Null when the failure is another one, and when the server gave a code of its own, which
    /// is then in the message.
    /// </summary>
    public SshChannelOpenFailure? Reason { get; }
}
