using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Channels;

/// <summary>
/// A channel was not opened, the server refused a request on one, or the server has closed it. It is transient when
/// <see cref="Reason"/> is <see cref="SshChannelError.ConnectFailed"/> or
/// <see cref="SshChannelError.ResourceShortage"/>, and never else.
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
        SshChannelError reason,
        RemoteEndpoint? endpoint,
        Exception? innerException = null
    )
        : base(message, reason is SshChannelError.ConnectFailed or SshChannelError.ResourceShortage, endpoint, innerException) =>
        Reason = reason;

    /// <summary>What has failed, and why, as far as the server says it.</summary>
    public SshChannelError Reason { get; }
}
