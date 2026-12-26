using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>What went wrong with one connection through a forward. The forward goes on.</summary>
/// <remarks>An application can make the arguments itself, to test its own handler.</remarks>
[Experimental("DRREMOTE001")]
public sealed class SshForwardConnectionFailedEventArgs : EventArgs
{
    /// <summary>Creates the arguments.</summary>
    /// <param name="connection">The connection that failed.</param>
    /// <param name="failure">What went wrong.</param>
    /// <exception cref="ArgumentNullException">One of the two is null.</exception>
    public SshForwardConnectionFailedEventArgs(SshForwardConnection connection, RemoteException failure)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(failure);
        Connection = connection;
        Failure = failure;
    }

    /// <summary>The connection that failed.</summary>
    public SshForwardConnection Connection { get; }

    /// <summary>
    /// What went wrong: an <see cref="SshChannelException"/> when the server did not connect to the target, a
    /// <see cref="RemoteConnectionException"/> when this machine could not, and an <see cref="SshForwardException"/> when a
    /// program asked a dynamic forward for something else. Its message can be shown as it is.
    /// </summary>
    public RemoteException Failure { get; }
}
