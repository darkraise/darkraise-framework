using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Transport;

/// <summary>
/// The kinds of algorithm that the two sides of an SSH connection agree on, in the order in which they are compared.
/// </summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshAlgorithmKind
{
    /// <summary>The key exchange method (<see cref="SshKeyExchangeAlgorithm"/>).</summary>
    KeyExchange,

    /// <summary>
    /// What the server proves itself with: the signature algorithm of its host key, and by it the type of the key
    /// (<see cref="Keys.SshSignatureAlgorithm"/>).
    /// </summary>
    HostKey,

    /// <summary>The cipher of a direction (<see cref="SshCipherAlgorithm"/>).</summary>
    Cipher,

    /// <summary>The message authentication code of a direction (<see cref="SshMacAlgorithm"/>).</summary>
    Mac,

    /// <summary>The compression of a direction. This module has none, and refuses a server that insists on one.</summary>
    Compression,
}
