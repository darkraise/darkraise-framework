using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

// One method of the options in one login. What it remembers holds for this login alone, while the method's own object serves
// many logins at once.
[Experimental("DRREMOTE001")]
internal abstract class SshAuthenticatorMethod(SshAuthenticatorWalk walk, string name)
{
    public string Name { get; } = name;

    protected SshAuthenticatorWalk Walk { get; } = walk;

    protected SshAuthenticator Authenticator => Walk.Authenticator;

    // Its turn in a walk: tries what it has, as long as the server's latest list names the method, until the server accepts
    // something or nothing is left. Accepted ends the login, PartiallyAccepted starts the walk again, and with anything else it
    // is the next method's turn. The turn may come again, and what the server has accepted is not offered then.
    public abstract Task<SshAuthenticationOutcome> TakeTurnAsync();

    // Notes an attempt that the server has not judged. `why` is a whole sentence, which the user may come to read.
    protected SshAuthenticationOutcome NotTried(string why, SshPublicKey? key = null) =>
        Walk.Record(Name, key, SshAuthenticationOutcome.NotTried, why);
}
