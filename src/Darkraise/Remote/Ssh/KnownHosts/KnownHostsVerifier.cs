using Darkraise.Logging;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

/// <summary>
/// Judges host keys by <c>known_hosts</c> files, as OpenSSH does, and asks the application about the key of a host that the files
/// do not know. A known host that shows another key is refused without a question, unless <see cref="AsksAboutChangedKeys"/> says
/// otherwise.
/// </summary>
/// <remarks>
/// <para>
/// Make one verifier and give it to all connections of the application. When several connects that share it meet the same new key
/// of the same host at once, one of them asks and the others take its answer. With a verifier for each connect, each would ask.
/// </para>
/// <para>
/// Every file counts for every answer. A key that one of them revokes is refused without a question, even where another one
/// trusts it. A key that one of them lists for the host is accepted. When they list other keys alone for the host, the key has
/// changed and is refused; only with <see cref="AsksAboutChangedKeys"/> is the prompt asked about it. About the key of a host for
/// which they list none the prompt is asked. A file that cannot be read makes no host unknown: the key is refused then.
/// A single line that cannot be read says nothing, and where it is one that should revoke a key for the host, a warning in the
/// log names it.
/// </para>
/// <para>
/// A host may show a certificate over its key. When an authority signed it that a <c>@cert-authority</c> line names for the host,
/// and <see cref="HostKeyContext.CheckCertificate"/> finds nothing wrong with it, the host is trusted without a question,
/// whatever its key is. A certificate that does not count leaves the key to be judged on its own, and the prompt is told what was
/// wrong with it (<see cref="HostKeyPrompt.CertificateProblem"/>). It is told as well when a host that an authority covers has
/// shown none. An authority that is revoked, or whose signatures cannot be checked, vouches for no host but still covers it, and
/// a host whose certificate names a revoked one is refused.
/// </para>
/// <para>
/// An answer that accepts a key holds for what the prompt was told. The files are read again before it counts. When they
/// have come to refuse this one, because another program has revoked it or has stored another key for the host, it is refused for
/// this connect and for those that wait for the answer. When there is still something to ask, but something else, the prompt is
/// asked once more. The answer for one connect is that of another one only when both were to ask the same, and the host has
/// signed in the same way for both (<see cref="HostKeyContext.HostKeyAlgorithm"/>).
/// </para>
/// <para>
/// For every key that is not accepted, <see cref="VerifyAsync"/> throws an <see cref="SshHostKeyException"/>, whose
/// <see cref="SshHostKeyException.Status"/> says what was known, and whose <see cref="SshHostKeyException.KnownKeys"/> are the
/// keys the host is known by. There is no status when a file could not be read, and when the connection offers no algorithm for
/// the bare key and the certificate does not count: nobody is asked about the key then.
/// </para>
/// </remarks>
public sealed class KnownHostsVerifier : IHostKeyVerifier
{
    private readonly KnownHostsFile? _file;
    private readonly Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? _prompt;

    private readonly Lock _gate = new();

    // The questions that are open. Each ends with the answer and what the prompt was told last, or with no answer when whoever
    // asked it went without one.
    private readonly Dictionary<Question, TaskCompletionSource<Outcome>> _open = [];

