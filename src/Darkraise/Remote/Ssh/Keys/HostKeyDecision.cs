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
}
