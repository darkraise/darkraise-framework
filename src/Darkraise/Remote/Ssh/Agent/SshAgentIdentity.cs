using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Agent;

/// <summary>A key that an SSH agent holds, as the agent listed it.</summary>
[Experimental("DRREMOTE001")]
public sealed class SshAgentIdentity
{
    internal SshAgentIdentity(SshPublicKey key, string comment)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(comment);
        Key = key;
        Comment = comment;
    }

    /// <summary>
    /// The public half of the key. Its <see cref="SshPublicKey.IsSupported"/> is false when the key is of a type this module
    /// cannot use.
    /// </summary>
    public SshPublicKey Key { get; }

    /// <summary>
    /// What the agent says about the key, often the address or the file it was made with, or an empty string. This is
    /// untrusted text and may hold control characters: pass it through <see cref="RemoteText.Escape(string, int, bool)"/>
    /// before it is shown in a terminal or logged.
    /// </summary>
    public string Comment { get; }
}
