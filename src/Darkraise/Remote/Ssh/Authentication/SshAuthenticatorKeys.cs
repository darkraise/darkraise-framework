using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method in one login (RFC 4252 section 7), whoever holds the keys. What goes to the server is an offer: the
// public half of a key, or a certificate over it, and an algorithm. The server says first whether it would take it, and only then
// is the key used, which may ask its owner for a passphrase or a touch.
[Experimental("DRREMOTE001")]
internal abstract class SshAuthenticatorKeys(SshAuthenticatorWalk walk, string name) : SshAuthenticatorMethod(walk, name)
{
    private const string RsaKeyType = "ssh-rsa";

    // What the names of the RSA algorithms with SHA-2 start with (RFC 8332), those for certificates too.
    private const string RsaSha2Prefix = "rsa-sha2-";

    // A security key signs only where it is plugged in, and may want to be touched.
    protected static bool IsSecurityKey(SshPublicKey key) =>
        key.SignatureAlgorithms.Any(static algorithm =>
            algorithm is SshSignatureAlgorithm.SecurityKeyEd25519 or SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
        );

    protected static bool IsAccepted(SshAuthenticationOutcome outcome) =>
        outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted;

    // Signs with a key at hand. A system that lets nobody sign with SHA-1 is no fault of the login: the key is passed over, and
    // the next one may do.
    protected static (byte[]? Signature, string? Fault, bool IsDeclined) SignWith(
        SshPrivateKey key,
        SshSignatureAlgorithm algorithm,
        byte[] data
    )
    {
        try
        {
            return (key.Sign(algorithm, data), null, false);
        }
        catch (SshKeyException e)
        {
            return (null, e.Message, false);
        }
    }

    // What there is to show of a key: each of the certificates that a user can log in with and that is over this key, once, and
    // behind them the key itself. The others are passed over, which is no attempt.
    protected static List<SshAuthenticatorOffer> OffersOf(SshPublicKey key, IEnumerable<SshCertificate> certificates)
    {
        List<SshAuthenticatorOffer> offers = [];
        foreach (SshCertificate certificate in certificates)
        {
            if (
                certificate.Role == SshCertificateRole.User
                && certificate.Key.Equals(key)
                && !offers.Exists(offer => offer.Blob.Span.SequenceEqual(certificate.Blob.Span))
            )
            {
                offers.Add(new SshAuthenticatorOffer(key, certificate));
            }
        }

        offers.Add(new SshAuthenticatorOffer(key));
        return offers;
    }

