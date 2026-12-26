using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>A cipher that protects the packets of one direction of an SSH connection. Each direction agrees on its own.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshCipherAlgorithm
{
    /// <summary>
    /// <c>aes256-gcm@openssh.com</c>: AES in Galois/Counter Mode with a key of 256 bits. It authenticates the packets as well, so
    /// it takes no MAC. The packet length is sent in the clear.
    /// </summary>
    Aes256Gcm,

    /// <summary><c>aes128-gcm@openssh.com</c>: the same with a key of 128 bits.</summary>
    Aes128Gcm,

    /// <summary>
    /// <c>chacha20-poly1305@openssh.com</c>: ChaCha20 with Poly1305. It authenticates the packets as well, so it takes no MAC,
    /// and it hides the packet length. It is used only with a server that has strict key exchange.
    /// </summary>
    ChaCha20Poly1305,

    /// <summary>
    /// <c>aes256-ctr</c>: AES in counter mode with a key of 256 bits. It needs a MAC (<see cref="SshMacAlgorithm"/>). With one
    /// over the encrypted packet the packet length is sent in the clear; with one over the plain text, which only
    /// <see cref="SshAlgorithms.Legacy"/> has, it is encrypted with the rest.
    /// </summary>
    Aes256Ctr,

    /// <summary><c>aes128-ctr</c>: the same with a key of 128 bits.</summary>
    Aes128Ctr,
}
