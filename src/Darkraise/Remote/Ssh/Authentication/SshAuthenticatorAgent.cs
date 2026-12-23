using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Authentication;

// The public key method over the keys of an SSH agent. Whatever the agent does or fails to do ends no login: it is an attempt
// that was not made, and the walk goes on.
[Experimental("DRREMOTE001")]
internal sealed class SshAuthenticatorAgent(
    SshAuthenticatorWalk walk,
    string name,
    SshAgentConnector? connector,
    IReadOnlyList<SshPublicKey>? onlyKeys
) : SshAuthenticatorKeys(walk, name)
{
    // The keys of the agent's first list in this login. One that it lists only later is not offered: an agent that always has a
    // new one and a server that accepts each and wants more would keep the login going for ever.
    private HashSet<SshPublicKey>? _listed;

    public override async Task<SshAuthenticationOutcome> TakeTurnAsync()
    {
        (SshAgentClient? client, IReadOnlyList<SshAgentIdentity> identities, string? fault) = await ListInTimeAsync()
            .ConfigureAwait(false);
        if (client is null)
        {
            return NotTried(fault ?? "No SSH agent answered.");
        }

        try
        {
            return await OfferAllAsync(client, identities).ConfigureAwait(false);
        }
        finally
        {
            Close(client);
        }
    }

    private async Task<SshAuthenticationOutcome> OfferAllAsync(SshAgentClient client, IReadOnlyList<SshAgentIdentity> identities)
    {
        _listed ??= [.. identities.Select(identity => identity.Key)];
        SshAgentIdentity[] wanted =
        [
            .. identities.Where(identity =>
                _listed.Contains(identity.Key) && (onlyKeys is null || onlyKeys.Contains(identity.Key))
            ),
        ];
        if (!Array.Exists(wanted, identity => AlgorithmsFor(identity.Key).Length > 0))
        {
            return NotTried("The SSH agent holds no key that may be used.");
        }

        SshAuthenticationOutcome outcome = SshAuthenticationOutcome.NotTried;
        bool isGone = false;
        foreach (SshAgentIdentity identity in wanted)
        {
            if (isGone || !Walk.Accepts(Name))
            {
                break;
            }

            outcome = await OfferAsync(
                    identity.Key,
                    async (algorithm, data) =>
                    {
                        (byte[]? signature, string? fault, isGone) = await SignAsync(client, identity, algorithm, data)
                            .ConfigureAwait(false);
                        return (signature, fault);
                    }
                )
                .ConfigureAwait(false);
            if (outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted)
            {
                break;
            }
        }

        return outcome;
    }

    // Connects to the agent and asks for its keys. For both together it has as long as the server has for one answer. The walk
    // keeps the time, not the work, because a connector may block its thread.
    private async Task<(SshAgentClient? Client, IReadOnlyList<SshAgentIdentity> Identities, string? Fault)> ListInTimeAsync()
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
            return (null, [], "The SSH agent did not answer in time.");
        }
    }

    private async ValueTask<(SshAgentClient? Client, IReadOnlyList<SshAgentIdentity> Identities, string? Fault)> ListAsync(
        CancellationToken cancellationToken
    )
    {
        SshAgentClient? client = null;
        try
        {
            client = await SshAgentClient.ConnectAsync(connector, Walk.Link.Limits, cancellationToken).ConfigureAwait(false);
            return (client, await client.GetIdentitiesAsync(cancellationToken).ConfigureAwait(false), null);
        }
        catch (Exception e)
        {
            Close(client);
            if (!IsFault(e, cancellationToken))
            {
                throw;
            }

            return (null, [], Describe(e));
        }
    }

    // Has the agent sign, for which it has as long as it needs, because it may be asking its user. It is gone when it will not
    // answer another request either.
    private Task<(byte[]? Signature, string? Fault, bool IsGone)> SignAsync(
        SshAgentClient client,
        SshAgentIdentity identity,
        SshSignatureAlgorithm algorithm,
        byte[] data
    ) =>
        Authenticator.RunAsync<(byte[]? Signature, string? Fault, bool IsGone)>(async token =>
        {
            try
            {
                return (await client.SignAsync(identity, algorithm, data, token).ConfigureAwait(false), null, false);
            }
            catch (Exception e) when (IsFault(e, token))
            {
                return (null, Describe(e), e is not SshAgentException { Reason: not SshAgentError.Unavailable });
            }
        });

    // A cancellation that nobody here asked for is a connector or a stream that gave up by itself.
    private static bool IsFault(Exception error, CancellationToken cancellationToken) =>
        error is SshAgentException || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private static string Describe(Exception error) =>
        error is SshAgentException ? error.Message : "The connection to the SSH agent gave up.";

    // It never throws, and an agent that takes its time to hang up holds nobody up.
    private static void Close(SshAgentClient? client) => _ = client?.DisposeAsync().AsTask();
}
