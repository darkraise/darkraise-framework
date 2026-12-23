using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>What became of one attempt of a login.</summary>
[Experimental("DRREMOTE001")]
public enum SshAuthenticationOutcome
{
    /// <summary>
    /// The server has not judged it. The key could not be read, may not be used or was not signed with; no agent answered; a
    /// callback gave nothing; the password has expired and no new one took its place; or the server did not accept the method
    /// when its turn came. <see cref="SshAuthenticationAttempt.WhyNotTried"/> says which.
    /// </summary>
    NotTried,

    /// <summary>The server refused it.</summary>
    Refused,

    /// <summary>The server accepted it and wants something more.</summary>
    PartiallyAccepted,

    /// <summary>The server accepted it and let the user in.</summary>
    Accepted,
}