    /// <summary>Makes a verifier over the user's own file.</summary>
    /// <param name="file">
    /// The file whose keys are trusted and which takes the keys to remember, <see cref="KnownHostsFile.DefaultPath"/> for the one
    /// the user's OpenSSH has. Null, which is how to remember nothing: then a key is accepted once at most.
    /// </param>
    /// <param name="prompt">
    /// <para>
    /// Asked at a first contact (<see cref="HostKeyStatus.Unknown"/>), and with <see cref="AsksAboutChangedKeys"/> also when a
    /// known host shows another key (<see cref="HostKeyStatus.Changed"/>). A callback that answers without a person accepts the
    /// first alone, and only from a host that should not have shown a certificate instead:
    /// <c>prompt is { Status: HostKeyStatus.Unknown, CertificateProblem: null } ? HostKeyAnswer.AcceptAndRemember
    /// : HostKeyAnswer.Reject</c>. Null rejects all, which is the way of a program without a person at it.
    /// </para>
    /// <para>
    /// It runs on the flow of the connect that asks, on whatever thread that is: an application with a user interface moves to
    /// its own thread first. The connect's deadline stands still meanwhile, but the server has a limit of its own, two minutes
    /// for the whole login with OpenSSH, and closes the connection then. The token is cancelled when the connect ends, because
    /// its caller gave up or the host closed the connection. What the prompt answers after that is ignored. What it throws comes
    /// out of the connect unchanged.
    /// </para>
    /// </param>
    public KnownHostsVerifier(
        KnownHostsFile? file,
        Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? prompt = null
    )
    {
        _file = file;
        _prompt = prompt;
    }

    /// <summary>
    /// Whether the prompt is also asked when a known host shows another key (<see cref="HostKeyStatus.Changed"/>), which is what
    /// an attack looks like. The default is false: such a key is refused without a question, also when the host has come to be
    /// known by another key while a question about it was open. A key that is revoked is refused without a question in both
    /// cases.
    /// </summary>
    /// <remarks>
    /// <see cref="HostKeyAnswer.AcceptAndRemember"/> replaces the old key of the same type alone. The host's old keys of other
    /// types stay trusted, and whoever has stolen one of them is still let in. For a host that was installed again the prompt
    /// answers <see cref="HostKeyAnswer.Reject"/>, and the application calls <see cref="KnownHostsFile.RemoveAsync"/> and at once
    /// <see cref="KnownHostsFile.AddAsync"/> with the key that the person has seen.
    /// </remarks>
    public bool AsksAboutChangedKeys { get; init; }

    /// <summary>
    /// Whether the names of hosts are hidden under a hash when their keys are stored, as OpenSSH's option <c>HashKnownHosts</c>
    /// does. The default is false.
    /// </summary>
    public bool HashNewHosts { get; init; }

    /// <summary>
    /// The logger the verifier writes to, or null for none: that of a connection is not used here. It must not block.
    /// </summary>
    public ISimpleLogger? Logger { get; init; }

    /// <summary>
    /// Told when a key that was to be remembered could not be stored, before the connect goes on with the key accepted once. Like
    /// the prompt it runs on the flow of the connect, on whatever thread that is, so an application with a user interface moves
    /// to its own thread. What it throws comes out of the connect unchanged.
    /// </summary>
    public Action<KnownHostsWriteFailure>? WriteFailed { get; init; }

    /// <summary>
    /// More files whose lines count, and which are never written. The default on Linux and macOS is the system's
    /// <c>/etc/ssh/ssh_known_hosts</c> and <c>/etc/ssh/ssh_known_hosts2</c>, so that an administrator's <c>@revoked</c> line
    /// holds for this application too. On Windows it is empty: where OpenSSH is not installed, any user could make the folder
    /// that such a file would be in.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value or one of the files is null.</exception>
    public IReadOnlyList<KnownHostsFile> ReadOnlyFiles
    {
        get;
        init
        {
            ArgumentNullException.ThrowIfNull(value, nameof(ReadOnlyFiles));
            foreach (KnownHostsFile file in value)
            {
                ArgumentNullException.ThrowIfNull(file, nameof(ReadOnlyFiles));
            }

            field = [.. value];
        }
    } = OperatingSystem.IsWindows() ? [] : [new("/etc/ssh/ssh_known_hosts"), new("/etc/ssh/ssh_known_hosts2")];

    // The clock by which a certificate is valid.
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    // All that count, the one for the keys to remember first.
    private IEnumerable<KnownHostsFile> Files => _file is null ? ReadOnlyFiles : ReadOnlyFiles.Prepend(_file);

