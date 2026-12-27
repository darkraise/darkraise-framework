using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;
using Darkraise.Tests.Remote.Ssh.KnownHosts;

namespace Darkraise.Tests.Remote;

// README:secret-login
// The passwords of a connection and of its jump hosts. It lives as long as the connection, for each reconnect asks again.
internal sealed class LoginSecrets(IRemoteSecretStore store, LoginDialogs user) : IDisposable
{
    private const int MaxAttempts = 3;
    private readonly ConcurrentDictionary<string, Held> _held = new();
    private readonly Lock _gate = new();
    private bool _isDisposed;

    public SshPasswordAuthentication Login => new(FindAsync) { ChangePassword = ChangeAsync, MaxAttempts = MaxAttempts };

    // After each login: offers what was typed for it, once, and only what is known to be right. Throws what the store throws.
    public async Task KeepAsync(SshConnectionOptions options, SshConnectionInfo info, CancellationToken cancellationToken)
    {
        SshAuthenticationAttempt? last = info.AuthenticationAttempts.LastOrDefault(attempt => attempt.Method == "password");
        bool isAccepted = last?.Outcome is SshAuthenticationOutcome.Accepted or SshAuthenticationOutcome.PartiallyAccepted;
        string target = EntryOf(options.UserName, new RemoteEndpoint(options.Host, options.Port));
        _ = last?.Outcome is SshAuthenticationOutcome.Refused && _held.ContainsKey(target) ? Refuse(target) : null;
        foreach ((string entry, Held held) in _held)
        {
            if (held is { IsTyped: true, Password: { } typed } && (entry != target || isAccepted))
            {
                _held[entry] = held with { IsTyped = false, IsLast = false };
                using var copy = new RemoteSecret(typed.Span);
                // Nobody reports what a jump host accepted. It would have asked again after a wrong password, but for the last.
                bool isRight = entry == target || !held.IsLast;
                bool isWanted = isRight && await user.AskWhetherToKeepAsync(entry, cancellationToken);
                if (isRight && held.IsStoredRefused)
                {
                    await store.RemoveAsync(entry, cancellationToken);
                }
                if (isWanted)
                {
                    await store.SetAsync(entry, copy, cancellationToken);
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _isDisposed = true;
            _held.Values.ToList().ForEach(static held => held.Password?.Dispose());
        }
    }

    private static string EntryOf(string userName, RemoteEndpoint host) => $"{Uri.EscapeDataString(userName)}@{host}";

    private async ValueTask<RemoteSecret?> FindAsync(SshPasswordRequest request, CancellationToken token)
    {
        string entry = EntryOf(request.UserName, request.Endpoint);
        bool isRefused = _held.GetOrAdd(entry, new Held(null)).IsLast || request.Attempt > 1;
        Held held = isRefused ? Refuse(entry) : _held[entry];
        RemoteSecret? known = held.Password is { } password ? new RemoteSecret(password.Span) : null;
        if (known is null && !held.IsStoredRefused)
        {
            try
            {
                known = await store.GetAsync(entry, token);
            }
            catch (Exception e) when (e is RemoteException or ArgumentException)
            {
                // What leaves a callback ends the connect. A store that fails counts as one with nothing in it.
            }
        }

        return known ?? Hold(entry, await user.AskForPasswordAsync(request, token), request.Attempt == MaxAttempts, token);
    }

    private async ValueTask<RemoteSecret?> ChangeAsync(SshPasswordChangeRequest request, CancellationToken token)
    {
        string entry = EntryOf(request.UserName, request.Endpoint);
        bool isLast = Refuse(entry).IsLast || request.Attempt == MaxAttempts;
        return Hold(entry, await user.AskForNewPasswordAsync(request, token), isLast, token);
    }

    // The one before was refused or has expired. It never goes out again, the stored one neither.
    private Held Refuse(string entry)
    {
        _held[entry].Password?.Dispose();
        return _held[entry] = _held[entry] with { Password = null, IsStoredRefused = true };
    }

    // The module disposes what it gets, so it gets a copy. When the connect has ended, nobody waits for the answer any more, and
    // one that comes behind Dispose would be cleared by nobody else.
    private RemoteSecret? Hold(string entry, RemoteSecret? typed, bool isLast, CancellationToken token)
    {
        lock (_gate)
        {
            if (typed is null || token.IsCancellationRequested || _isDisposed)
            {
                typed?.Dispose();
                return null;
            }

            _held[entry] = _held[entry] with { Password = typed, IsTyped = true, IsLast = isLast };
            return new RemoteSecret(typed.Span);
        }
    }

    private sealed record Held(RemoteSecret? Password, bool IsTyped = false, bool IsLast = false, bool IsStoredRefused = false);
}

// README:end

// The samples of the README's section "Keeping secrets": the class above and the two bodies between markers below, line for line.
// An application with a user who types runs them against scripted servers and with a store in memory.
public sealed class SecretStoreSampleTests
{
    private const int Limit = 60_000;

    // Of the user "user" on the scripted server, and on the jump host in front of it.
    private const string Entry = "user@peer.test:22";
    private const string JumpEntry = "user@jump.test:22";

    // Of the key files that these tests write.
    private const string Passphrase = "correct horse";

    private static readonly RemoteEndpoint Proxy = new("proxy.test", 1080);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = Limit)]
    public async Task A_password_is_asked_for_only_when_none_is_stored_or_the_stored_one_is_refused()
    {
        var store = new MemorySecretStore();

        var nothingStored = new Application(store) { Answers = ["password"] };
        await LogInAsync(nothingStored);
        Assert.Equal([1], nothingStored.Asked);
        Assert.Equal([Entry], nothingStored.Offered);
        Assert.Equal([Entry], await store.GetNamesAsync(Token));
        Assert.Equal("password", await store.ReadTextAsync(Entry));

        var rightStored = new Application(store);
        await LogInAsync(rightStored);
        Assert.Empty(rightStored.Asked);
        Assert.Empty(rightStored.Offered);

        await store.SetAsync(Entry, SshFace.WrongPassword, Token);
        var wrongStored = new Application(store) { Answers = ["password"] };
        await LogInAsync(wrongStored);
        Assert.Equal([2], wrongStored.Asked);
        Assert.Equal([Entry], wrongStored.Offered);
        Assert.Equal("password", await store.ReadTextAsync(Entry));

        // The user may have removed it between two runs.
        Assert.True(await store.RemoveAsync(Entry, Token));
        Assert.False(await store.RemoveAsync(Entry, Token));
        var removed = new Application(store) { Answers = ["password"] };
        await LogInAsync(removed);
        Assert.Equal([1], removed.Asked);
    }

