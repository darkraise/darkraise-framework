using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method over the keys and certificates of an SSH agent, and over certificates of the application for keys
// that the agent holds. Whatever the agent does or fails to do ends no login: it is an attempt that was not made, and the
// walk goes on.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorAgent(
    SshAuthenticatorWalk walk,
    string name,
    SshAgentConnector? connector,
    IReadOnlyList<SshPublicKey>? onlyKeys,
    IReadOnlyList<SshCertificate> certificates,
    Func<CancellationToken, Task<SshLoginFiles>>? readFiles,
    Action<SshSecurityKeyWait>? securityKeyWait
) : SshAuthenticatorKeys(walk, name)
{
    // Of how many keys the one attempt for an agent without a usable key says why. An agent may hold a hundred.
    private const int MaxExplained = 3;

    // The keys of the agent's first list in this login. One that it lists only later is not offered, nor is a certificate
    // over it: an agent that always has a new one and a server that accepts each and wants more would keep the login going
    // for ever.
    private HashSet<SshPublicKey>? _listed;

    // What the files of the host hold in this login, once they were read.
    private SshLoginFiles? _files;

    public override async Task<SshAuthenticationOutcome> TakeTurnAsync()
    {
        Listing listing = await ListInTimeAsync().ConfigureAwait(false);
        if (listing.Client is not { } client)
        {
            return NotTried(listing.Fault ?? "No SSH agent answered.");
        }

        try
        {
            SshAuthenticatorLog.AgentConnected(Walk.Link, listing.IsBound);
            return await OfferAllAsync(client, listing.Identities).ConfigureAwait(false);
        }
        finally
        {
            Close(client);
        }
    }

    private async Task<SshAuthenticationOutcome> OfferAllAsync(SshAgentClient client, IReadOnlyList<SshAgentIdentity> identities)
    {
        if (readFiles is not null)
        {
            _files ??= await Authenticator
                .RunAsync(token => new ValueTask<SshLoginFiles>(readFiles(token)))
                .ConfigureAwait(false);
        }

        // Without a public half in the files no key may be used, where null would mean every key of the agent.
        IReadOnlyList<SshPublicKey>? named = onlyKeys is null ? null : _files?.PublicHalves ?? onlyKeys;
        _listed ??= [.. identities.Select(identity => identity.Key)];
        SshAgentIdentity[] wanted =
        [
            .. identities.Where(identity =>
                _listed.Contains(identity.Key) && (named is null || named.Contains(identity.Key)) && !IsPassedOver(identity)
            ),
        ];

        // Nobody touches a security key while another key would do.
        List<AgentOffer> offers =
        [
            .. OffersOf(wanted.Where(identity => !IsSecurityKey(identity.Key))),
            .. OffersOf(wanted.Where(identity => IsSecurityKey(identity.Key))),
        ];
        if (!offers.Exists(offer => AlgorithmsFor(offer.Shown).Length > 0))
        {
            IEnumerable<string> reasons = offers.Take(MaxExplained).Select(offer => WhyNotOffered(offer.Shown));
            return NotTried(string.Join(' ', reasons.Prepend("The SSH agent holds no key that may be used.")));
        }

        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        bool isGone = false;
        foreach (AgentOffer offer in offers)
        {
            if (isGone || !Walk.Accepts(Name))
            {
                break;
            }

            if (Walk.HasDeclined(offer.Shown.Key))
            {
                continue;
            }

            outcome = await OfferAsync(
                    offer.Shown,
                    async (algorithm, data) =>
                    {
                        Signing signing = await SignAsync(client, offer.Signer, algorithm, data).ConfigureAwait(false);
                        isGone = signing.IsGone;
                        return (signing.Signature, signing.Fault, signing.IsDeclined);
                    }
                )
                .ConfigureAwait(false);
            if (IsAccepted(outcome))
            {
                break;
            }
        }

        return outcome;
    }

    // A certificate that nobody logs in with is no attempt: one of a host, and one that is damaged, which the agent's list has as
    // a key of the certificate's type.
    private static bool IsPassedOver(SshAgentIdentity identity) =>
        identity.Certificate is { } certificate
            ? certificate.Role != SshCertificateRole.User
            : SshCertificate.KeyTypes.Contains(identity.Key.KeyType);

    // Certificates first: the agent's own in its order, and then those of the application that it does not have, each over a key
    // that it lists by itself, by which it is asked to sign. Behind them the keys, in the agent's order.
    private List<AgentOffer> OffersOf(IEnumerable<SshAgentIdentity> identities)
    {
        List<AgentOffer> offers = [];
        List<SshAgentIdentity> keys = [];
        foreach (SshAgentIdentity identity in identities)
        {
            if (identity.Certificate is null)
            {
                keys.Add(identity);
            }
            else
            {
                offers.Add(new AgentOffer(new SshAuthenticatorOffer(identity.Key, identity.Certificate), identity));
            }
        }

        foreach (SshCertificate certificate in _files?.Certificates ?? certificates)
        {
            if (
                keys.Find(identity => identity.Key.Equals(certificate.Key)) is { } holder
                && !offers.Exists(offer => offer.Shown.Blob.Span.SequenceEqual(certificate.Blob.Span))
            )
            {
                offers.Add(new AgentOffer(new SshAuthenticatorOffer(certificate.Key, certificate), holder));
            }
        }

        offers.AddRange(keys.Select(identity => new AgentOffer(new SshAuthenticatorOffer(identity.Key), identity)));
        return offers;
    }

    // Connects to the agent, has it bind the connection to this session, and asks for its keys. For all of that together it
    // has as long as the server has for one answer. The walk keeps the time, not the work, because a connector may block its
    // thread.
    private async Task<Listing> ListInTimeAsync()
    {
        using var limit = new RemoteDeadline(
            Walk.Options.RoundTripTimeout,
            RemotePhase.Authentication,
            Walk.Link.Endpoint,
            Walk.Link.Time,
            CancellationToken.None
        );
        try
        {
            return await Authenticator.RunAsync(ListAsync, static late => Close(late.Client), limit).ConfigureAwait(false);
        }
        catch (RemoteTimeoutException e) when (limit.IsExpired && !ReferenceEquals(e, Authenticator.Cause))
        {
            return new Listing(null, [], IsBound: false, "The SSH agent did not answer in time.");
        }
    }

    private async ValueTask<Listing> ListAsync(CancellationToken cancellationToken)
    {
        ISshPacketLink link = Walk.Link;
        SshAgentClient? client = null;
        try
        {
            (Stream agent, bool isBound) = await SshAgentBinding
                .OpenAsync(
                    connector ?? SshAgentConnector.Default,
                    link.HostKeyBlob,
                    link.SessionId,
                    link.HostKeySignature,
                    forwarding: false,
                    link.Limits,
                    cancellationToken
                )
                .ConfigureAwait(false);
            client = SshAgentClient.Over(agent, link.Limits);
            return new Listing(
                client,
                await client.GetIdentitiesAsync(cancellationToken).ConfigureAwait(false),
                isBound,
                Fault: null
            );
        }
        catch (Exception e)
        {
            Close(client);
            if (!IsFault(e, cancellationToken))
            {
                throw;
            }

            return new Listing(null, [], IsBound: false, Describe(e));
        }
    }

    // Has the agent sign. For a security key the application is told first, so that it can tell its user to touch the key, and is
    // told again when the wait is over, in whatever way it ended.
    private async Task<Signing> SignAsync(
        SshAgentClient client,
        SshAgentIdentity signer,
        SshSignatureAlgorithm algorithm,
        byte[] data
    )
    {
        if (!IsSecurityKey(signer.Key))
        {
            return await AskToSignAsync(client, signer, algorithm, data).ConfigureAwait(false);
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SshAuthenticatorLog.SecurityKeyWaitBegun(Walk.Link, signer.Key);
        try
        {
            if (securityKeyWait is { } callback)
            {
                var wait = new SshSecurityKeyWait(
                    Walk.Link.Endpoint,
                    Walk.Options.UserName,
                    signer.Key,
                    signer.Comment,
                    completion.Task
                );
                await Authenticator
                    .AskAsync(_ =>
                    {
                        callback(wait);
                        return ValueTask.FromResult(true);
                    })
                    .ConfigureAwait(false);
            }

            return await AskToSignAsync(client, signer, algorithm, data).ConfigureAwait(false);
        }
        finally
        {
            completion.SetResult();
            SshAuthenticatorLog.SecurityKeyWaitEnded(Walk.Link, signer.Key);
        }
    }

    // The agent has as long as it needs, because it may be asking its user. It is gone when it will not answer another request
    // either.
    private Task<Signing> AskToSignAsync(
        SshAgentClient client,
        SshAgentIdentity signer,
        SshSignatureAlgorithm algorithm,
        byte[] data
    ) =>
        Authenticator.RunAsync(async token =>
        {
            try
            {
                byte[] signature = await client.SignAsync(signer, algorithm, data, token).ConfigureAwait(false);
                return new Signing(signature, Fault: null, IsDeclined: false, IsGone: false);
            }
            catch (Exception e) when (IsFault(e, token))
            {
                SshAgentError reason = (e as SshAgentException)?.Reason ?? SshAgentError.Unavailable;
                return new Signing(
                    null,
                    Describe(e),
                    IsDeclined: reason == SshAgentError.Refused,
                    IsGone: reason == SshAgentError.Unavailable
                );
            }
        });

    // A cancellation that nobody here asked for is a connector or a stream that gave up by itself.
    private static bool IsFault(Exception error, CancellationToken cancellationToken) =>
        error is SshAgentException || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static string Describe(Exception error) =>
        error is SshAgentException ? error.Message : "The connection to the SSH agent gave up.";

    // It never throws, and an agent that takes its time to hang up holds nobody up.
    private static void Close(SshAgentClient? client) => _ = client?.DisposeAsync().AsTask();

    // What is shown to the server, and the identity by which the agent finds the key that signs for it.
    private readonly record struct AgentOffer(SshAuthenticatorOffer Shown, SshAgentIdentity Signer);

    // The agent's list and the connection it came over, or why there is none.
    private readonly record struct Listing(
        SshAgentClient? Client,
        IReadOnlyList<SshAgentIdentity> Identities,
        bool IsBound,
        string? Fault
    );

    // A signature blob, or why there is none: the agent said no, or something is wrong with it.
    private readonly record struct Signing(byte[]? Signature, string? Fault, bool IsDeclined, bool IsGone);
}
