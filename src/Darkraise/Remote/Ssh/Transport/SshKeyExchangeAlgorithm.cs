using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// A key exchange method: how the two sides of an SSH connection reach a secret that nobody on the path between them knows.
/// </summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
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

    /// <summary>
    /// <c>diffie-hellman-group16-sha512</c>: Diffie-Hellman over a fixed prime of 4,096 bits, with SHA-512 (RFC 8268). It is for
    /// old servers that have no elliptic curves, and only <see cref="SshAlgorithms.Legacy"/> holds it. No attack on it is known,
    /// but it takes far more computing than a curve of the same strength, and like every method without ML-KEM it does not keep
    /// a recorded connection from a quantum computer.
    /// </summary>
    DiffieHellmanGroup16Sha512,

    /// <summary>
    /// <c>diffie-hellman-group18-sha512</c>: the same over a prime of 8,192 bits (RFC 8268), for old servers too and only in
    /// <see cref="SshAlgorithms.Legacy"/>. It is the slowest of all: a small device may need seconds for it.
    /// </summary>
    DiffieHellmanGroup18Sha512,

    /// <summary>
    /// <c>diffie-hellman-group14-sha256</c>: Diffie-Hellman over a fixed prime of 2,048 bits, with SHA-256 (RFC 8268). It is for
    /// old servers, and only <see cref="SshAlgorithms.Legacy"/> holds it. A prime of this size is weaker than every curve above,
    /// though nobody is known to have broken one.
    /// </summary>
    DiffieHellmanGroup14Sha256,

    /// <summary>
    /// <c>diffie-hellman-group-exchange-sha256</c>: Diffie-Hellman over a prime that the server picks, with SHA-256 (RFC 4419).
    /// It is for old servers, and only <see cref="SshAlgorithms.Legacy"/> holds it. 3,072 bits are asked for, and a prime of
    /// 2,048 to 8,192 bits is taken. Nobody but the server answers for the prime: this side checks its size, and not whether it
    /// is a good one.
    /// </summary>
    DiffieHellmanGroupExchangeSha256,

    /// <summary>
    /// <c>diffie-hellman-group14-sha1</c>: Diffie-Hellman over the fixed prime of 2,048 bits, with SHA-1 (RFC 4253). It is for
    /// the oldest servers that this module reaches, network devices most of all, and only <see cref="SshAlgorithms.Legacy"/>
    /// holds it. SHA-1 is broken: two texts with the same hash can be computed. To use that here, somebody on the path would have
    /// to find such a pair while the connection is being made, which is not known to be possible today.
    /// </summary>
    DiffieHellmanGroup14Sha1,
}
