using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>What the key in an <see cref="SshCertificate"/> is certified for.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshCertificateRole
{
    /// <summary>A user, who logs in with it.</summary>
    User = 1,

    /// <summary>A host, which proves itself with it.</summary>
    Host = 2,
}
