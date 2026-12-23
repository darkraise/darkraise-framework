using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// A key exchange method: how the two sides of an SSH connection reach a secret that nobody on the path between them knows.
/// </summary>
[Experimental("DRREMOTE001")]
public enum SshKeyExchangeAlgorithm
{
    /// <summary>
    /// <c>mlkem768x25519-sha256</c>: ML-KEM-768 and X25519 together. A connection that is recorded today stays closed to a
    /// quantum computer of the future, and is never weaker than with X25519 alone.
    /// </summary>
    MLKem768X25519Sha256,

    /// <summary><c>curve25519-sha256</c>: X25519 (RFC 8731).</summary>
    Curve25519Sha256,

    /// <summary>
    /// <c>curve25519-sha256@libssh.org</c>: the same method under the name it had before RFC 8731, for a server that knows no
    /// other.
    /// </summary>
    Curve25519Sha256LibSsh,

    /// <summary><c>ecdh-sha2-nistp256</c>: elliptic curve Diffie-Hellman over NIST P-256, with SHA-256 (RFC 5656).</summary>
    EcdhNistP256,

    /// <summary><c>ecdh-sha2-nistp384</c>: the same over NIST P-384, with SHA-384.</summary>
    EcdhNistP384,

    /// <summary><c>ecdh-sha2-nistp521</c>: the same over NIST P-521, with SHA-512.</summary>
    EcdhNistP521,
}
