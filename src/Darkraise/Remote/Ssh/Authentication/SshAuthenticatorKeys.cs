using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method in one login (RFC 4252 section 7), whoever holds the keys. What goes to the server is an offer: the
// public half of a key and an algorithm. The server says first whether it would take it, and only then is the key used, which
// may ask its owner for a passphrase or a touch.
[Experimental("DRREMOTE001")]
internal abstract class SshAuthenticatorKeys(SshAuthenticatorWalk walk, string name) : SshAuthenticatorMethod(walk, name)
{
    private const string RsaKeyType = "ssh-rsa";

    // Offers a key with one algorithm after another. `sign` returns the signature blob over the data, or why there is none.
    protected async Task<SshAuthenticationOutcome> OfferAsync(
        SshPublicKey key,
        Func<SshSignatureAlgorithm, byte[], Task<(byte[]? Signature, string? Fault)>> sign
    )
    {
        // The key has its attempt already: refused earlier in this walk, or accepted earlier in the login.
        if (Walk.HasJudged(key))
        {
            return SshAuthenticationOutcome.NotTried;
        }

        SshSignatureAlgorithm[] algorithms = AlgorithmsFor(key);
        if (algorithms.Length == 0)
        {
            return NotTried($"The algorithm policy does not allow the key {key.Fingerprint}.", key);
        }

        foreach (SshSignatureAlgorithm algorithm in algorithms)
        {
            if (!Walk.Accepts(Name))
            {
                break;
            }

            string algorithmName = SshSignatureAlgorithms.NameOf(algorithm);
            SshAuthenticationOutcome? outcome = await QueryAsync(key, algorithmName).ConfigureAwait(false);
            if (outcome is null)
            {
                (byte[] data, int start) = DataToSign(key, algorithmName);
                (byte[]? signature, string? fault) = await sign(algorithm, data).ConfigureAwait(false);
                if (signature is null)
                {
                    return NotTried(fault ?? $"The key {key.Fingerprint} did not sign.", key);
                }

                WireBuffer request = Authenticator.NewMessage();
                request.WriteBytes(data.AsSpan(start));
                request.WriteString(signature);
                outcome = await Walk.SendAsync(mayReply60: false).ConfigureAwait(false);
            }

            if (outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted)
            {
                return Walk.Record(Name, key, outcome.Value);
            }
        }

        return Walk.Record(Name, key, SshAuthenticationOutcome.Refused);
    }

    // The algorithms to offer the key with, one after another: none when it may not be used.
    protected SshSignatureAlgorithm[] AlgorithmsFor(SshPublicKey key)
    {
        SshAlgorithms policy = Walk.Link.Algorithms;
        if (key.KeyType == RsaKeyType && key.KeySize < policy.MinimumRsaKeySize)
        {
            return [];
        }

        // A key has them in the order of their strength.
        SshSignatureAlgorithm[] allowed = [.. key.SignatureAlgorithms.Where(algorithm => policy.UserKeys.Contains(algorithm))];

        // What the server announces decides only between the algorithms of an RSA key. OpenSSH 7.2 and 7.3 announce the RSA
        // ones alone and take the others too, and 7.4 leaves the RSA ones out although it has them. So a key with one algorithm
        // is offered with it whatever the list says, and a list without RSA is as good as none.
        IReadOnlyList<string>? announced = Walk.Link.Extensions.SignatureAlgorithms;
        if (
            key.SignatureAlgorithms.Count == 1
            || announced is null
            || !key.SignatureAlgorithms.Any(algorithm => announced.Contains(SshSignatureAlgorithms.NameOf(algorithm)))
        )
        {
            return allowed;
        }

        return [.. allowed.Where(algorithm => announced.Contains(SshSignatureAlgorithms.NameOf(algorithm))).Take(1)];
    }

    // Asks whether the server would take the key. Null: it would.
    private async Task<SshAuthenticationOutcome?> QueryAsync(SshPublicKey key, string algorithm)
    {
        WireBuffer query = Walk.NewRequest(Name);
        SshAuthenticatorMessages.WriteKey(query, isSigned: false, algorithm, key.Blob.Span);
        SshAuthenticationOutcome? outcome = await Walk.SendAsync(mayReply60: true).ConfigureAwait(false);
        if (outcome is not null)
        {
            return outcome;
        }

        // A server that answers for another key wants a signature that it was not offered.
        byte[] blob = Authenticator.Read(
            static (answer, _, endpoint) => SshAuthenticatorMessages.ReadPublicKeyOk(answer.Span, endpoint)
        );
        if (!key.Blob.Span.SequenceEqual(blob))
        {
            throw Authenticator.Breach(
                new RemoteProtocolException("The server answered for another key than it was asked about.", Walk.Link.Endpoint)
            );
        }

        return null;
    }

    // The id of the session, and the request that starts at `Start` and wants only the signature. The array is no rented one,
    // because an agent that nobody waits for any more may still read it.
    private (byte[] Data, int Start) DataToSign(SshPublicKey key, string algorithm)
    {
        using var data = new WireBuffer();
        data.WriteString(Walk.Link.SessionId.Span);
        int start = data.Length;
        SshAuthenticatorMessages.WriteRequest(data, Walk.Options.UserName, Name);
        SshAuthenticatorMessages.WriteKey(data, isSigned: true, algorithm, key.Blob.Span);
        return (data.Span.ToArray(), start);
    }
}
