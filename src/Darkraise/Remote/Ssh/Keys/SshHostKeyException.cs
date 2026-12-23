using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// The key a host has shown was not accepted, or the host showed another key when the keys of a connection were exchanged
/// again. It is never transient.
/// </summary>
[Experimental("DRREMOTE001")]
public sealed class SshHostKeyException : RemoteHostKeyException
{
    internal SshHostKeyException(
        string message,
        HostKeyContext context,
        HostKeyStatus? status = null,
        Exception? innerException = null
    )
        : base(message, context.Endpoint, innerException)
    {
        Context = context;
        Status = status;
    }

    /// <summary>The host and the key it has shown.</summary>
    public HostKeyContext Context { get; }

    /// <summary>What the verifier knew about the key, or null when nothing says so.</summary>
    /// <remarks>
    /// It is null in three cases: the verifier said no more than <see cref="HostKeyDecision.Reject"/>, a <c>known_hosts</c> file
    /// could not be read, for which <see cref="Exception.InnerException"/> has the reason, or the host showed another key when
    /// the keys of the connection were exchanged again.
    /// </remarks>
    public HostKeyStatus? Status { get; }
}
