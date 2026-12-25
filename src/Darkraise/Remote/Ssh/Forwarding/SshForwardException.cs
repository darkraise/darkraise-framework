using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Forwarding;

/// <summary>
/// A forward could not listen, or a program that connected to one sent a request the forward cannot use. It is transient only
/// when a port of this machine was in use.
/// </summary>
/// <remarks>
/// Where <see cref="Reason"/> is <see cref="SshForwardError.CannotListen"/>, the <see cref="Exception.InnerException"/> is what
/// the system reported. Where the message quotes what a program sent, the control characters of the quoted text are escaped.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshForwardException : RemoteException
{
    internal SshForwardException(
        string message,
        SshForwardError reason,
        bool isTransient,
        RemoteEndpoint? endpoint = null,
        Exception? innerException = null
    )
        : base(message, isTransient, endpoint, innerException) => Reason = reason;

    /// <summary>What kind of failure it is.</summary>
    public SshForwardError Reason { get; }
}
