using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>What is known about the key a host has shown.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum HostKeyStatus
{
    /// <summary>No key is known for the host: this may be the first contact with it.</summary>
    Unknown,

    /// <summary>The key is known to be the host's.</summary>
    Trusted,

    /// <summary>
    /// The host is known, by other keys than this one. It was set up again, or somebody else is answering in its place: this is
    /// what an attack looks like.
    /// </summary>
    Changed,

    /// <summary>
    /// The key was withdrawn, or the authority that its certificate names, and is never to be trusted again, because somebody
    /// else may hold the private half.
    /// </summary>
    Revoked,
}
