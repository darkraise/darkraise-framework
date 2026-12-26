using System.Collections.Concurrent;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Ssh;

namespace Darkraise.Tests.Remote;

// The sample of the README's section "Keeping secrets". It is the body between its two markers, line for line, run here by an
// application with a user who types, against scripted servers and with a store in memory.
public sealed class SecretStoreSampleTests
{
    private const int Limit = 60_000;

    // Of the user "user" on the scripted server.
    private const string Entry = "user@peer.test:22";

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

    [Fact(Timeout = Limit)]
    public async Task What_the_user_does_not_want_kept_is_not()
    {
        var store = new MemorySecretStore();
        var application = new Application(store) { Answers = ["password"], Keeps = static () => false };
        await LogInAsync(application);
        Assert.Equal([Entry], application.Offered);
        Assert.Empty(await store.GetNamesAsync(Token));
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

    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_login_that_fails_changes_nothing_in_the_store(bool givesUp)
    {
        var store = new MemorySecretStore();
        await store.SetAsync(Entry, SshFace.WrongPassword, Token);
        var application = new Application(store) { Answers = ["wrong too", givesUp ? null : "wrong again"] };
        await Assert.ThrowsAsync<SshAuthenticationException>(() => LogInAsync(application));
        Assert.Equal([2, 3], application.Asked);
        Assert.Empty(application.Offered);
        Assert.Equal(0, application.Sessions);
        Assert.All(application.Typed, AssertCleared);
        Assert.Equal("wrong", await store.ReadTextAsync(Entry));
    }

    [Fact(Timeout = Limit)]
    public async Task A_cancellation_behind_the_login_closes_the_connection_and_clears_the_password()
    {
        var store = new MemorySecretStore();
        var application = new Application(store)
        {
            Answers = ["password"],
            Keeps = static () => throw new OperationCanceledException(),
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

    private static async Task LogInAsync(Application application, string userName = "user")
    {
        await using SshServerPeer peer = NewPeer(userName);
        await application.RunAsync(OptionsFor(peer, userName), Token);
        Assert.Equal(1, application.Sessions);
    }

    private static SshServerPeer NewPeer(string userName) =>
        new(new SshServerPeerOptions { UserName = userName, Program = static session => session.ExitAsync(0) });

    private static SshConnectionOptions OptionsFor(SshServerPeer peer, string userName) =>
        new(SshFace.Host, userName) { HostKeyVerifier = new StubVerifier(), Route = peer.Route };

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

    // An application that logs its user in, with what the sample needs around it.
    private sealed class Application(IRemoteSecretStore store)
    {
        private readonly TaskCompletionSource _question = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // What the user types, an answer for each question. Null gives up.
        public IReadOnlyList<string?> Answers { get; init; } = [];

        // The user answers no question before this has ended, whatever has become of the connect.
        public Task Thinking { get; init; } = Task.CompletedTask;

        // What the user says when they are asked whether to keep the password.
        public Func<bool> Keeps { get; init; } = static () => true;

        // Ends with the first question for the password.
        public Task Question => _question.Task;

        // The attempts at which the user was asked for the password.
        public List<int> Asked { get; } = [];

        // What the sample was given for them. A callback that outlives its connect adds to it while the test looks.
        public ConcurrentQueue<RemoteSecret> Typed { get; } = new();

        // The entries that the user was asked to keep.
        public List<string> Offered { get; } = [];

        public List<string> Warnings { get; } = [];

        public int Sessions { get; private set; }

        public async Task RunAsync(SshConnectionOptions options, CancellationToken cancellationToken)
        {
            // README:secret-login
            // The module disposes what a callback returns, so what the user types is kept in a copy.
            RemoteSecret? typed = null;
            string entry = "";
            options.Authentication = [new SshPasswordAuthentication(FindPasswordAsync)];
            try
            {
                await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
                if (typed is not null && await AskWhetherToKeepAsync(entry, cancellationToken))
                {
                    try
                    {
                        await store.SetAsync(entry, typed, cancellationToken);
                    }
                    catch (Exception e) when (e is RemoteException or ArgumentException)
                    {
                        // The store cannot be used, or does not take a name or a password this long. The session goes on without.
                        ShowWarning(e.Message);
                    }
                }

                typed?.Dispose();
                await RunSessionAsync(connection, cancellationToken);
            }
            finally
            {
                // For a login that failed, and for one that ended before the session began.
                typed?.Dispose();
            }

            async ValueTask<RemoteSecret?> FindPasswordAsync(SshPasswordRequest request, CancellationToken cancellationToken)
            {
                entry = $"{Uri.EscapeDataString(request.UserName)}@{request.Endpoint}";
                if (request.Attempt == 1)
                {
                    try
                    {
                        if (await store.GetAsync(entry, cancellationToken) is { } stored)
                        {
                            return stored;
                        }
                    }
                    catch (Exception e) when (e is RemoteException or ArgumentException)
                    {
                        // What leaves a callback ends the connect. A store that cannot be used, or does not take a name this
                        // long, counts as one with nothing in it.
                    }
                }

                typed?.Dispose();
                typed = await AskForPasswordAsync(request, cancellationToken);
                if (cancellationToken.IsCancellationRequested)
                {
                    // The connect ended while the user was typing. Nobody waits for the password any more, nor clears it.
                    typed?.Dispose();
                    return null;
                }

                return typed is null ? null : new RemoteSecret(typed.Span);
            }
            // README:end
        }

        private async ValueTask<RemoteSecret?> AskForPasswordAsync(
            SshPasswordRequest request,
            CancellationToken cancellationToken
        )
        {
            _question.TrySetResult();

            // A window that stays open until the user has answered it, although its token says that nobody waits.
            await Thinking;
            string? answer = Answers[Asked.Count];
            Asked.Add(request.Attempt);
            if (answer is null)
            {
                return null;
            }

            RemoteSecret typed = RemoteSecret.FromText(answer);
            Typed.Enqueue(typed);
            return typed;
        }

        private Task<bool> AskWhetherToKeepAsync(string entry, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Offered.Add(entry);
            return Task.FromResult(Keeps());
        }

        private void ShowWarning(string text) => Warnings.Add(text);

        private async Task RunSessionAsync(SshConnection connection, CancellationToken cancellationToken)
        {
            // A session may last for days, and the password is gone when it begins.
            Assert.All(Typed, AssertCleared);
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

        public ValueTask<RemoteSecret?> GetAsync(string name, CancellationToken cancellationToken = default)
        {
            Check(name, cancellationToken);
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
