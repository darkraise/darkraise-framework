using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

// What a login that succeeded tells the connection: the name of the method that let the user in, "none" when the server asked
// for nothing, and the attempts in order, the last of which was accepted.
[Experimental("DRREMOTE001")]
internal sealed record SshAuthenticationResult(string Method, IReadOnlyList<SshAuthenticationAttempt> Attempts)
{
    // Whether the server accepted a signature with ssh-rsa, for the login or for one step of it.
    public bool UsedSha1 { get; init; }

    // Whether it accepted one of an RSA key that is shorter than Modern takes, with whatever algorithm.
    public bool UsedShortKey { get; init; }
}
