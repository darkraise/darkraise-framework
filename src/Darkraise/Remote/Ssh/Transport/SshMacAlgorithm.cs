using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// A message authentication code for the packets of one direction of an SSH connection. Only a cipher in counter mode needs one;
/// the others authenticate the packets themselves.
/// </summary>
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
}
