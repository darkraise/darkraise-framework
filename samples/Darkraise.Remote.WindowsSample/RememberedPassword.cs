using System.Globalization;
using System.Text;
using Darkraise.Remote.Sample;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Configuration;

namespace Darkraise.Remote.WindowsSample;

/// <summary>
/// The password of the host of one connect, in a store that outlives the program. It goes out once at most: a server counts what
/// it refuses, and may lock the account.
/// </summary>
/// <param name="store">The store.</param>
internal sealed class RememberedPassword(IRemoteSecretStore store) : IPasswordMemory, IDisposable
{
    private const string Password = "password";

    private RemoteSecret? _typed;
    private bool _hasLooked;
    private bool _isStoredSent;
    private bool _isStoredRefused;
    private bool _hasAsked;

    // How many questions had been put when the stored one went out.
    private int _questionsBefore;

    /// <summary>
    /// The name that a host's password has in the store: the user, the address, the port, and the jump hosts on the way, behind
    /// which the same private address is another host. The store takes names that differ only in case for one. Two users may differ
    /// in nothing else, so a capital of theirs is escaped; for a host the case means nothing.
    /// </summary>
    public static string EntryOf(SshResolvedHost host)
    {
        var entry = new StringBuilder();
        foreach (byte unit in Encoding.UTF8.GetBytes(host.Options.UserName))
        {
            _ = unit is >= (byte)'a' and <= (byte)'z' or >= (byte)'0' and <= (byte)'9' or (byte)'.' or (byte)'-' or (byte)'_'
                ? entry.Append((char)unit)
                : entry.Append(CultureInfo.InvariantCulture, $"%{unit:X2}");
        }

        entry.Append('@').Append(AddressOf(host.Options));
        foreach (SshConnectionOptions hop in host.JumpHosts)
        {
            entry.Append(" via ").Append(AddressOf(hop));
        }

        return entry.ToString();

        static string AddressOf(SshConnectionOptions options) =>
            new RemoteEndpoint(options.Host, options.Port).ToString().ToLowerInvariant();
    }

    /// <summary>The command <c>forget</c>: removes what is remembered for a host that is named as for <c>connect</c>.</summary>
    /// <returns>0 when nothing is remembered any more, or 255.</returns>
    public static async Task<int> ForgetAsync(
        SshConfigurationQuery host,
        SshConfiguration configuration,
        IRemoteSecretStore store,
        ITerminal terminal,
        CancellationToken cancellationToken
    )
    {
        try
        {
            // The files say which user, address and port the name stands for.
            string entry = EntryOf(await new SshHostResolver(configuration).ResolveAsync(host, cancellationToken));
            bool isGone = await store.RemoveAsync(entry, cancellationToken);
            string shown = RemoteText.Escape(entry);
            terminal.Show((isGone ? $"The password of {shown} is forgotten." : $"No password of {shown} is remembered.") + "\n");
            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            terminal.Show("cancelled\n");
            return 255;
        }
        catch (Exception failure) when (failure is RemoteException or ArgumentException)
        {
            terminal.Show(failure.Message + "\n");
            return 255;
        }
    }

    /// <inheritdoc />
    public async ValueTask<RemoteSecret?> AskAsync(
        SshResolvedHost host,
        SshPasswordRequest request,
        Questions questions,
        CancellationToken cancellationToken
    )
    {
        if (!_hasLooked)
        {
            _hasLooked = true;
            if (await FindAsync(EntryOf(host), questions, cancellationToken) is { } stored)
            {
                _isStoredSent = true;
                _questionsBefore = questions.Count;
                return stored;
            }
        }

        // A second question in one login says that the password before was refused.
        _isStoredRefused |= _isStoredSent && !_hasAsked && request.Attempt > 1;
        _hasAsked = true;
        RemoteSecret? typed = await questions.AskPasswordAsync(request, cancellationToken);
        _typed?.Dispose();
        // The login disposes what it gets.
        _typed = typed is null ? null : new RemoteSecret(typed.Span);
        return typed;
    }

    /// <inheritdoc />
    public async Task KeepAsync(
        SshResolvedHost host,
        IReadOnlyList<SshAuthenticationAttempt> attempts,
        Questions questions,
        CancellationToken cancellationToken
    )
    {
        SshAuthenticationOutcome? outcome = attempts.LastOrDefault(static attempt => attempt.Method == Password)?.Outcome;
        bool isRight = outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted;
        if (_typed is null || !isRight)
        {
            await DropAsync(host, attempts, questions, cancellationToken);
            return;
        }

        string entry = EntryOf(host);
        try
        {
            await store.SetAsync(entry, _typed, cancellationToken);
            // It has taken the place of the one that was refused, so nothing is left to forget when the shell is lost.
            _isStoredSent = false;
            _isStoredRefused = false;
            questions.Say($"The password of {RemoteText.Escape(entry)} is remembered, until the command forget.");
        }
        catch (Exception failure) when (failure is RemoteException or ArgumentException)
        {
            questions.Say($"The password could not be remembered: {failure.Message}");
        }
    }

    /// <inheritdoc />
    public Task DropRefusedAsync(SshResolvedHost host, IReadOnlyList<SshAuthenticationAttempt>? attempts, Questions questions) =>
        DropAsync(host, attempts, questions, CancellationToken.None);

    public void Dispose() => _typed?.Dispose();

    private async Task DropAsync(
        SshResolvedHost host,
        IReadOnlyList<SshAuthenticationAttempt>? attempts,
        Questions questions,
        CancellationToken cancellationToken
    )
    {
        // Until the person was asked, the only password that went out was the stored one.
        bool isOnlyOne = _isStoredSent && !_hasAsked;
        bool isRefused =
            _isStoredRefused
            || (
                isOnlyOne
                && attempts?.Any(static attempt => attempt is { Method: Password, Outcome: SshAuthenticationOutcome.Refused })
                    == true
            );

        // Another question behind it says that the host has judged it: refused it, or taken it and wants more. Typing a right one
        // again costs less than an account that is locked. Without such a question the host may not have answered yet.
        bool mayBeRefused = attempts is null && isOnlyOne && questions.Count > _questionsBefore;

        // Once: a second connect may follow this one, and what it is refused is another password.
        _isStoredSent = false;
        _isStoredRefused = false;
        if (!isRefused && !mayBeRefused)
        {
            return;
        }

        string what = isRefused ? "was refused" : "may have been refused";
        try
        {
            await store.RemoveAsync(EntryOf(host), cancellationToken);
            questions.Say($"The remembered password {what}, and is forgotten.");
        }
        catch (RemoteException failure)
        {
            questions.Say($"The remembered password {what}, and could not be forgotten: {failure.Message}");
        }
    }

    private async Task<RemoteSecret?> FindAsync(string entry, Questions questions, CancellationToken cancellationToken)
    {
        try
        {
            return await store.GetAsync(entry, cancellationToken);
        }
        catch (Exception failure) when (failure is RemoteException or ArgumentException)
        {
            questions.Say($"No remembered password could be read: {failure.Message}");
            return null;
        }
    }
}