    // Makes an offer with one algorithm after another. `sign` returns the signature blob over the data, or why there is none, and
    // whether that is because the key's holder said no.
    protected async Task<SshAuthenticationOutcome> OfferAsync(
        SshAuthenticatorOffer offer,
        Func<SshSignatureAlgorithm, byte[], Task<(byte[]? Signature, string? Fault, bool IsDeclined)>> sign
    )
    {
        // It has its attempt already: refused earlier in this walk, or its key accepted earlier in the login.
        if (Walk.HasJudged(offer))
        {
            return SshAuthenticationOutcome.NotTried;
        }

        SshSignatureAlgorithm[] algorithms = AlgorithmsFor(offer);
        if (algorithms.Length == 0)
        {
            return NotTried(
                AllowedFor(offer).Length == 0
                    ? $"The algorithm policy does not allow {offer.Description}."
                    : $"The server names no algorithm that the policy allows for {offer.Description}.",
                offer
            );
        }

        foreach (SshSignatureAlgorithm algorithm in algorithms)
        {
            if (!Walk.Accepts(Name))
            {
                break;
            }

            string algorithmName = offer.Certificate is null
                ? SshSignatureAlgorithms.NameOf(algorithm)
                : SshSignatureAlgorithms.CertificateNameOf(algorithm);
            WireBuffer query = Walk.NewRequest(Name);
            SshAuthenticatorMessages.WriteKey(query, isSigned: false, algorithmName, offer.Blob.Span);
            if (query.Length > SshAuthenticator.MaxMessageLength)
            {
                return NotTried(TooLong(offer, query.Length), offer);
            }

            SshAuthenticationOutcome? outcome = await QueryAsync(offer).ConfigureAwait(false);
            if (outcome is null)
            {
                (byte[] data, int start) = DataToSign(offer, algorithmName);
                (byte[]? signature, string? fault, bool isDeclined) = await sign(algorithm, data).ConfigureAwait(false);
                if (signature is null)
                {
                    fault ??= $"The key {offer.Key.Fingerprint} did not sign.";
                    return isDeclined
                        ? Walk.Record(Name, offer, SshAuthenticationOutcome.NotSigned, fault)
                        : NotTried(fault, offer);
                }

                WireBuffer request = Authenticator.NewMessage();
                request.WriteBytes(data.AsSpan(start));
                request.WriteString(signature);
                if (request.Length > SshAuthenticator.MaxMessageLength)
                {
                    return NotTried(TooLong(offer, request.Length), offer);
                }

                if (algorithm == SshSignatureAlgorithm.RsaSha1)
                {
                    SshAuthenticatorLog.SignedWithSha1(Walk.Link, offer.Key);
                }

                outcome = await Walk.SendAsync(mayReply60: false).ConfigureAwait(false);
            }

            if (outcome is { } verdict && IsAccepted(verdict))
            {
                return Walk.Record(Name, offer, verdict);
            }

            // At the first refusal, because the server may have had enough and hang up at the next one.
            if (MayWantSha1(offer))
            {
                Walk.NoteKeyWithoutSha1(offer.Key);
            }
        }

        return Walk.Record(Name, offer, SshAuthenticationOutcome.Refused);
    }

    // The algorithms to make the offer with, one after another: none when it is not to be made.
    protected SshSignatureAlgorithm[] AlgorithmsFor(SshAuthenticatorOffer offer)
    {
        SshSignatureAlgorithm[] allowed = AllowedFor(offer);

        // What the server announces decides only between the algorithms of an RSA key. OpenSSH 7.2 and 7.3 announce the RSA ones
        // alone and take the others too, so a key with one algorithm is offered with it whatever the list says.
        if (offer.Key.SignatureAlgorithms.Count == 1)
        {
            return allowed;
        }

        // OpenSSH 7.4 leaves the RSA algorithms with SHA-2 out of its list although it has them, so for a key a list without
        // them is as good as none. It does not have the names under which RSA certificates are offered: they came later.
        IReadOnlyList<string>? announced = Walk.Link.Extensions.SignatureAlgorithms;
        if (announced is not null && (offer.Certificate is not null || NamesRsaSha2(announced)))
        {
            return [.. allowed.Where(algorithm => announced.Contains(SshSignatureAlgorithms.NameOf(algorithm))).Take(1)];
        }

        // One refusal is enough to know that a certificate is not taken: the server judges what is in it, not the algorithm.
        if (offer.Certificate is not null)
        {
            return [.. allowed.Take(1)];
        }

        // A server whose own RSA key signs with SHA-1 alone has no other RSA algorithm. Each name it does not know is a refusal
        // to it, and some hang up at the third. One that names no RSA algorithm for its host key may only have no such key.
        IReadOnlyList<string> ofHost = Walk.Link.HostKeyAlgorithms;
        return
            allowed.Contains(SshSignatureAlgorithm.RsaSha1)
            && ofHost.Contains(SshSignatureAlgorithms.NameOf(SshSignatureAlgorithm.RsaSha1))
            && !HasRsaSha2(ofHost)
            ? [SshSignatureAlgorithm.RsaSha1]
            : allowed;
    }

    // Whether the server's list for logins speaks of the algorithms that a plain RSA key has besides ssh-rsa.
    private static bool NamesRsaSha2(IReadOnlyList<string> announced) =>
        announced.Contains(SshSignatureAlgorithms.NameOf(SshSignatureAlgorithm.RsaSha512))
        || announced.Contains(SshSignatureAlgorithms.NameOf(SshSignatureAlgorithm.RsaSha256));

