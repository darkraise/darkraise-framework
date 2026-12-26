using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>What an <see cref="IHostKeyVerifier"/> says about the key a host has shown.</summary>
[Experimental("DRREMOTE001")]
public enum HostKeyDecision
{
    /// <summary>The key is not trusted: the connect ends with an <see cref="SshHostKeyException"/>.</summary>
    Reject,

    /// <summary>The key is the host's: the connect goes on.</summary>
    Accept,

    /// <summary>
    /// An authority that is trusted for this host vouches for the key, by <see cref="HostKeyContext.Certificate"/>: the connect
    /// goes on. What was trusted is the certificate and not the key, which is worth nothing without it. The connection checks the
    /// certificate itself, but for two things that the verifier alone knows: that the authority is trusted for this host, and
    /// that the certificate names the host. A line in the log says when it names another one. For a host that showed no certificate, or one with any other problem, the connect
    /// ends with an <see cref="SshHostKeyException"/>.
    /// </summary>
    AcceptCertificate,
}
