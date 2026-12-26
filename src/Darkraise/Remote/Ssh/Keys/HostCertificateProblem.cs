using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// Why the certificate of a host does not vouch for its key, as <see cref="HostKeyContext.CheckCertificate"/> finds it. Where
/// several of these hold it is the first that the check meets.
/// </summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum HostCertificateProblem
{
    /// <summary>There is no problem: a trusted authority vouches for the key at this endpoint.</summary>
    None,

    /// <summary>The host showed no certificate, or one over another key than its own.</summary>
    Missing,

    /// <summary>The certificate names an authority that is none of the trusted ones.</summary>
    UntrustedAuthority,

    /// <summary>
    /// The authority's signature was not verified, or was made in a way that the connection does not allow: with an algorithm it
    /// leaves out, or with an RSA key shorter than it asks for. Where <see cref="SshCertificate.IsSignatureVerified"/> is false nobody
    /// vouches for anything in the certificate, <see cref="SshCertificate.Authority"/> included: anyone on the path can write
    /// one that names a trusted authority. Do not show it as issued by that authority.
    /// </summary>
    AlgorithmNotAllowed,

    /// <summary>It is the certificate of a user.</summary>
    NotForHosts,

    /// <summary>It begins to be valid at a later time, <see cref="SshCertificate.ValidAfter"/>.</summary>
    NotYetValid,

    /// <summary>It was valid until <see cref="SshCertificate.ValidBefore"/>.</summary>
    Expired,

    /// <summary>
    /// None of its <see cref="SshCertificate.Principals"/> is this host. A certificate that names none is for no host at all.
    /// </summary>
    WrongHost,

    /// <summary>It holds a critical option. None is defined for hosts, and one that is not understood refuses the certificate.</summary>
    CriticalOption,
}
