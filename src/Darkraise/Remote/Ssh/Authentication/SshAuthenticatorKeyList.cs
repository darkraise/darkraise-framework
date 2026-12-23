using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method over keys that the application has loaded, and keeps.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorKeyList(SshAuthenticatorWalk walk, string name, SshPrivateKey[] keys)
    : SshAuthenticatorKeys(walk, name)
{
    public override async Task<SshAuthenticationOutcome> TakeTurnAsync()
    {
        if (keys.Length == 0)
        {
            return NotTried("No key was given.");
        }

        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        foreach (SshPrivateKey key in keys)
        {
            if (!Walk.Accepts(Name))
            {
                break;
            }

            outcome = await OfferAsync(
                    key.PublicKey,
                    (algorithm, data) => Task.FromResult<(byte[]?, string?)>((key.Sign(algorithm, data), null))
                )
                .ConfigureAwait(false);
            if (outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted)
            {
                break;
            }
        }

        return outcome;
    }
}
