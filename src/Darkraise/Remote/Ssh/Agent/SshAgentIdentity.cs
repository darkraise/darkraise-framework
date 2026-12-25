using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Agent;

/// <summary>A key that an SSH agent holds, or a certificate over one, as the agent listed it.</summary>
[Experimental("DRREMOTE001")]
public sealed class SshAgentIdentity
{
    internal SshAgentIdentity(SshPublicKey key, string comment, SshCertificate? certificate = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(comment);
        Key = key;
        Comment = comment;
        Certificate = certificate;
    }

    /// <summary>
    /// The public half of the key, which for a certificate is the certified key. Its <see cref="SshPublicKey.IsSupported"/> is
    /// false when the key is of a type this module cannot use, and for a certificate that is damaged.
    /// </summary>
    public SshPublicKey Key { get; }

    /// <summary>
    /// The certificate that the agent keeps with the key, or null when it listed the key itself. An agent that has both lists
    /// two identities with the same <see cref="Key"/>. It may be a host's certificate, with which nobody logs in, and whether it
    /// is valid now is not looked at.
    /// </summary>
    public SshCertificate? Certificate { get; }

    /// <summary>
    /// What the agent says about the key, often the address or the file it was made with, or an empty string. This is
    /// untrusted text and may hold control characters: pass it through <see cref="RemoteText.Escape(string, int, bool)"/>
    /// before it is shown in a terminal or logged.
    /// </summary>
    public string Comment { get; }

    // What the agent listed, and what it finds the key by when it is to sign.
    internal ReadOnlyMemory<byte> Blob => Certificate?.Blob ?? Key.Blob;
}
