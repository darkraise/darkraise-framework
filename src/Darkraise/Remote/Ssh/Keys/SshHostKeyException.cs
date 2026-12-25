using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// The key a host has shown was not accepted, or the host showed another key or certificate when the keys of a connection were
/// exchanged again. It is never transient.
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

    /// <summary>The host, the key it has shown and the certificate it showed for the key, if any.</summary>
    public HostKeyContext Context { get; }

    /// <summary>What the verifier knew about the key, or null when nothing says so.</summary>
    /// <remarks>
    /// It is <see cref="HostKeyStatus.Changed"/> too when the host showed another key while the keys of an open connection were
    /// exchanged again. It is null when nothing says so: the verifier answered <see cref="HostKeyDecision.Reject"/>, or
    /// <see cref="HostKeyDecision.AcceptCertificate"/> for a certificate that does not hold; a <c>known_hosts</c> file could not
    /// be read, for which <see cref="Exception.InnerException"/> has the reason; the connection takes nothing but a certificate
    /// from the host, and it showed none that counts; or the host showed another certificate over the same key at that later
    /// exchange.
    /// </remarks>
    public HostKeyStatus? Status { get; }
}
