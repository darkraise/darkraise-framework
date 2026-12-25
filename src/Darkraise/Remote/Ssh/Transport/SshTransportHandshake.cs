using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.Transport;

// The connect's side of the first key exchange. The receive loop reads and opens; the flow of ConnectAsync, which runs RunAsync,
// asks the application and decides. The two meet in the task sources below, each of which one side completes once and the other
// waits for. When the connection ends first, whoever waits is woken by that.
[Experimental("DRREMOTE001")]
internal sealed class SshTransportHandshake(SshTransport transport)
{
    // How long the server's KEXINIT is waited for where this side's depends on it.
    private static readonly TimeSpan ServerOfferTimeout = TimeSpan.FromMilliseconds(500);

    // The loop has read the server's identification.
    public TaskCompletionSource Identified { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The connect knows which key types to ask for, so packets may be opened.
    public TaskCompletionSource MayOpen { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The loop has the server's KEXINIT.
    public TaskCompletionSource<KexInit> ServerOffered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The connect has made this side's KEXINIT. SshTransport.StartFirstExchange completes it.
    public TaskCompletionSource<KexInit> Offered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The loop has a host key, and the proof that the server holds its private half. The context is what the verifier judges.
    public TaskCompletionSource<(SshTransportInfo Info, HostKeyContext Context)> KeyProven { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The verifier has accepted that key.
    public TaskCompletionSource KeyAccepted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Both sides' first NEWKEYS have passed.
    public TaskCompletionSource Connected { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Returns when the connection has its keys, and else throws what ended it.
    public async Task<SshTransportInfo> RunAsync(RemoteDeadline deadline)
    {
        IHostKeyVerifier verifier = transport.HostKeyVerifier;
        RemoteEndpoint endpoint = transport.Endpoint;
        await StepAsync(Identified.Task).ConfigureAwait(false);
        IReadOnlyList<string>? knownKeyTypes = await AskAsync(token => verifier.GetKnownKeyTypesAsync(endpoint, token), deadline)
            .ConfigureAwait(false);
        MayOpen.TrySetResult();
        ChaChaPlace chaCha = await PlaceChaChaAsync().ConfigureAwait(false);
        KexInit offer = KexInit.Create(KexLists.Offer(transport.Algorithms, knownKeyTypes ?? [], chaCha));
        transport.StartFirstExchange(offer);

        await StepAsync(KeyProven.Task).ConfigureAwait(false);
        (SshTransportInfo info, HostKeyContext context) = await KeyProven.Task.ConfigureAwait(false);
        TransportLog.Certified(transport.Logger, context);
        TransportLog.Verifying(transport.Logger, context);
        HostKeyDecision decision = await AskAsync(token => verifier.VerifyAsync(context, token), deadline).ConfigureAwait(false);
        RequireAccepted(decision, context);
        TransportLog.Verified(transport.Logger, context);

        // The question is answered. What is waited for from here on is the server.
        deadline.Enter(RemotePhase.KeyExchange, endpoint);
        KeyAccepted.TrySetResult();
        await StepAsync(Connected.Task).ConfigureAwait(false);

        // Who accepted the key alone has not trusted the certificate it may have come in.
        return decision == HostKeyDecision.AcceptCertificate ? info with { HostCertificate = context.Certificate } : info;
    }

    // An Accept is trust in the key itself, also when the key came in a certificate that counts for nothing. Where the policy
    // takes no such key without a certificate it is not enough. A key that was shown alone is always one that the policy takes,
    // for it was agreed on. An AcceptCertificate is trust in the certificate alone, so that one has to hold.
    private void RequireAccepted(HostKeyDecision decision, HostKeyContext context)
    {
        HostCertificateProblem? flaw = decision == HostKeyDecision.AcceptCertificate ? FindFlaw(context) : null;
        string? reason = decision switch
        {
            HostKeyDecision.Accept when context.AllowsBareKey => null,
            HostKeyDecision.Accept =>
                "was accepted, but not the certificate it came in, without which no key of its type is taken",
            HostKeyDecision.AcceptCertificate => flaw is { } problem
                ? $"was accepted for its certificate, which does not hold: {context.Explain(problem)}"
                : null,
            _ => "was not accepted",
        };
        if (reason is not null)
        {
            throw new SshHostKeyException(
                $"The host key of {context.Endpoint}, {context.Key.KeyType} {context.Fingerprint}, {reason}.",
                context
            );
        }
    }

    // Why the certificate that the verifier trusts does not hold, or null. A verifier may have looked at the authority alone,
    // which anyone on the path can name in a certificate of their own. Two things it alone knows and is taken at its word for:
    // that the authority is trusted for this host, and that the certificate names the host, which it may know by another name.
    private HostCertificateProblem? FindFlaw(HostKeyContext context)
    {
        if (context.Certificate is not { } certificate)
        {
            return HostCertificateProblem.Missing;
        }

        HostCertificateProblem problem = context.CheckCertificate([certificate.Authority], transport.Time.GetUtcNow());
        if (problem == HostCertificateProblem.WrongHost && certificate.CriticalOptions.Count > 0)
        {
            // The check names the first problem alone, and this one comes behind the name.
            return HostCertificateProblem.CriticalOption;
        }

        return problem is HostCertificateProblem.None or HostCertificateProblem.WrongHost ? null : problem;
    }

    // Waits until the receive loop has come to a step, or throws what ended the connection before.
    private async Task StepAsync(Task step)
    {
        await Task.WhenAny(step, transport.Ending).ConfigureAwait(false);
        transport.ThrowIfEnded();
    }

    // Only the server's KEXINIT says whether it has strict key exchange, without which ChaCha20 must not be used
    // (CVE-2023-48795). That matters where ChaCha20 leads the offer, for the server would take it. A server that has said nothing
    // in time is offered AES-GCM first, which one that is too old for strict key exchange has.
    private async Task<ChaChaPlace> PlaceChaChaAsync()
    {
        IReadOnlyList<SshCipherAlgorithm> ciphers = transport.Algorithms.Ciphers;
        if (ciphers[0] != SshCipherAlgorithm.ChaCha20Poly1305 || ciphers.Count == 1)
        {
            return ChaChaPlace.AsListed;
        }

        Task first = Task.WhenAny(ServerOffered.Task, transport.Ending);
        await first.WaitAsync(ServerOfferTimeout, transport.Time).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        transport.ThrowIfEnded();
        if (!ServerOffered.Task.IsCompleted)
        {
            return ChaChaPlace.BehindGcm;
        }

        KexInit server = await ServerOffered.Task.ConfigureAwait(false);
        KexLists offer = KexLists.Offer(transport.Algorithms, [], ChaChaPlace.AsListed);
        return KexNegotiation.IsStrict(offer, server.Lists) ? ChaChaPlace.AsListed : ChaChaPlace.Absent;
    }

    // Asks the application something. The deadline stands still, for a person may have to answer, and the loop reads on, so that
    // a server that hangs up is noticed. A callback runs on the pool: one that blocks its thread holds up nobody but itself. When
    // the connection ends first its token is cancelled, and nobody waits for it any more.
    private async Task<T> AskAsync<T>(Func<CancellationToken, ValueTask<T>> ask, RemoteDeadline deadline)
    {
        // Never disposed: it has no timer and no link, and a callback that is left behind may still use its token.
        var ended = new CancellationTokenSource();
        deadline.Pause();
        try
        {
            Task<T> answer = Task.Run(() => ask(ended.Token).AsTask());
            await Task.WhenAny(answer, transport.Ending).ConfigureAwait(false);
            if (!answer.IsCompleted)
            {
                // CancelAsync, because Cancel would run the application's registrations right here.
                Observe(ended.CancelAsync());
                Observe(answer);
                transport.ThrowIfEnded();
            }

            return await answer.ConfigureAwait(false);
        }
        finally
        {
            deadline.Resume();
        }
    }

    // What a task throws that nobody waits for any more is looked at, so that it does not end up as an unobserved exception.
    private static void Observe(Task task) =>
        _ = task.ContinueWith(
            static ended => ended.Exception,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
}
