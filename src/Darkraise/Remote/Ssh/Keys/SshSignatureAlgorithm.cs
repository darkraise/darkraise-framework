using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>
/// How an SSH key signs, when a host proves itself or a user logs in. The type of a key decides which of these it can make: an
/// RSA key makes three, every other key one.
/// </summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshSignatureAlgorithm
{
    /// <summary><c>ssh-ed25519</c>: Ed25519 (RFC 8709).</summary>
    Ed25519,

    /// <summary><c>ecdsa-sha2-nistp256</c>: ECDSA over NIST P-256 with SHA-256 (RFC 5656).</summary>
    EcdsaNistP256,

    /// <summary><c>ecdsa-sha2-nistp384</c>: ECDSA over NIST P-384 with SHA-384.</summary>
    EcdsaNistP384,

    /// <summary><c>ecdsa-sha2-nistp521</c>: ECDSA over NIST P-521 with SHA-512.</summary>
    EcdsaNistP521,

    /// <summary><c>rsa-sha2-512</c>: RSA with SHA-512 and PKCS#1 v1.5 padding (RFC 8332).</summary>
    RsaSha512,

    /// <summary><c>rsa-sha2-256</c>: the same with SHA-256.</summary>
    RsaSha256,

    /// <summary>
    /// <c>sk-ssh-ed25519@openssh.com</c>: Ed25519 on a security key, a FIDO device that keeps the private half to itself and
    /// signs when its owner touches it (<c>PROTOCOL.u2f</c> of OpenSSH). This side checks such a signature; an SSH agent, which
    /// reaches the device, makes it.
    /// </summary>
    SecurityKeyEd25519,

    /// <summary>
    /// <c>sk-ecdsa-sha2-nistp256@openssh.com</c>: ECDSA over NIST P-256 with SHA-256 on a security key, as
    /// <see cref="SecurityKeyEd25519"/> says.
    /// </summary>
    SecurityKeyEcdsaNistP256,

    /// <summary>
    /// <c>ssh-rsa</c>: RSA with SHA-1 and PKCS#1 v1.5 padding (RFC 4253). It is for the oldest servers that this module reaches,
    /// network devices most of all, and only <see cref="Transport.SshAlgorithms.Legacy"/> holds it. SHA-1 is broken: two texts
    /// with the same hash can be computed, and a signature over one of them is good for the other. It never signs a
    /// certificate, and a system may refuse to make or to check it at all, as Red Hat Enterprise Linux 9 does.
    /// </summary>
    RsaSha1,
}