    [Theory(Timeout = Limit)]
    [InlineData(null)]
    [InlineData("wrong")]
    public async Task What_the_user_does_not_want_kept_is_not(string? stored)
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, stored);
        var application = new Application(store) { Answers = ["password"], Keeps = static _ => false };
        await LogInAsync(application);
        Assert.Equal([Entry], application.Offered);
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    // The same connection does not ask for what it knows, and the next one has nothing to send.
    [Fact(Timeout = Limit)]
    public async Task A_refused_password_goes_also_when_the_user_keeps_no_other()
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, "wrong");
        var application = new Application(store) { Answers = ["password"], Keeps = static _ => false };
        using (LoginSecrets secrets = application.NewSecrets())
        {
            Assert.Equal(["password Refused", "password Accepted"], await LogInWithAsync(application, secrets));
            Assert.Equal(["password Accepted"], await LogInWithAsync(application, secrets));
        }

        Assert.Equal([2], application.Asked);
        Assert.Equal([Entry], application.Offered);
        Assert.Empty(await store.GetNamesAsync(Token));

        var next = new Application(store) { Answers = ["password"] };
        await LogInAsync(next);
        Assert.Equal([1], next.Asked);
    }

    // Nothing but the removal fails, so the refused password stays there, and this connection does not send it again.
    [Fact(Timeout = Limit)]
    public async Task A_store_that_removes_nothing_costs_neither_the_login_nor_the_next_one()
    {
        var store = new MemorySecretStore { RemoveFailure = new RemoteException("The store is gone.", isTransient: false) };
        await store.WriteTextAsync(Entry, "wrong");
        var application = new Application(store) { Answers = ["password"], Keeps = static _ => false };
        using (LoginSecrets secrets = application.NewSecrets())
        {
            Assert.Equal(["password Refused", "password Accepted"], await LogInWithAsync(application, secrets));
            Assert.Equal(["password Accepted"], await LogInWithAsync(application, secrets));
        }

        Assert.Equal(["The store is gone."], application.Warnings);
        Assert.Equal("wrong", await store.ReadTextAsync(Entry));

        // The sample itself goes on to its session too.
        await LogInAsync(new Application(store) { Answers = ["password"], Keeps = static _ => false });
    }

    [Fact(Timeout = Limit)]
    public async Task The_password_that_let_the_user_in_is_kept_and_not_one_before_it()
    {
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = ["wrong", "password"] };
        await LogInAsync(application);
        Assert.Equal([1, 2], application.Asked);
        Assert.Equal("password", await store.ReadTextAsync(Entry));
    }

    [Fact(Timeout = Limit)]
    public async Task A_user_name_that_no_store_takes_is_escaped()
    {
        var store = new MemorySecretStore();
        await LogInAsync(new Application(store) { Answers = ["password"] }, "dom\\a*b?");
        Assert.Equal(["dom%5Ca%2Ab%3F@peer.test:22"], await store.GetNamesAsync(Token));

        var again = new Application(store);
        await LogInAsync(again, "dom\\a*b?");
        Assert.Empty(again.Asked);
    }

    // Each character of the name takes nine in an entry, and no entry has more than 512.
    [Fact(Timeout = Limit)]
    public async Task A_user_name_too_long_for_an_entry_costs_neither_the_login_nor_the_session()
    {
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = ["password"] };
        await LogInAsync(application, new string('\u540D', 60));
        Assert.Equal([1], application.Asked);
        Assert.Contains("512", Assert.Single(application.Warnings));
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_store_that_fails_costs_neither_the_login_nor_the_session(bool isUnusable)
    {
        // The other store can be used, and the password is longer than what it keeps.
        Exception failure = isUnusable
            ? new RemoteException("This logon session has no store.", isTransient: false)
            : new ArgumentException("The store keeps 4 bytes at most.");
        var application = new Application(new FailingStore(isUnusable ? failure : null, failure)) { Answers = ["password"] };
        await LogInAsync(application);
        Assert.Equal([1], application.Asked);
        Assert.Equal([failure.Message], application.Warnings);
    }

    // The refused one stays, for no other is known to be right, and the same object never sends it again: not the stored one and
    // not the last that was typed either.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_login_that_fails_changes_nothing_in_the_store(bool givesUp)
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, "wrong");
        string? third = givesUp ? null : "wrong again";
        var application = new Application(store) { Answers = ["wrong too", third] };
        await Assert.ThrowsAsync<SshAuthenticationException>(() => LogInAsync(application));
        Assert.Equal([2, 3], application.Asked);
        Assert.Empty(application.Offered);
        Assert.Equal(0, application.Sessions);
        Assert.All(application.Typed, AssertCleared);
        Assert.Equal("wrong", await store.ReadTextAsync(Entry));

        var again = new Application(store) { Answers = ["wrong too", third, "password"] };
        using LoginSecrets secrets = again.NewSecrets();
        await Assert.ThrowsAsync<SshAuthenticationException>(() => LogInWithAsync(again, secrets));
        Assert.Equal(["password Accepted"], await LogInWithAsync(again, secrets));
        Assert.Equal([2, 3, 1], again.Asked);
        Assert.Equal("password", await store.ReadTextAsync(Entry));
    }

    [Fact(Timeout = Limit)]
    public async Task With_nobody_to_ask_a_stored_password_is_sent_once()
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, "wrong");
        var application = new Application(store) { Answers = [null] };
        using LoginSecrets secrets = application.NewSecrets();
        SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            LogInWithAsync(application, secrets)
        );
        Assert.Equal(["password Refused"], refused.Attempts.Select(Describe));
        Assert.Equal([2], application.Asked);
    }

    // The user types neither password twice, and each server is sent its own alone.
    [Fact(Timeout = Limit)]
    public async Task A_jump_host_and_its_target_have_an_entry_each()
    {
        var store = new MemorySecretStore();
        var first = new Application(store) { Answers = ["of the jump host", "password"] };
        await LogInOverJumpHostAsync(first);
        Assert.Equal([1, 1], first.Asked);
        Assert.Equal([JumpEntry, Entry], first.Offered.Order(StringComparer.Ordinal));
        Assert.Equal("of the jump host", await store.ReadTextAsync(JumpEntry));
        Assert.Equal("password", await store.ReadTextAsync(Entry));

        var second = new Application(store);
        await LogInOverJumpHostAsync(second);
        Assert.Empty(second.Asked);

        // Only the one of the jump host is typed, and that of the target stays what it was.
        Assert.True(await store.RemoveAsync(JumpEntry, Token));
        var third = new Application(store) { Answers = ["of the jump host"] };
        await LogInOverJumpHostAsync(third);
        Assert.Equal([JumpEntry], third.Offered);
        Assert.Equal("of the jump host", await store.ReadTextAsync(JumpEntry));
        Assert.Equal("password", await store.ReadTextAsync(Entry));
    }

    // Nobody reports what the jump host accepted, and behind the last question a wrong password looks like a right one.
    [Theory(Timeout = Limit)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    public async Task A_password_of_a_jump_host_is_offered_unless_it_was_the_last_that_could_be_typed(int attempt, bool isOffered)
    {
        var store = new MemorySecretStore();
        string[] wrong = [.. Enumerable.Repeat("wrong", attempt - 1)];
        var application = new Application(store) { Answers = [.. wrong, "of the jump host", "password"] };
        await LogInOverJumpHostAsync(application);
        Assert.Equal([.. Enumerable.Range(1, attempt), 1], application.Asked);
        Assert.Equal(isOffered, application.Offered.Contains(JumpEntry));
        Assert.Contains(Entry, application.Offered);
        Assert.Equal(isOffered ? "of the jump host" : null, await store.ReadTextAsync(JumpEntry));
    }

    // Each reconnect counts its attempts from 1. With nobody at the second question a key lets the user in, and the user who is
    // back at the next one is asked at once.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_stored_password_is_sent_once_in_three_reconnects(bool isSomebodyThere)
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, "wrong");
        var application = new Application(store) { Answers = isSomebodyThere ? ["password"] : [null, null, null, null] };
        using LoginSecrets secrets = application.NewSecrets();
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Authentication = [secrets.Login, new SshPublicKeyAuthentication(PeerKeys.Ed25519User)];
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            options,
            cancellationToken: Token
        );
        var events = new ReconnectEvents(connection);
        SshConnection current = connection.Current!;
        var passwords = new List<string>();
        for (int reconnects = 0; ; reconnects++)
        {
            passwords.AddRange(
                current.Info.AuthenticationAttempts.Where(static one => one.Method == "password").Select(Describe)
            );
            await application.KeepAsync(secrets, options, current);
            if (reconnects == 3)
            {
                break;
            }

            current = await host.ComeBackAsync(connection, events, clock);
        }

        Assert.Single(passwords, static one => one == "password Refused");
        Assert.Equal(isSomebodyThere ? [2] : [2, 1, 1, 1], application.Asked);
        Assert.Equal(isSomebodyThere ? 4 : 0, passwords.Count(static one => one == "password Accepted"));
        Assert.Equal(isSomebodyThere ? [Entry] : [], application.Offered);
        Assert.Equal(isSomebodyThere ? "password" : "wrong", await store.ReadTextAsync(Entry));
    }

    // No second question tells of the refusal, for the server names the method no more and a key lets the user in. The user is
    // away at the next login and back at the one after it.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_password_is_not_sent_again_when_no_other_was_asked_for(bool isStored)
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, isStored ? "wrong" : null);
        var application = new Application(store) { Answers = isStored ? [null, "password"] : ["wrong", null, "password"] };
        using LoginSecrets secrets = application.NewSecrets();
        var key = new SshPublicKeyAuthentication(PeerKeys.Ed25519User);
        var attempts = new List<string>();
        for (int logins = 0; logins < 3; logins++)
        {
            attempts.AddRange(await LogInWithAsync(application, secrets, new SshServerPeerOptions { PasswordTries = 1 }, key));
        }

        Assert.Equal(["password Refused", "publickey Accepted"], attempts.Take(2));
        Assert.Single(attempts, static one => one == "password Refused");
        Assert.Equal("password Accepted", attempts[^1]);
        Assert.Equal([Entry], application.Offered);
        Assert.Equal("password", await store.ReadTextAsync(Entry));
    }

    // The next connect of the same object counts from 1 again and needs nobody. What was typed at the jump host is held for that,
    // although it may have been wrong, and is not offered.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_password_that_was_right_at_the_last_question_is_not_asked_for_again(bool isOfTheJumpHost)
    {
        var store = new MemorySecretStore();
        string[] wrong = ["wrong", "wrong"];
        var application = new Application(store)
        {
            Answers = isOfTheJumpHost ? [.. wrong, "of the jump host", "password"] : ["of the jump host", .. wrong, "password"],
        };
        using LoginSecrets secrets = application.NewSecrets();
        for (int connects = 0; connects < 3; connects++)
        {
            await using var hosts = new TwoHosts();
            hosts.Jump.Authentication = [secrets.Login];
            hosts.Target.Authentication = [secrets.Login];
            await using SshConnection connection = await SshConnection.ConnectAsync(hosts.Target, Token);
            await application.KeepAsync(secrets, hosts.Target, connection);
        }

        Assert.Equal(isOfTheJumpHost ? [1, 2, 3, 1] : [1, 1, 2, 3], application.Asked);
        Assert.Equal(isOfTheJumpHost ? [Entry] : [JumpEntry, Entry], application.Offered.Order(StringComparer.Ordinal));
        Assert.Empty(application.Warnings);
    }

    // What is stored has expired, or what the user types. The first new one is not good enough for the server.
    [Theory(Timeout = Limit)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_password_that_replaces_an_expired_one_is_kept(bool isStored, bool keeps)
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, isStored ? "password" : null);
        var application = new Application(store)
        {
            Answers = isStored ? [] : ["password"],
            NewAnswers = ["weak", "strong"],
            Keeps = _ => keeps,
        };
        using LoginSecrets secrets = application.NewSecrets();
        var expired = new SshServerPeerOptions { NewPassword = "strong" };
        Assert.Equal(["password Accepted"], await LogInWithAsync(application, secrets, expired));
        Assert.Equal([1, 2], application.AskedForNew);
        Assert.Equal([Entry], application.Offered);
        Assert.Equal(keeps ? "strong" : null, await store.ReadTextAsync(Entry));

        // The next connect of the same object sends the new one.
        var changed = new SshServerPeerOptions { Password = "strong" };
        Assert.Equal(["password Accepted"], await LogInWithAsync(application, secrets, changed));
        Assert.Equal(isStored ? [] : [1], application.Asked);
    }

    // Its attempt is accepted in part, and the last method of the login is the key.
    [Fact(Timeout = Limit)]
    public async Task A_password_that_was_one_of_two_factors_is_kept()
    {
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = ["password"] };
        using LoginSecrets secrets = application.NewSecrets();
        var both = new SshServerPeerOptions { Methods = ["password", "publickey"], RequiresAllMethods = true };
        string[] attempts = await LogInWithAsync(
            application,
            secrets,
            both,
            new SshPublicKeyAuthentication(PeerKeys.Ed25519User)
        );
        Assert.Equal(["password PartiallyAccepted", "publickey Accepted"], attempts);
        Assert.Equal([Entry], application.Offered);
        Assert.Equal("password", await store.ReadTextAsync(Entry));
    }

    [Fact(Timeout = Limit)]
    public async Task A_password_is_not_offered_when_a_key_let_the_user_in()
    {
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = ["wrong", "wrong too", "wrong again"] };
        using LoginSecrets secrets = application.NewSecrets();
        var key = new SshPublicKeyAuthentication(PeerKeys.Ed25519User);
        string[] attempts = await LogInWithAsync(application, secrets, more: key);
        Assert.Equal(["password Refused", "password Refused", "password Refused", "publickey Accepted"], attempts);
        Assert.Empty(application.Offered);
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    // The login it was typed for has failed, so nobody calls KeepAsync for it. The next one goes without a password.
    [Fact(Timeout = Limit)]
    public async Task What_was_typed_for_a_failed_login_is_not_offered_after_one_without_a_password()
    {
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = ["wrong"] };
        using LoginSecrets secrets = application.NewSecrets();
        var noKey = new SshServerPeerOptions { Methods = ["password", "keyboard-interactive"], PasswordTries = 1 };
        await Assert.ThrowsAsync<SshAuthenticationException>(() => LogInWithAsync(application, secrets, noKey));

        var keyAlone = new SshServerPeerOptions { Methods = ["publickey"] };
        var key = new SshPublicKeyAuthentication(PeerKeys.Ed25519User);
        Assert.Equal(["publickey Accepted"], (await LogInWithAsync(application, secrets, keyAlone, key))[^1..]);
        Assert.Empty(application.Offered);
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    // With the advice of the README the first hidden prompt alone gets it, and the one for a code is the user's to answer.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_prompt_for_a_code_never_gets_the_stored_password(bool takesTheAdvice)
    {
        var store = new MemorySecretStore();
        await store.WriteTextAsync(Entry, "password");
        var application = new Application(store);
        using LoginSecrets secrets = application.NewSecrets();
        List<string> typedAt = [];
        int requests = 0;
        var prompts = new SshKeyboardInteractiveAuthentication(AnswerAsync);
        var server = new SshServerPeerOptions { Methods = ["keyboard-interactive"], Code = "123456" };
        Assert.Equal(["keyboard-interactive Accepted"], await LogInWithAsync(application, secrets, server, prompts));

        Assert.Equal(takesTheAdvice ? ["Code: "] : ["Password: ", "Code: "], typedAt);
        Assert.Equal(takesTheAdvice ? [Entry] : [], store.Read);
        Assert.Empty(application.Asked);
        Assert.Empty(application.Offered);

        async ValueTask<IReadOnlyList<RemoteSecret>?> AnswerAsync(
            SshInteractiveRequest request,
            CancellationToken cancellationToken
        )
        {
            bool isFirst = ++requests == 1;
            SshInteractivePrompt prompt = Assert.Single(request.Prompts);
            if (takesTheAdvice && isFirst && !prompt.Echo && await store.GetAsync(Entry, cancellationToken) is { } stored)
            {
                return [stored];
            }

            typedAt.Add(prompt.Text);
            return [RemoteSecret.FromText(prompt.Text == "Code: " ? "123456" : "password")];
        }
    }

    // The password of the jump host is held while the target's is asked for, whatever becomes of that.
    [Theory(Timeout = Limit)]
    [InlineData("login")]
    [InlineData("failure")]
    [InlineData("cancelled")]
    public async Task Every_password_is_cleared_with_the_object_that_holds_it(string course)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var application = new Application(new MemorySecretStore())
        {
            Answers = ["of the jump host", course == "failure" ? null : "password"],
            Asking = number => number == 2 && course == "cancelled" ? cancellation.CancelAsync() : Task.CompletedTask,
        };
        using (LoginSecrets secrets = application.NewSecrets())
        {
            await using var hosts = new TwoHosts();
            hosts.Jump.Authentication = [secrets.Login];
            hosts.Target.Authentication = [secrets.Login];
            Exception? failure = await Record.ExceptionAsync(async () =>
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(hosts.Target, cancellation.Token);
                await application.KeepAsync(secrets, hosts.Target, connection);
            });
            switch (course)
            {
                case "login":
                    Assert.Null(failure);
                    Assert.Equal(2, application.Typed.Count);
                    break;
                case "failure":
                    Assert.IsType<SshAuthenticationException>(failure);
                    break;
                default:
                    Assert.IsAssignableFrom<OperationCanceledException>(failure);
                    break;
            }

            Assert.False(IsCleared(application.Typed.First()));
        }

        // The second one of a cancelled connect is typed and cleared by the callback, which may still be on its way to either.
        while (course == "cancelled" && !(application.Typed.Count == 2 && application.Typed.All(IsCleared)))
        {
            await Task.Delay(1, Token);
        }

        Assert.All(application.Typed, AssertCleared);
    }

    // A callback that nobody waits for may have looked at its token just before the connect ended and the application cleaned up.
    [Fact(Timeout = Limit)]
    public async Task A_password_that_is_typed_after_the_object_was_disposed_is_cleared()
    {
        LoginSecrets? secrets = null;
        var application = new Application(new MemorySecretStore())
        {
            Answers = ["password"],
            Asking = _ =>
            {
                secrets!.Dispose();
                return Task.CompletedTask;
            },
        };
        using (secrets = application.NewSecrets())
        {
            await using SshServerPeer peer = NewPeer("user");
            SshConnectionOptions options = OptionsFor(peer, "user");
            options.Authentication = [secrets.Login];
            await Assert.ThrowsAsync<SshAuthenticationException>(async () =>
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
            });
            AssertCleared(Assert.Single(application.Typed));
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancellation_behind_the_login_closes_the_connection_and_clears_the_password()
    {
        var store = new MemorySecretStore();
        var application = new Application(store)
        {
            Answers = ["password"],
            Keeps = static _ => throw new OperationCanceledException(),
        };
        await using SshServerPeer peer = NewPeer("user");
        await Assert.ThrowsAsync<OperationCanceledException>(() => application.RunAsync(OptionsFor(peer, "user"), Token));

        // The server has seen the end of the connection, which nothing but the client has made.
        await peer.Completion.WaitAsync(Token);
        AssertCleared(Assert.Single(application.Typed));
        Assert.Equal(0, application.Sessions);
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    [Fact(Timeout = Limit)]
    public async Task A_password_that_is_typed_after_the_connect_was_cancelled_is_cleared()
    {
        var store = new MemorySecretStore();
        var thinking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var application = new Application(store) { Answers = ["password"], Thinking = thinking.Task };
        try
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
            await using SshServerPeer peer = NewPeer("user");
            Task login = application.RunAsync(OptionsFor(peer, "user"), cancellation.Token);
            await application.Question.WaitAsync(Token);
            await cancellation.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login);
            Assert.Empty(application.Typed);
        }
        finally
        {
            thinking.TrySetResult();
        }

        while (!application.Typed.Any(IsCleared))
        {
            await Task.Delay(1, Token);
        }

        Assert.Empty(application.Offered);
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    // The entry is the path, escaped, for a path in Windows' long form has a question mark.
    [Theory(Timeout = Limit)]
    [InlineData(null)]
    [InlineData(Passphrase)]
    [InlineData("wrong")]
    public async Task A_passphrase_is_asked_for_only_when_the_stored_one_does_not_open_the_key(string? stored)
    {
        using var folder = new KnownHostsFolder();
        string path = folder.PathOf("id_ed25519");
        await WriteKeyAsync(path);
        path = OperatingSystem.IsWindows() ? @"\\?\" + path : path;
        string entry = Uri.EscapeDataString(path);
        var store = new MemorySecretStore();
        await store.WriteTextAsync(entry, stored);
        bool isRight = stored == Passphrase;
        var application = new Application(store) { Answers = isRight ? [] : ["wrong too", Passphrase] };
        await application.LoadKeyAsync(path, Token);
        Assert.Equal(
            stored switch
            {
                null => [1, 2],
                "wrong" => [2, 3],
                _ => [],
            },
            application.Asked
        );
        Assert.Equal(isRight ? [] : [entry], application.Offered);
        Assert.Empty(application.Warnings);
        Assert.All(application.Typed, AssertCleared);
        Assert.Equal(Passphrase, await store.ReadTextAsync(entry));
    }

    // The store takes 512 characters, and each of these has nine in an entry.
    [Fact(Timeout = Limit)]
    public async Task A_path_too_long_for_an_entry_costs_only_the_keeping()
    {
        using var folder = new KnownHostsFolder();
        string path = folder.PathOf(new string('\u540D', 60));
        await WriteKeyAsync(path);
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = [Passphrase] };
        await application.LoadKeyAsync(path, Token);
        Assert.Contains("512", Assert.Single(application.Warnings));
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    // Three wrong ones prove nothing, so nothing is offered or changed.
    [Fact(Timeout = Limit)]
    public async Task A_key_that_does_not_open_changes_nothing_in_the_store()
    {
        using var folder = new KnownHostsFolder();
        string path = folder.PathOf("id_ed25519");
        await WriteKeyAsync(path);
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = ["wrong", "wrong", "wrong"] };
        SshKeyException error = await Assert.ThrowsAsync<SshKeyException>(() => application.LoadKeyAsync(path, Token));
        Assert.Equal(SshKeyError.WrongPassphrase, error.Reason);
        Assert.Empty(application.Offered);
        Assert.All(application.Typed, AssertCleared);
        Assert.Empty(await store.GetNamesAsync(Token));
    }

    // The callback of a proxy hears of no refusal, so the application takes it from the exception and the next connect asks.
    [Theory(Timeout = Limit)]
    [InlineData("socks5", "right")]
    [InlineData("socks5", "wrong")]
    [InlineData("http", "right")]
    [InlineData("http", "wrong")]
    public async Task A_refused_password_of_a_proxy_is_not_sent_again(string kind, string stored)
    {
        string entry = $"{Uri.EscapeDataString("guest")}@{Proxy}";
        var store = new MemorySecretStore();
        await store.WriteTextAsync(entry, stored);
        var sent = new ConcurrentQueue<string>();
        bool isRefused = false;
        int asked = 0;
        await using var host = new ReconnectHost
        {
            Proxy = (_, stream) => kind == "http" ? PlayHttpProxyAsync(stream, sent) : PlaySocksProxyAsync(stream, sent),
        };
        ConnectionRoute route =
            kind == "http"
                ? new HttpConnectRoute(Proxy) { Credentials = FindLoginAsync, Via = host }
                : new Socks5Route(Proxy) { Credentials = FindLoginAsync, Via = host };
        SshConnectionOptions options = SshFace.OptionsFor(route);
        for (int connects = 0; connects < 3; connects++)
        {
            try
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
            }
            catch (RemoteAuthenticationException e) when (e.Endpoint == Proxy)
            {
                Assert.False(isRefused);
                isRefused = true;
            }
        }

        Assert.Equal(stored == "wrong", isRefused);
        Assert.Equal(isRefused ? ["wrong", "right", "right"] : ["right", "right", "right"], sent);
        Assert.Equal(isRefused ? 2 : 0, asked);

        async ValueTask<ProxyCredentials?> FindLoginAsync(ProxyCredentialsRequest request, CancellationToken cancellationToken)
        {
            if (!isRefused && await store.GetAsync(entry, cancellationToken) is { } known)
            {
                return new ProxyCredentials("guest", known);
            }

            asked++;
            return new ProxyCredentials("guest", RemoteSecret.FromText("right"));
        }
    }

    // The proxy's half of RFC 1928 and RFC 1929 for the user "guest" and a password of five characters.
    private static async Task<bool> PlaySocksProxyAsync(Stream stream, ConcurrentQueue<string> sent)
    {
        await stream.ReadExactlyAsync(new byte[4], Token);
        await stream.WriteAsync(new byte[] { 5, 2 }, Token);
        byte[] login = new byte[1 + 1 + 5 + 1 + 5];
        await stream.ReadExactlyAsync(login, Token);
        string password = Encoding.ASCII.GetString(login, 8, 5);
        sent.Enqueue(password);
        await stream.WriteAsync(new byte[] { 1, password == "right" ? (byte)0 : (byte)1 }, Token);
        if (password != "right")
        {
            return false;
        }

        byte[] head = new byte[5];
        await stream.ReadExactlyAsync(head, Token);
        await stream.ReadExactlyAsync(new byte[head[4] + 2], Token);
        await stream.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, Token);
        return true;
    }

    private static async Task<bool> PlayHttpProxyAsync(Stream stream, ConcurrentQueue<string> sent)
    {
        var head = new StringBuilder();
        byte[] one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(one, Token);
            head.Append((char)one[0]);
        }

        string line = head.ToString()
            .Split("\r\n")
            .Single(static line => line.StartsWith("Proxy-Authorization: Basic ", StringComparison.Ordinal));
        string password = Encoding.ASCII.GetString(Convert.FromBase64String(line[27..]))["guest:".Length..];
        sent.Enqueue(password);
        bool isRight = password == "right";
        string answer = isRight ? "HTTP/1.1 200 OK\r\n\r\n" : "HTTP/1.1 407 No\r\nContent-Length: 0\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), Token);
        return isRight;
    }

    private static async Task WriteKeyAsync(string path)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var encryption = new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, iterationCount: 1_000);
        await File.WriteAllTextAsync(path, key.ExportEncryptedPkcs8PrivateKeyPem(Passphrase, encryption), Token);
    }

    private static async Task LogInAsync(Application application, string userName = "user")
    {
        await using SshServerPeer peer = NewPeer(userName);
        await application.RunAsync(OptionsFor(peer, userName), Token);
        Assert.Equal(1, application.Sessions);
        Assert.All(application.Typed, AssertCleared);
    }

    private static async Task LogInOverJumpHostAsync(Application application)
    {
        await using var hosts = new TwoHosts();
        await application.RunAsync(hosts.Target, Token, hosts.Jump);
        Assert.Equal(1, application.Sessions);
        Assert.All(application.Typed, AssertCleared);
    }

    // One login of an object that may have more, at a server of its own, and what became of each of its attempts.
    private static async Task<string[]> LogInWithAsync(
        Application application,
        LoginSecrets secrets,
        SshServerPeerOptions? server = null,
        SshAuthenticationMethod? more = null
    )
    {
        await using var peer = new SshServerPeer(server);
        SshConnectionOptions options = OptionsFor(peer, "user");
        options.Authentication = more is null ? [secrets.Login] : [secrets.Login, more];
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        await application.KeepAsync(secrets, options, connection);
        return [.. connection.Info.AuthenticationAttempts.Select(Describe)];
    }

    private static string Describe(SshAuthenticationAttempt attempt) => $"{attempt.Method} {attempt.Outcome}";

    private static SshServerPeer NewPeer(string userName) =>
        new(new SshServerPeerOptions { UserName = userName, Program = static session => session.ExitAsync(0) });

    private static SshConnectionOptions OptionsFor(SshServerPeer peer, string userName) =>
        new(SshFace.Host, userName, new StubVerifier()) { Route = peer.Route };

    private static void AssertCleared(RemoteSecret secret) => Assert.True(IsCleared(secret), "A copy of the password is left.");

    private static bool IsCleared(RemoteSecret secret)
    {
        try
        {
            _ = secret.Span.Length;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    // A server that is reached through another one. Each has a password of its own.
    private sealed class TwoHosts : IAsyncDisposable
    {
        private readonly SshServerPeer _target = NewPeer("user");
        private readonly SshServerPeer _jump;

        public TwoHosts()
        {
            _jump = new SshServerPeer(
                new SshServerPeerOptions
                {
                    Password = "of the jump host",
                    Program = tunnel => _target.ServeAsync(new PeerTunnel(tunnel), Token),
                }
            );
            Jump = new SshConnectionOptions("jump.test", "user", new StubVerifier()) { Route = _jump.Route };
            Target = OptionsFor(_target, "user");
            Target.Route = new SshJumpRoute(Jump);
        }

        public SshConnectionOptions Jump { get; }

        public SshConnectionOptions Target { get; }

        public async ValueTask DisposeAsync()
        {
            await _jump.DisposeAsync();
            await _target.DisposeAsync();
        }
    }

    // An application that logs its user in, with what the samples need around them.
    private sealed class Application(IRemoteSecretStore store) : LoginDialogs
    {
        public int Sessions { get; private set; }

        public LoginSecrets NewSecrets() => new(store, this);

        // As the sample does it, for the tests that connect in their own way.
        public async Task KeepAsync(LoginSecrets secrets, SshConnectionOptions options, SshConnection connection)
        {
            try
            {
                await secrets.KeepAsync(options, connection.Info, Token);
            }
            catch (Exception e) when (e is RemoteException or ArgumentException)
            {
                ShowWarning(e.Message);
            }
        }

        public async Task RunAsync(
            SshConnectionOptions options,
            CancellationToken cancellationToken,
            SshConnectionOptions? jumpHostOptions = null
        )
        {
            LoginDialogs dialogs = this;
            SshConnectionOptions jumpHost = jumpHostOptions ?? new SshConnectionOptions("jump.test", "user", new StubVerifier());

            // README:secret-login-use
            using var secrets = new LoginSecrets(store, dialogs);
            jumpHost.Authentication = [secrets.Login];
            options.Authentication = [secrets.Login];
            await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
            try
            {
                await secrets.KeepAsync(options, connection.Info, cancellationToken);
            }
            catch (Exception e) when (e is RemoteException or ArgumentException)
            {
                // The store cannot be used, or does not take a name or a password this long. The session goes on without.
                ShowWarning(e.Message);
            }

            await RunSessionAsync(connection, cancellationToken);
            // README:end
        }

        public async Task LoadKeyAsync(string keyFile, CancellationToken cancellationToken)
        {
            // README:secret-passphrase
            RemoteSecret? typed = null;
            string entry = Uri.EscapeDataString(keyFile);
            try
            {
                // It returns only with the right passphrase. A login with the key would prove nothing about it.
                using SshPrivateKey key = await SshPrivateKey.LoadAsync(
                    keyFile,
                    FindPassphraseAsync,
                    cancellationToken: cancellationToken
                );
                if (typed is not null && await AskWhetherToKeepAsync(entry, cancellationToken))
                {
                    try
                    {
                        await store.SetAsync(entry, typed, cancellationToken);
                    }
                    catch (Exception e) when (e is RemoteException or ArgumentException)
                    {
                        // The path is too long for a name, say.
                        ShowWarning(e.Message);
                    }
                }

                typed?.Dispose();
                await LogInAsync(key, cancellationToken);
            }
            finally
            {
                typed?.Dispose();
            }

            async ValueTask<RemoteSecret?> FindPassphraseAsync(SshPassphraseRequest request, CancellationToken cancellationToken)
            {
                try
                {
                    if (request.Attempt == 1 && await store.GetAsync(entry, cancellationToken) is { } stored)
                    {
                        return stored;
                    }
                }
                catch (Exception e) when (e is RemoteException or ArgumentException)
                {
                    // A store that fails counts as one with nothing in it.
                }

                typed?.Dispose();
                typed = await AskForPassphraseAsync(request, cancellationToken);
                return typed is null ? null : new RemoteSecret(typed.Span);
            }
            // README:end
        }

        private ValueTask<RemoteSecret?> AskForPassphraseAsync(
            SshPassphraseRequest request,
            CancellationToken cancellationToken
        ) => AnswerAsync(request.Attempt);

        private Task LogInAsync(SshPrivateKey key, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal("ecdsa-sha2-nistp256", key.PublicKey.KeyType);
            Assert.All(Typed, AssertCleared);
            return Task.CompletedTask;
        }

        private async Task RunSessionAsync(SshConnection connection, CancellationToken cancellationToken)
        {
            SshCommandResult result = await connection.RunCommandAsync("true", null, cancellationToken);
            Assert.Equal(new TerminalExit(0), result.Exit);
            Sessions++;
        }
    }

    // Keeps its secrets for as long as the test runs, and refuses the names that every store refuses.
    private sealed class MemorySecretStore : IRemoteSecretStore
    {
        private readonly Lock _gate = new();
        private readonly Dictionary<string, byte[]> _entries = new(StringComparer.OrdinalIgnoreCase);

        // What RemoveAsync throws, if anything.
        public Exception? RemoveFailure { get; init; }

        // The names that were asked for.
        public ConcurrentQueue<string> Read { get; } = new();

        public ValueTask<RemoteSecret?> GetAsync(string name, CancellationToken cancellationToken = default)
        {
            Check(name, cancellationToken);
            Read.Enqueue(name);
            lock (_gate)
            {
                return ValueTask.FromResult(_entries.TryGetValue(name, out byte[]? secret) ? new RemoteSecret(secret) : null);
            }
        }

        public ValueTask SetAsync(string name, RemoteSecret secret, CancellationToken cancellationToken = default)
        {
            Check(name, cancellationToken);
            ArgumentNullException.ThrowIfNull(secret);
            byte[] copy = secret.Span.ToArray();
            lock (_gate)
            {
                _entries[name] = copy;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> RemoveAsync(string name, CancellationToken cancellationToken = default)
        {
            Check(name, cancellationToken);
            if (RemoveFailure is not null)
            {
                return ValueTask.FromException<bool>(RemoveFailure);
            }

            lock (_gate)
            {
                return ValueTask.FromResult(_entries.Remove(name));
            }
        }

        public ValueTask<IReadOnlyList<string>> GetNamesAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_gate)
            {
                return ValueTask.FromResult<IReadOnlyList<string>>([.. _entries.Keys.Order(StringComparer.Ordinal)]);
            }
        }

        // Null writes nothing.
        public async Task WriteTextAsync(string name, string? text)
        {
            if (text is not null)
            {
                using RemoteSecret secret = RemoteSecret.FromText(text);
                await SetAsync(name, secret, Token);
            }
        }

        public async Task<string?> ReadTextAsync(string name)
        {
            using RemoteSecret? secret = await GetAsync(name, Token);
            return secret is null ? null : Encoding.UTF8.GetString(secret.Span);
        }

        private static void Check(string name, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            if (name.Length > 512 || name.Any(static c => char.IsControl(c) || c is '*' or '?'))
            {
                throw new ArgumentException("A name has 1 to 512 characters and no control character, * or ?.", nameof(name));
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    // Holds nothing and keeps nothing. Without a failure for reading it says so.
    private sealed class FailingStore(Exception? reading, Exception writing) : IRemoteSecretStore
    {
        public ValueTask<RemoteSecret?> GetAsync(string name, CancellationToken cancellationToken = default) =>
            reading is null ? ValueTask.FromResult<RemoteSecret?>(null) : ValueTask.FromException<RemoteSecret?>(reading);

        public ValueTask SetAsync(string name, RemoteSecret secret, CancellationToken cancellationToken = default) =>
            ValueTask.FromException(writing);

        public ValueTask<bool> RemoveAsync(string name, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<bool>(writing);

        public ValueTask<IReadOnlyList<string>> GetNamesAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromException<IReadOnlyList<string>>(writing);
    }
}

// The questions that an application asks its user for LoginSecrets, and a user who answers them.
internal class LoginDialogs
{
    private readonly TaskCompletionSource _question = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // What the user types, an answer for each question. Null gives up.
    public IReadOnlyList<string?> Answers { get; init; } = [];

    // What they type when a password has expired.
    public IReadOnlyList<string?> NewAnswers { get; init; } = [];

    // The user answers no question before this has ended, whatever has become of the connect.
    public Task Thinking { get; init; } = Task.CompletedTask;

    // Runs before the answer to the question with this number, from 1.
    public Func<int, Task> Asking { get; init; } = static _ => Task.CompletedTask;

    // What the user says when they are asked whether to keep the password of an entry.
    public Func<string, bool> Keeps { get; init; } = static _ => true;

    // Ends with the first question for the password.
    public Task Question => _question.Task;

    // The attempts at which the user was asked for a password or a passphrase, and for a new password.
    public List<int> Asked { get; } = [];

    public List<int> AskedForNew { get; } = [];

    // What the samples were given for them. A callback that outlives its connect adds to it while the test looks.
    public ConcurrentQueue<RemoteSecret> Typed { get; } = new();

    // The entries that the user was asked to keep.
    public List<string> Offered { get; } = [];

    public List<string> Warnings { get; } = [];

    public ValueTask<RemoteSecret?> AskForPasswordAsync(SshPasswordRequest request, CancellationToken cancellationToken) =>
        AnswerAsync(request.Attempt);

    public ValueTask<RemoteSecret?> AskForNewPasswordAsync(SshPasswordChangeRequest request, CancellationToken cancellationToken)
    {
        AskedForNew.Add(request.Attempt);
        return ValueTask.FromResult(Type(NewAnswers[AskedForNew.Count - 1]));
    }

    public Task<bool> AskWhetherToKeepAsync(string entry, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Offered.Add(entry);
        return Task.FromResult(Keeps(entry));
    }

    protected void ShowWarning(string text) => Warnings.Add(text);

    protected async ValueTask<RemoteSecret?> AnswerAsync(int attempt)
    {
        _question.TrySetResult();

        // A window that stays open until the user has answered it, although its token says that nobody waits.
        await Thinking;
        Asked.Add(attempt);
        await Asking(Asked.Count);
        return Type(Answers[Asked.Count - 1]);
    }

    private RemoteSecret? Type(string? answer)
    {
        if (answer is null)
        {
            return null;
        }

        RemoteSecret typed = RemoteSecret.FromText(answer);
        Typed.Enqueue(typed);
        return typed;
    }
}
