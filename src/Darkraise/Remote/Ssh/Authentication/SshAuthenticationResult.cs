using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Authentication;

// What a login that succeeded tells the connection: the name of the method that let the user in, "none" when the server asked
// for nothing, and the attempts in order, the last of which was accepted.
[Experimental("DRREMOTE001")]
internal sealed record SshAuthenticationResult(string Method, IReadOnlyList<SshAuthenticationAttempt> Attempts);
