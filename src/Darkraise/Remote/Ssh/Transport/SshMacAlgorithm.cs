using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// A message authentication code for the packets of one direction of an SSH connection. Only a cipher in counter mode needs one;
/// the others authenticate the packets themselves.
/// </summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshMacAlgorithm
{
    /// <summary>
    /// <c>hmac-sha2-512-etm@openssh.com</c>: HMAC with SHA-512 over the encrypted packet, so that an altered one is refused
    /// before any of it is decrypted.
    /// </summary>
    HmacSha512Etm,

    /// <summary><c>hmac-sha2-256-etm@openssh.com</c>: the same with SHA-256.</summary>
    HmacSha256Etm,

    /// <summary>
    /// <c>hmac-sha1-etm@openssh.com</c>: the same with SHA-1. It is for old servers, and only <see cref="SshAlgorithms.Legacy"/>
    /// holds it. SHA-1 is broken, in a way that HMAC does not suffer from, so what remains against it is its age.
    /// </summary>
    HmacSha1Etm,

    /// <summary>
    /// <c>hmac-sha2-512</c>: HMAC with SHA-512 over the packet as it is before the encryption (RFC 6668). It is for old servers,
    /// and only <see cref="SshAlgorithms.Legacy"/> holds it. An altered packet is decrypted before it is found out, which is the
    /// weakness of this order: other programs have given away parts of a session by it.
    /// </summary>
    HmacSha512,

    /// <summary>
    /// <c>hmac-sha2-256</c>: the same with SHA-256 (RFC 6668), for old servers and only in <see cref="SshAlgorithms.Legacy"/>,
    /// with the same weakness.
    /// </summary>
    HmacSha256,

    /// <summary>
    /// <c>hmac-sha1</c>: the same with SHA-1 (RFC 4253), for the oldest servers that this module reaches and only in
    /// <see cref="SshAlgorithms.Legacy"/>. It has the weakness of <see cref="HmacSha512"/> and the age of
    /// <see cref="HmacSha1Etm"/>.
    /// </summary>
    HmacSha1,
}
