using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

/// <summary>What became of one attempt of a login.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshAuthenticationOutcome
{
    /// <summary>
    /// The server has not judged it. The key could not be read or may not be used; no agent answered, or it signed with something
    /// else than it was asked for; a callback gave nothing; the password has expired and no new one took its place; or the server
    /// did not accept the method when its turn came. <see cref="SshAuthenticationAttempt.WhyNotTried"/> says which.
    /// </summary>
    NotTried,

    /// <summary>The server refused it.</summary>
    Refused,

    /// <summary>The server accepted it and wants something more.</summary>
    PartiallyAccepted,

    /// <summary>The server accepted it and let the user in.</summary>
    Accepted,

    /// <summary>
    /// The server would take the key, and the agent did not sign with it: its user declined, a security key was not touched in
    /// time, or the agent is locked. The server has not judged it, so a later method that has the key in a file still tries it.
    /// No agent is asked for that key again, unless the server accepts something else first and wants more, or the agent was asked
    /// for a signature with SHA-1, which the system it runs on may refuse to everybody.
    /// <see cref="SshAuthenticationAttempt.WhyNotTried"/> has a sentence for it too.
    /// </summary>
    NotSigned,
}
