using System.Diagnostics.CodeAnalysis;
using Darkraise.Logging;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Ssh.KnownHosts;

/// <summary>
/// Judges host keys by <c>known_hosts</c> files, as OpenSSH does, and asks the application about those that the files do not
/// trust. Unlike OpenSSH by default, it also asks when a known host shows another key.
/// </summary>
/// <remarks>
/// <para>
/// Make one verifier and give it to all connections of the application. When several connects that share it meet the same new key
/// of the same host at once, one of them asks and the others take its answer. With a verifier for each connect, each would ask.
/// </para>
/// <para>
/// Every file counts for every answer. A key that one of them revokes is refused without a question, even where another one
/// trusts it. A key that one of them lists for the host is accepted. For any other key the prompt is asked, and it is told
/// whether the host is new or shows another key than before. A file that cannot be read makes no host unknown: the key is refused
/// then.
/// </para>
/// <para>
/// An answer that accepts a key holds for what the prompt was told. The files are read again before it counts. When they say
/// something else by then, because another program has stored a key for the host, say, the prompt is asked once more, and a key
/// that was revoked meanwhile is refused.
/// </para>
/// <para>
/// For every key that is not accepted, <see cref="VerifyAsync"/> throws an <see cref="SshHostKeyException"/>, whose
/// <see cref="SshHostKeyException.Status"/> says what was known, unless a file could not be read.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class KnownHostsVerifier : IHostKeyVerifier
{
    private readonly KnownHostsFile? _file;
    private readonly Func<HostKeyPrompt, CancellationToken, ValueTask<HostKeyAnswer>>? _prompt;

    private readonly Lock _gate = new();

    // The questions that are open, by the name of the host and its key. Each ends with the answer and the status it was about,
    // or with no answer when whoever asked it went without one.
    private readonly Dictionary<
        (string Host, SshPublicKey Key),
        TaskCompletionSource<(HostKeyAnswer? Answer, HostKeyStatus Status)>
    > _open = [];

    /// <summary>Makes a verifier over the user's own file.</summary>
    /// <param name="file">
    /// The file whose keys are trusted and which takes the keys to remember, <see cref="KnownHostsFile.DefaultPath"/> for the one
    /// the user's OpenSSH has. Null, which is how to remember nothing: then a key is accepted once at most.
    /// </param>
    /// <param name="prompt">
    /// <para>
    /// Asked at a first contact (<see cref="HostKeyStatus.Unknown"/>), and when a known host shows another key
    /// (<see cref="HostKeyStatus.Changed"/>), which is what an attack looks like. A callback that answers without a person
    /// accepts the first alone:
    /// <c>prompt.Status == HostKeyStatus.Unknown ? HostKeyAnswer.AcceptAndRemember : HostKeyAnswer.Reject</c>. Null rejects both,
    /// which is the way of a program without a person at it.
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

    // All that count, the one for the keys to remember first.
    private IEnumerable<KnownHostsFile> Files => _file is null ? ReadOnlyFiles : ReadOnlyFiles.Prepend(_file);

    /// <inheritdoc/>
    /// <returns><see cref="HostKeyDecision.Accept"/>. Every other outcome is an exception.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is null.</exception>
    /// <exception cref="SshHostKeyException">
    /// The key was not accepted. The status is null when a file could not be read, and the reason is the inner exception then.
    /// </exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public async ValueTask<HostKeyDecision> VerifyAsync(HostKeyContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        KnownHostsFileFinding finding = await JudgeAsync(context, cancellationToken).ConfigureAwait(false);
        if (finding.IsKnown)
        {
            return HostKeyDecision.Accept;
        }

        (string, SshPublicKey) question = (KnownHostsFileName.Of(context.Endpoint).Text, context.Key);
        (HostKeyAnswer? Answer, HostKeyStatus Status) outcome = (_prompt is null ? HostKeyAnswer.Reject : null, finding.Status);
        while (outcome.Answer is null)
        {
            TaskCompletionSource<(HostKeyAnswer?, HostKeyStatus)>? other;
            TaskCompletionSource<(HostKeyAnswer?, HostKeyStatus)> own = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                if (!_open.TryGetValue(question, out other))
                {
                    _open.Add(question, own);
                }
            }

            if (other is not null)
            {
                outcome = await other.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            try
            {
                outcome = await AskUntilItHoldsAsync(context, cancellationToken).ConfigureAwait(false);
                if (outcome.Answer is null)
                {
                    return HostKeyDecision.Accept;
                }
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

        return outcome.Answer is HostKeyAnswer.AcceptOnce or HostKeyAnswer.AcceptAndRemember
            ? HostKeyDecision.Accept
            : throw Refused(context, outcome.Status);
    }

    /// <inheritdoc/>
    /// <returns>The types of all keys that the files list for the host, or none when a file could not be read.</returns>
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

        return [.. finding.Keys.Select(static key => key.KeyType).Distinct()];
    }

    // The answer, and the status it is about. An answer that accepts holds for what was shown: the person who takes a host for
    // new has not said that its key may change. So the files are read again before it counts, and the question is put once more
    // when they say something else. The answer is null when one of them lists the key: every connect that waits sees that for
    // itself.
    private async Task<(HostKeyAnswer? Answer, HostKeyStatus Status)> AskUntilItHoldsAsync(
        HostKeyContext context,
        CancellationToken cancellationToken
    )
    {
        // Somebody may have stored the key since this connect read the files, while it waited for another one's answer.
        KnownHostsFileFinding finding = await JudgeAsync(context, cancellationToken).ConfigureAwait(false);
        while (!finding.IsKnown)
        {
            HostKeyStatus shown = finding.Status;
            HostKeyAnswer answer = await AskAsync(context, finding, cancellationToken).ConfigureAwait(false);
            if (answer is not (HostKeyAnswer.AcceptOnce or HostKeyAnswer.AcceptAndRemember))
            {
                return (answer, shown);
            }

            // The answer is given, so a connect that ends now does not take it back: hence no token.
            finding = await JudgeAsync(context, CancellationToken.None).ConfigureAwait(false);
            if (finding.Status != shown)
            {
                continue;
            }

            if (answer == HostKeyAnswer.AcceptOnce || await TryStoreAsync(context, shown).ConfigureAwait(false))
            {
                return (answer, shown);
            }

            finding = await JudgeAsync(context, CancellationToken.None).ConfigureAwait(false);
        }

        return (null, HostKeyStatus.Trusted);
    }

    // What all files say about a key, unless it is that the key is revoked or that a file cannot be read.
    private async Task<KnownHostsFileFinding> JudgeAsync(HostKeyContext context, CancellationToken cancellationToken)
    {
        var finding = new KnownHostsFileFinding(context.Endpoint, context.Key);
        foreach (KnownHostsFile file in Files)
        {
            try
            {
                await file.ReadAsync(finding, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (KnownHostsFileStorage.IsFailure(error))
            {
                throw new SshHostKeyException(
                    $"The host key of {context.Endpoint}, {Describe(context)}, was refused: "
                        + $"{file.Path} could not be read ({error.GetType().Name}).",
                    context,
                    status: null,
                    error
                );
            }
        }

        return finding.RevokedAt is null
            ? finding
            : throw new SshHostKeyException(
                $"The host key of {context.Endpoint}, {Describe(context)}, is revoked by {finding.RevokedAt}.",
                context,
                HostKeyStatus.Revoked
            );
    }

    // Ends with the token, whether or not the prompt does: the next connect that waits must be able to ask. What the prompt
    // answers later is dropped, and what it throws later is observed.
    private async Task<HostKeyAnswer> AskAsync(
        HostKeyContext context,
        KnownHostsFileFinding finding,
        CancellationToken cancellationToken
    )
    {
        Task<HostKeyAnswer> answer = CallAsync(new HostKeyPrompt(context, finding.Status, finding.Keys), cancellationToken);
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
            RemoteDiagnostics.Log(
                Logger,
                LogLevel.Warning,
                $"The host key of {context.Endpoint}, {Describe(context)}, is accepted once: {_file.Path} could not be written.",
                error
            );
            WriteFailed?.Invoke(new KnownHostsWriteFailure(context, error));
            return true;
        }
    }

    private static SshHostKeyException Refused(HostKeyContext context, HostKeyStatus status) =>
        new(
            status == HostKeyStatus.Changed
                ? $"The host {context.Endpoint} is known by other keys and has shown {Describe(context)}, which was not accepted."
                : $"The host {context.Endpoint} is not known and has shown {Describe(context)}, which was not accepted.",
            context,
            status
        );

    // Neither part needs escaping: a key type is printable US-ASCII, or there is no SshPublicKey.
    private static string Describe(HostKeyContext context) => $"{context.Key.KeyType} {context.Fingerprint}";
}
