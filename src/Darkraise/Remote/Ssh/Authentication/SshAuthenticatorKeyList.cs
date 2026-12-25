using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method over keys that the application has loaded, and keeps. In front of each key stand the certificates
// over it: those that came with its file, and those of the method.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorKeyList(
    SshAuthenticatorWalk walk,
    string name,
    SshPrivateKey[] keys,
    IReadOnlyList<SshCertificate> certificates
) : SshAuthenticatorKeys(walk, name)
{
    public override async Task<SshAuthenticationOutcome> TakeTurnAsync()
    {
        if (keys.Length == 0)
        {
            return NotTried("No key was given.");
        }

        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        foreach ((SshPrivateKey key, SshAuthenticatorOffer offer) in Offers())
        {
            if (!Walk.Accepts(Name))
            {
                break;
            }

            outcome = await OfferAsync(
                    offer,
                    (algorithm, data) => Task.FromResult<(byte[]?, string?, bool)>((key.Sign(algorithm, data), null, false))
                )
                .ConfigureAwait(false);
            if (IsAccepted(outcome))
            {
                break;
            }
        }

        return outcome;
    }

    private IEnumerable<(SshPrivateKey Key, SshAuthenticatorOffer Offer)> Offers()
    {
        foreach (SshPrivateKey key in keys)
        {
            foreach (SshAuthenticatorOffer offer in OffersOf(key.PublicKey, [.. key.Certificates, .. certificates]))
            {
                yield return (key, offer);
            }
        }
    }
}
