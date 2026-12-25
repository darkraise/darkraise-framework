using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.KnownHosts;

/// <summary>What the application, or the person at it, answers a <see cref="HostKeyPrompt"/>.</summary>
[Experimental("DRREMOTE001")]
public enum HostKeyAnswer
{
    /// <summary>The key is not the host's, or nobody can tell: the connect ends.</summary>
    Reject,

    /// <summary>The connect goes on, and nothing is stored: the next connect asks again.</summary>
    AcceptOnce,

    /// <summary>
    /// The connect goes on, and the key is stored for the host in place of its other keys of the same type. When it cannot be
    /// stored, the key is accepted once, and <see cref="KnownHostsVerifier.WriteFailed"/> is told, if it is set. It is always the
    /// key that is stored, never a certificate over it and never the authority of one. A verifier without a file stores nothing,
    /// and the answer is <see cref="AcceptOnce"/> then, without a word to <see cref="KnownHostsVerifier.WriteFailed"/>.
    /// </summary>
    AcceptAndRemember,
}
