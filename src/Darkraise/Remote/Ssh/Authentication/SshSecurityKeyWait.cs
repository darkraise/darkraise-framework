using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>
/// The SSH agent is being asked to sign with a security key, a small device that may wait for its owner to touch it. Tell the
/// user, and take the message away when <see cref="Completion"/> is done.
/// </summary>
/// <remarks>
/// It is given for every security key, because nothing says beforehand whether this one wants a touch, a PIN or neither. The
/// agent asks for a PIN itself. The server closes the connection when it has waited too long, after two minutes with OpenSSH.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshSecurityKeyWait
{
    /// <summary>Creates the message.</summary>
    /// <param name="endpoint">The host that the user logs in to.</param>
    /// <param name="userName">The user who logs in.</param>
    /// <param name="key">The security key's public half.</param>
    /// <param name="comment">What the agent says about the key, which may be empty.</param>
    /// <param name="completion">A task that completes when the wait is over, and never faults.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="userName"/> is empty.</exception>
    public SshSecurityKeyWait(RemoteEndpoint endpoint, string userName, SshPublicKey key, string comment, Task completion)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrEmpty(userName);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(comment);
        ArgumentNullException.ThrowIfNull(completion);
        Endpoint = endpoint;
        UserName = userName;
        Key = key;
        Comment = comment;
        Completion = completion;
    }

    /// <summary>The host that the user logs in to, as the connect's options name it.</summary>
    public RemoteEndpoint Endpoint { get; }

    /// <summary>The user who logs in, as the connect's options name them.</summary>
    public string UserName { get; }

    /// <summary>The public half of the security key. For a certificate it is the key that it certifies.</summary>
    public SshPublicKey Key { get; }

    /// <summary>
    /// What the agent says about the key, often the address it was made with, or an empty string. This is untrusted text:
    /// <see cref="RemoteText.Escape(string, int, bool)"/> makes it fit to be shown in a terminal or logged.
    /// </summary>
    public string Comment { get; }

    /// <summary>
    /// Completes when the wait is over, in whatever way: the key has signed, its owner declined, the agent is gone, the server
    /// closed the connection, or the connect was cancelled. It never faults and is never cancelled. What waits for it runs on the
    /// thread pool.
    /// </summary>
    public Task Completion { get; }
}