    // Whether the names of the host's key exchange show that its software has RSA with SHA-2 at all.
    private static bool HasRsaSha2(IReadOnlyList<string> ofHost) =>
        ofHost.Any(static name => name.StartsWith(RsaSha2Prefix, StringComparison.Ordinal));

    // Whether a refusal of the offer may mean that the server has RSA with SHA-1 alone, which the policy does not let a user
    // sign with: none of the server's lists names RSA with SHA-2.
    private bool MayWantSha1(SshAuthenticatorOffer offer) =>
        offer.Certificate is null
        && offer.Key.KeyType == RsaKeyType
        && !Walk.Link.Algorithms.UserKeys.Contains(SshSignatureAlgorithm.RsaSha1)
        && !(Walk.Link.Extensions.SignatureAlgorithms is { } announced && NamesRsaSha2(announced))
        && !HasRsaSha2(Walk.Link.HostKeyAlgorithms);

    // What the policy lets the offer be made with, the strongest first, because a key has its algorithms in that order.
    private SshSignatureAlgorithm[] AllowedFor(SshAuthenticatorOffer offer)
    {
        SshAlgorithms policy = Walk.Link.Algorithms;
        if (offer.Key.KeyType == RsaKeyType && offer.Key.KeySize < policy.MinimumRsaKeySize)
        {
            return [];
        }

        IReadOnlyList<SshSignatureAlgorithm> listed = offer.Certificate is null
            ? policy.UserKeys
            : policy.UserCertificatesInEffect;
        return [.. offer.Key.SignatureAlgorithms.Where(algorithm => listed.Contains(algorithm))];
    }

    private static string TooLong(SshAuthenticatorOffer offer, int length) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"The request with {offer.Description} has {length} bytes, and a message of the login holds "
                + $"{SshAuthenticator.MaxMessageLength} at most."
        );

    // Sends the question that was written, whether the server would take the offer. Null: it would.
    private async Task<SshAuthenticationOutcome?> QueryAsync(SshAuthenticatorOffer offer)
    {
        SshAuthenticationOutcome? outcome = await Walk.SendAsync(mayReply60: true).ConfigureAwait(false);
        if (outcome is not null)
        {
            return outcome;
        }

        // A server that answers for another key wants a signature that it was not offered.
        byte[] blob = Authenticator.Read(
            static (answer, _, endpoint) => SshAuthenticatorMessages.ReadPublicKeyOk(answer.Span, endpoint)
        );
        if (!offer.Blob.Span.SequenceEqual(blob))
        {
            throw Authenticator.Breach(
                new RemoteProtocolException("The server answered for another key than it was asked about.", Walk.Link.Endpoint)
            );
        }

        return null;
    }

    // The id of the session, and the request that starts at `Start` and wants only the signature. The array is no rented one,
    // because an agent that nobody waits for any more may still read it.
    //
    // For a server that takes it, the request names the key that the host has proved itself with. So the signature is worth
    // nothing to another host, and an agent that holds a key to certain hosts can see which one it signs for.
    private (byte[] Data, int Start) DataToSign(SshAuthenticatorOffer offer, string algorithm)
    {
        ISshPacketLink link = Walk.Link;
        bool isHostBound = link.Extensions.HostBoundPublicKey && !link.HostKeyBlob.IsEmpty;
        using var data = new WireBuffer();
        data.WriteString(link.SessionId.Span);
        int start = data.Length;
        SshAuthenticatorMessages.WriteRequest(
            data,
            Walk.Options.UserName,
            isHostBound ? SshAuthenticatorMessages.HostBoundPublicKey : Name
        );
        SshAuthenticatorMessages.WriteKey(data, isSigned: true, algorithm, offer.Blob.Span);
        if (isHostBound)
        {
            data.WriteString(link.HostKeyBlob.Span);
        }

        return (data.Span.ToArray(), start);
    }
}
