using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>What went wrong with a forward, or with one connection through it.</summary>
[Experimental("DRREMOTE001")]
public sealed class SshForwardFailedEventArgs : EventArgs
{
    /// <summary>Creates the arguments.</summary>
    /// <param name="connection">The connection that failed, or null when the forward itself did.</param>
    /// <param name="failure">What went wrong.</param>
    /// <exception cref="ArgumentNullException"><paramref name="failure"/> is null.</exception>
    public SshForwardFailedEventArgs(SshForwardConnection? connection, RemoteException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        Connection = connection;
        Failure = failure;
    }

    /// <summary>
    /// The connection that failed, while the forward goes on. Null when the forward itself failed and does not listen any more.
    /// </summary>
    public SshForwardConnection? Connection { get; }

    /// <summary>
    /// What went wrong. For one connection: an <see cref="SshChannelException"/> when the server did not connect to the target, a
    /// <see cref="RemoteConnectionException"/> when this machine could not, and an <see cref="SshForwardException"/> when a
    /// program asked a dynamic forward for something else. For the forward itself: an <see cref="SshForwardException"/>, or what
    /// ended the SSH connection. Its message can be shown as it is.
    /// </summary>
    public RemoteException Failure { get; }
}
