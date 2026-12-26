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
    // What the names of the RSA algorithms with SHA-2 start with (RFC 8332), those for certificates too.
    private const string RsaSha2Prefix = "rsa-sha2-";

    // A security key signs only where it is plugged in, and may want to be touched.
    protected static bool IsSecurityKey(SshPublicKey key) =>
        key.SignatureAlgorithms.Any(static algorithm =>
            algorithm is SshSignatureAlgorithm.SecurityKeyEd25519 or SshSignatureAlgorithm.SecurityKeyEcdsaNistP256
        );

    protected static bool IsAccepted(SshAuthenticationOutcome outcome) =>
        outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted;

    // Why no signature with SHA-1 can come from here, or null when one may. It is asked before the server is, so that no try and no
    // question to the user is spent on one.
    protected virtual string? WhyNoSha1 => null;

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
            return NotTried(WhyNotOffered(offer), offer);
        }

        foreach (SshSignatureAlgorithm algorithm in algorithms)
        {
            if (!Walk.Accepts(Name))
            {
                break;
            }

            // An agent that would not sign with another name of the key leaves the offer open, and this one has its answer.
            if (Walk.HasRefused(offer, algorithm))
            {
                continue;
            }

            if (algorithm == SshSignatureAlgorithm.RsaSha1 && WhyNoSha1 is { } whyNot)
            {
                return NotTried(whyNot, offer);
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
            bool isTaken = outcome is null;
            if (outcome is null)
            {
                (byte[] data, int start) = DataToSign(offer, algorithmName);
                (byte[]? signature, string? fault, bool isDeclined) = await sign(algorithm, data).ConfigureAwait(false);
                if (signature is null)
                {
                    fault ??= $"The key {offer.Key.Fingerprint} did not sign.";
                    if (!isDeclined)
                    {
                        return NotTried(fault, offer);
                    }

                    // An agent says no without a reason. To SHA-1 it may be that of its system, which lets nobody sign so, and
                    // then its user has declined nothing.
                    if (algorithm != SshSignatureAlgorithm.RsaSha1)
                    {
                        Walk.NoteDeclined(offer.Key);
                    }

                    return Walk.Record(Name, offer, SshAuthenticationOutcome.NotSigned, fault);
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
                else if (SshAlgorithms.IsLegacy(offer.Key))
                {
                    SshAuthenticatorLog.SignedWithShortKey(Walk.Link, offer.Key);
                }

                outcome = await Walk.SendAsync(mayReply60: false).ConfigureAwait(false);
            }

            if (outcome is { } verdict && IsAccepted(verdict))
            {
                if (isTaken)
                {
                    Walk.NoteSignature(offer.Key, algorithm);
                }

                return Walk.Record(Name, offer, verdict);
            }

            // The server takes the key with this algorithm and refused the login for another reason, which no other algorithm
            // mends. A yes to SHA-2 also shows that the server is no old one.
            if (isTaken)
            {
                Walk.ForgetKeyWithoutSha1(offer.Key);
                break;
            }

            // At each refusal, because the server may have had enough and hang up at the next one.
            Walk.NoteRefusal(Name, offer, algorithm);
            if (MayWantSha1(offer))
            {
                Walk.NoteKeyWithoutSha1(offer.Key);
            }
        }

        return Walk.Record(Name, offer, SshAuthenticationOutcome.Refused);
    }

    // The algorithms to make the offer with, one after another: none when it is not to be made. Each name that the server refuses
    // is a try, and some servers hang up at the third. So none is spent that is sure to be refused, and nothing is signed with
    // SHA-1 where the server has shown that it takes SHA-2. Two things tell the age of a server: the RSA names among its host key
    // algorithms, and those in its list for logins.
    protected SshSignatureAlgorithm[] AlgorithmsFor(SshAuthenticatorOffer offer)
    {
        SshSignatureAlgorithm[] allowed = AllowedFor(offer);

        // What the server announces decides only between the algorithms of an RSA key. OpenSSH 7.2 and 7.3 announce the RSA ones
        // alone and take the others too, so a key with one algorithm is offered with it whatever the list says.
        if (offer.Key.KeyType != SshAlgorithms.RsaKeyType)
        {
            return allowed;
        }

        IReadOnlyList<string>? announced = Walk.Link.Extensions.SignatureAlgorithms;
        if (offer.Certificate is not null)
        {
            // One refusal is enough to know that a certificate is not taken: the server judges what is in it, not the algorithm.
            // A server that does not announce the algorithms, OpenSSH 7.4 among them, does not have the names for certificates.
            return ShowsSha1Alone
                ? []
                : [.. allowed.Where(algorithm => announced is null || Names(announced, algorithm)).Take(1)];
        }

        if (announced is not null && NamesRsaSha2(announced))
        {
            return [.. allowed.Where(algorithm => Names(announced, algorithm)).Take(1)];
        }

        // OpenSSH since 9.6 announces what it takes from users, so a list without RSA is the word of a server that takes none.
        if (announced is not null && !Names(announced, SshSignatureAlgorithm.RsaSha1))
        {
            return [];
        }

        bool mayUseSha1 = allowed.Contains(SshSignatureAlgorithm.RsaSha1);
        SshSignatureAlgorithm[] withSha2 = [.. allowed.Where(static algorithm => algorithm != SshSignatureAlgorithm.RsaSha1)];
        if (ShowsSha1Alone)
        {
            // One try with SHA-2 is enough to learn that it is refused.
            return mayUseSha1 ? [SshSignatureAlgorithm.RsaSha1] : [.. withSha2.Take(1)];
        }

        bool hostHasSha2 = HasRsaSha2(Walk.Link.HostKeyAlgorithms);
        if (announced is null)
        {
            return hostHasSha2 ? withSha2 : allowed;
        }

        // A list with ssh-rsa alone. OpenSSH 7.4 sends it and takes SHA-2 all the same, and a server of today that wants SHA-1
        // sends it too.
        return mayUseSha1 ? [.. withSha2.Take(1), SshSignatureAlgorithm.RsaSha1]
            : hostHasSha2 ? withSha2
            : [.. withSha2.Take(1)];
    }

    // Whether the server's own RSA key signs with SHA-1 alone, and its list for logins, if there is one, has nothing newer
    // either: OpenSSH before 7.2, and old devices.
    private bool ShowsSha1Alone =>
        Names(Walk.Link.HostKeyAlgorithms, SshSignatureAlgorithm.RsaSha1)
        && !HasRsaSha2(Walk.Link.HostKeyAlgorithms)
        && (
            Walk.Link.Extensions.SignatureAlgorithms is not { } announced
            || (Names(announced, SshSignatureAlgorithm.RsaSha1) && !NamesRsaSha2(announced))
        );

    private static bool Names(IReadOnlyList<string> list, SshSignatureAlgorithm algorithm) =>
        list.Contains(SshSignatureAlgorithms.NameOf(algorithm));

    // Whether the server's list for logins speaks of the algorithms that a plain RSA key has besides ssh-rsa.
    private static bool NamesRsaSha2(IReadOnlyList<string> announced) =>
        Names(announced, SshSignatureAlgorithm.RsaSha512) || Names(announced, SshSignatureAlgorithm.RsaSha256);

    // Whether the names of the host's key exchange show that its software has RSA with SHA-2 at all.
    private static bool HasRsaSha2(IReadOnlyList<string> ofHost) =>
        ofHost.Any(static name => name.StartsWith(RsaSha2Prefix, StringComparison.Ordinal));

    // Whether a refusal of the offer may mean that the server has RSA with SHA-1 alone, which the policy does not let a user
    // sign with: none of the server's lists names RSA with SHA-2.
    private bool MayWantSha1(SshAuthenticatorOffer offer) =>
        offer.Certificate is null
        && offer.Key.KeyType == SshAlgorithms.RsaKeyType
        && !Walk.Link.Algorithms.UserKeys.Contains(SshSignatureAlgorithm.RsaSha1)
        && !(Walk.Link.Extensions.SignatureAlgorithms is { } announced && NamesRsaSha2(announced))
        && !HasRsaSha2(Walk.Link.HostKeyAlgorithms);

    // Why the offer is not made, when AlgorithmsFor has none for it.
    protected string WhyNotOffered(SshAuthenticatorOffer offer)
    {
        if (IsTooShort(offer.Key))
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"The algorithm policy does not allow {offer.Description}: it has {offer.Key.KeySize} bits, and an RSA key "
                    + $"needs {Walk.Link.Algorithms.MinimumRsaKeySize}."
            );
        }

        if (AllowedFor(offer).Length == 0)
        {
            return $"The algorithm policy does not allow {offer.Description}.";
        }

        // The algorithms of these certificates came later than such a server.
        return offer.Certificate is not null && offer.Key.KeyType == SshAlgorithms.RsaKeyType && ShowsSha1Alone
            ? $"The server shows RSA with SHA-1 alone, and no such server takes {offer.Description}."
            : $"The server names no algorithm that the policy allows for {offer.Description}.";
    }

    private bool IsTooShort(SshPublicKey key) =>
        key.KeyType == SshAlgorithms.RsaKeyType && key.KeySize < Walk.Link.Algorithms.MinimumRsaKeySize;

    // What the policy lets the offer be made with, the strongest first, because a key has its algorithms in that order.
    private SshSignatureAlgorithm[] AllowedFor(SshAuthenticatorOffer offer)
    {
        SshAlgorithms policy = Walk.Link.Algorithms;
        if (IsTooShort(offer.Key))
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
