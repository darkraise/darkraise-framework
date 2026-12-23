using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>
/// Asks the application for a new password: the server does not let the user in before the old one, which has expired, is
/// replaced.
/// </summary>
/// <remarks>
/// Show <see cref="Endpoint"/> and <see cref="UserName"/> beside the server's words, as OpenSSH does with <c>(user@host)</c> in
/// front of a prompt. They come from the connect's options, while <see cref="Prompt"/> says whatever the server likes, and on
/// the way through a jump host two servers ask through the same code.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SshPasswordChangeRequest
{
    /// <summary>Creates the request.</summary>
    /// <param name="endpoint">The host the password is for.</param>
    /// <param name="userName">The user who logs in.</param>
    /// <param name="attempt">Which question this is in the login, from 1.</param>
    /// <param name="prompt">The server's words, which may be empty.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="userName"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="attempt"/> is below 1.</exception>
    public SshPasswordChangeRequest(RemoteEndpoint endpoint, string userName, int attempt, string prompt)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentException.ThrowIfNullOrEmpty(userName);
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1);
        ArgumentNullException.ThrowIfNull(prompt);
        Endpoint = endpoint;
        UserName = userName;
        Attempt = attempt;
        Prompt = prompt;
    }

    /// <summary>The host the password is for, as the connect's options name it.</summary>
    public RemoteEndpoint Endpoint { get; }

    /// <summary>The user who logs in, as the connect's options name them.</summary>
    public string UserName { get; }

    /// <summary>
    /// Which question this is in the login, from 1. Above 1 the last new password was not good enough for the server, or did
    /// not change the old one.
    /// </summary>
    public int Attempt { get; }

    /// <summary>
    /// What the server says about the change. This is untrusted text as it came:
    /// <see cref="RemoteText.Escape(string, int, bool)"/> makes it fit to be shown in a terminal or logged.
    /// </summary>
    public string Prompt { get; }
}
