using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>Asks the application for the password of a user.</summary>
/// <remarks>
/// The host and the user come from the connect's options and never from the server. Show both: on the way through a jump host
/// two servers ask through the same code.
/// </remarks>
/// <param name="Endpoint">The host the password is for. It is not null.</param>
/// <param name="UserName">The user who logs in. It is neither null nor empty.</param>
/// <param name="Attempt">Which question this is in the login, from 1.</param>
/// <exception cref="ArgumentNullException">
/// <paramref name="Endpoint"/> or <paramref name="UserName"/> is null.
/// </exception>
/// <exception cref="ArgumentException"><paramref name="UserName"/> is empty.</exception>
/// <exception cref="ArgumentOutOfRangeException"><paramref name="Attempt"/> is below 1.</exception>
[Experimental("DRREMOTE001")]
public sealed record SshPasswordRequest(RemoteEndpoint Endpoint, string UserName, int Attempt)
{
    /// <summary>The host the password is for, as the connect's options name it.</summary>
    public RemoteEndpoint Endpoint
    {
        get;
        init => field = RequireEndpoint(value);
    } = RequireEndpoint(Endpoint);

    /// <summary>The user who logs in, as the connect's options name them.</summary>
    public string UserName
    {
        get;
        init => field = RequireUserName(value);
    } = RequireUserName(UserName);

    /// <summary>
    /// Which question this is in the login, from 1. Above 1 the password before was not enough, as a rule because the server
    /// refused it. A callback that has only a stored one returns null then: the server counts every refusal and may lock the
    /// account.
    /// </summary>
    public int Attempt
    {
        get;
        init => field = RequireAttempt(value);
    } = RequireAttempt(Attempt);

    private static RemoteEndpoint RequireEndpoint(RemoteEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint, nameof(Endpoint));
        return endpoint;
    }

    private static string RequireUserName(string userName)
    {
        ArgumentException.ThrowIfNullOrEmpty(userName, nameof(UserName));
        return userName;
    }

    private static int RequireAttempt(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attempt, 1, nameof(Attempt));
        return attempt;
    }
}