    /// <inheritdoc/>
    /// <returns>
    /// <see cref="HostKeyDecision.AcceptCertificate"/> when an authority vouches for the key, and
    /// <see cref="HostKeyDecision.Accept"/> when the key itself is trusted. Every other outcome is an exception.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
    /// <exception cref="SshHostKeyException">
    /// The key was not accepted. The status is null when a file could not be read, and the reason is the inner exception then. It
    /// is null too when the connection takes only a certificate from the host and there is none that counts.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        KnownHostsJudgement judgement = await JudgeAsync(context, cancellationToken).ConfigureAwait(false);
        KnownHostsText.LogJudged(Logger, context, judgement);
        while (true)
        {
            if (judgement.Settle() is { } settled)
            {
                return settled;
            }

            if (_prompt is null)
            {
                throw judgement.Refused(context, judgement.Problem);
            }

            var question = new Question(
                KnownHostsFileName.Of(context.Endpoint).Text,
                context.Key,
                context.HostKeyAlgorithm,
                judgement.Problem
            );
            var own = new TaskCompletionSource<Outcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<Outcome>? other;
            lock (_gate)
            {
                if (!_open.TryGetValue(question, out other))
                {
                    _open.Add(question, own);
                }
            }

            Outcome outcome = default;
            if (other is null)
            {
                try
                {
                    (outcome, judgement) = await AskUntilItHoldsAsync(context, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    // Not before the key is in the file: a connect that comes later finds the question or the key.
                    lock (_gate)
                    {
                        _open.Remove(question);
                    }

                    own.SetResult(outcome);
                }
            }
            else
            {
                KnownHostsText.LogWaiting(Logger, context);
                outcome = await other.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                if (Accepts(outcome.Answer))
                {
                    // The other connect has read the files again for the certificate it was shown. This one has another, maybe.
                    judgement = await JudgeAsync(context, cancellationToken).ConfigureAwait(false);
                    if (!judgement.IsQuestion(outcome.Shown!.Status, outcome.Shown.Problem))
                    {
                        continue;
                    }
                }
            }

            if (outcome.Answer is not null)
            {
                return Accepts(outcome.Answer)
                    ? HostKeyDecision.Accept
                    : throw outcome.Shown!.Refused(context, judgement.Problem);
            }
        }
    }

    /// <inheritdoc/>
    /// <returns>
    /// <see cref="SshCertificate.KeyTypes"/> when an authority can vouch for the host, one that is not revoked and whose
    /// signatures can be checked, and then the types of all plain keys that the files list for the host. None when a file could
    /// not be read. A host that has a key and a certificate over it shows the certificate only to a verifier that names its type
    /// here.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="endpoint"/> is null.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async ValueTask<IReadOnlyList<string>> GetKnownKeyTypesAsync(
        RemoteEndpoint endpoint,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        var finding = new KnownHostsFileFinding(endpoint, offered: null);
        try
        {
            foreach (KnownHostsFile file in Files)
            {
                await file.ReadAsync(finding, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (KnownHostsFileStorage.IsFailure(error))
        {
            // There is no key yet that a refusal could name. VerifyAsync reads the files again and refuses.
            return [];
        }

        // Each type once. A certificate in a line without a marker is nobody's key, and no reason to ask the host for one.
        IReadOnlyList<string> certificates = SshCertificate.KeyTypes;
        IEnumerable<string> own = finding.Keys.Select(static key => key.KeyType).Except(certificates);
        return finding.Authorities.Count > 0 ? [.. certificates, .. own] : [.. own];
    }

    // The answer, and what it is about. An answer that accepts holds for what was shown: the person who takes a host for new
    // has not said that its key may change, nor that its certificate may be missing. So the files are read again before it
    // counts, and the question is put once more when they say something else. There is no answer when they have come to settle
    // it: every connect that waits sees that for itself.
    private async Task<(Outcome Outcome, KnownHostsJudgement Judgement)> AskUntilItHoldsAsync(
        HostKeyContext context,
        CancellationToken cancellationToken
    )
    {
        // Somebody may have stored the key since this connect read the files, while it waited for another one's answer.
        KnownHostsJudgement judgement = await JudgeAsync(context, cancellationToken).ConfigureAwait(false);
        while (judgement.Settle() is null)
        {
            KnownHostsJudgement shown = judgement;
            HostKeyAnswer answer = await AskAsync(context, shown, cancellationToken).ConfigureAwait(false);
            var outcome = new Outcome(answer, shown);
            if (!Accepts(answer))
            {
                return (outcome, shown);
            }

            // The answer is given, so a connect that ends now does not take it back: hence no token.
            judgement = await JudgeAsync(context, CancellationToken.None).ConfigureAwait(false);
            if (!judgement.IsQuestion(shown.Status, shown.Problem))
            {
                continue;
            }

            if (answer == HostKeyAnswer.AcceptOnce || await TryStoreAsync(context, shown.Status).ConfigureAwait(false))
            {
                return (outcome, judgement);
            }

            judgement = await JudgeAsync(context, CancellationToken.None).ConfigureAwait(false);
        }

        return (default, judgement);
    }

    private Task<KnownHostsJudgement> JudgeAsync(HostKeyContext context, CancellationToken cancellationToken) =>
        KnownHostsJudgement.ReadAsync(Files, context, AsksAboutChangedKeys, Time, cancellationToken);

    // Ends with the token, whether or not the prompt does: the next connect that waits must be able to ask. What the prompt
    // answers later is dropped, and what it throws later is observed.
    private async Task<HostKeyAnswer> AskAsync(
        HostKeyContext context,
        KnownHostsJudgement judgement,
        CancellationToken cancellationToken
    )
    {
        var prompt = new HostKeyPrompt(context, judgement.Status, judgement.KnownKeys) { CertificateProblem = judgement.Problem };
        Task<HostKeyAnswer> answer = CallAsync(prompt, cancellationToken);
        _ = answer.ContinueWith(
            static ended => ended.Exception,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );
        return await answer.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    // Yields first, so that a prompt that blocks its thread, as one that shows a dialog may do, holds up nothing but itself.
    // Nobody is asked for a connect that has ended by then.
    private async Task<HostKeyAnswer> CallAsync(HostKeyPrompt prompt, CancellationToken cancellationToken)
    {
        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        cancellationToken.ThrowIfCancellationRequested();
        return await _prompt!(prompt, cancellationToken).ConfigureAwait(false);
    }

    // False when the file has come to say something else than was shown, and nothing is stored then. A key that cannot be stored
    // is accepted once.
    private async Task<bool> TryStoreAsync(HostKeyContext context, HostKeyStatus shown)
    {
        if (_file is null)
        {
            return true;
        }

        try
        {
            return await _file.TryAddAsync(context, shown, HashNewHosts).ConfigureAwait(false);
        }
        catch (Exception error) when (KnownHostsFileStorage.IsFailure(error))
        {
            KnownHostsText.LogNotStored(Logger, context, _file, error);
            WriteFailed?.Invoke(new KnownHostsWriteFailure(context, error));
            return true;
        }
    }

    // Of the values of the enumeration two accept, and one that is none of them does not.
    private static bool Accepts(HostKeyAnswer? answer) => answer is HostKeyAnswer.AcceptOnce or HostKeyAnswer.AcceptAndRemember;

    // What connects have to have in common for one of them to ask for all. The status is not among it: it is the same for all
    // that read the files at one time. How the host signed is: a yes to a good signature is none to a broken one.
    private readonly record struct Question(
        string Host,
        SshPublicKey Key,
        SshSignatureAlgorithm? Algorithm,
        HostCertificateProblem? Problem
    );

    // The answer to a question and what the prompt was shown with it. Neither: whoever waits looks for itself.
    private readonly record struct Outcome(HostKeyAnswer? Answer, KnownHostsJudgement? Shown);
}
