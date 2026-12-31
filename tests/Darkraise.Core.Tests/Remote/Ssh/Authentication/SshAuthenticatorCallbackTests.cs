using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Tests.Remote.Ssh.Agent;
using Darkraise.Tests.Remote.Ssh.Keys;
using static Darkraise.Tests.Remote.Ssh.Authentication.LoginWire;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// The login and the code of the application: when it runs, what becomes of what it returns and throws, and how a login ends
// that waits for it.
public sealed class SshAuthenticatorCallbackTests : IDisposable
{
    private const int Limit = 60_000;

    private const string PasswordPrompt = "password";
    private const string ChangePrompt = "new password";
    private const string InteractivePrompt = "interactive";
    private const string PassphrasePrompt = "passphrase";
    private const string BannerPrompt = "banner";

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("darkraise-login-");
    private readonly LoginApplication _application = new();

    public static TheoryData<string> Prompts => [PasswordPrompt, ChangePrompt, InteractivePrompt, PassphrasePrompt, BannerPrompt];

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact(Timeout = Limit)]
    public async Task Banners_are_shown_in_their_order_and_before_the_question_that_follows_them()
    {
        await using var login = new ScriptedLogin { Banner = _application.Banner };

        await login.RunAsync(
            [_application.Password("a", "b"), _application.Interactive(["c"])],
            message =>
                message.ToString() switch
                {
                    "none" => [Banner("one"), Banner("two"), Failure("password")],
                    "password a" => [Failure("password"), Banner("three")],
                    "password b" => [Banner("four"), Partial("keyboard-interactive")],
                    "interactive" => [Banner("five"), Questions("", "", ("? ", false))],
                    _ => [Banner("six"), Success],
                }
        );

        // The third comes behind an answer, so the next question may have been asked when it arrives.
        Assert.Contains("banner three", _application.Asked);
        Assert.Equal(
            [
                "banner one",
                "banner two",
                "password 1",
                "password 2",
                "banner four",
                "banner five",
                "interactive 1: //[? ]",
                "banner six",
            ],
            _application.Asked.Where(what => what != "banner three")
        );
    }

    // One callback at a time: a banner over an open dialog has to wait.
    [Fact(Timeout = Limit)]
    public async Task A_banner_that_comes_during_a_question_is_shown_behind_it()
    {
        var prompt = new OpenPrompt(_application, "p");
        await using var login = new ScriptedLogin { Banner = _application.Banner };
        Task<string> running = login.Start([new SshPasswordAuthentication((_, token) => prompt.AskAsync(token))]);
        await login.GreetAsync("password");
        await prompt.Asked.WaitAsync(login.Token);

        // The link hands packets over one by one, so the banner is there when the number behind it was refused.
        login.Send(Banner("later"), [59]);
        await LoginApplication.WaitUntilAsync(() => login.Link.Unknown == 1, login.Token);

        Assert.Equal(["question"], _application.Asked);
        prompt.Answer();
        await login.ReceiveAsync();
        login.Send(Success);

        Assert.Equal("password", await login.EndAsync(running));
        Assert.Equal(["question", "banner later"], _application.Asked);
    }

    // A server may say in a banner why it hangs up right after.
    [Fact(Timeout = Limit)]
    public async Task A_banner_in_front_of_the_end_is_still_shown()
    {
        await using var login = new ScriptedLogin { Banner = _application.Banner };
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();

        login.Send(Banner("Closed for today"));
        login.Link.End(new RemoteConnectionException("The server is gone.", isTransient: true));

        await Assert.ThrowsAsync<RemoteConnectionException>(() => login.EndAsync(running));
        await LoginApplication.WaitUntilAsync(() => _application.Asked.Any(), login.Token);
        Assert.Equal(["banner Closed for today"], _application.Asked);
    }

    // Huawei's devices send something behind the language. Bytes that are no UTF-8 are shown as such.
    [Fact(Timeout = Limit)]
    public async Task A_banner_may_go_on_behind_its_language()
    {
        await using var login = new ScriptedLogin { Banner = _application.Banner };

        await login.RunAsync(
            [],
            _ =>
                [
                    [53, .. Field([0x68, 0x69, 0xFF, 0x1B]), .. Field("en"), 0, 0, 7],
                    Success,
                ]
        );

        Assert.Equal(["banner hi\uFFFD\u001b"], _application.Asked);
    }

    // Some old servers leave the name of the service out.
    [Fact(Timeout = Limit)]
    public async Task The_service_may_be_accepted_without_its_name()
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([]);
        await login.ReceiveAsync();

        login.Send([6]);

        Assert.Equal("none", (await login.ReceiveAsync()).ToString());
        login.Send(Success);
        Assert.Equal("none", await login.EndAsync(running));
    }

    // sshd closes the connection when its grace time is over, whether or not a dialog is still open. The login does not wait
    // for a callback that ignores its token, and what that one returns in the end is disposed of.
    [Theory(Timeout = Limit)]
    [MemberData(nameof(Prompts))]
    public async Task The_end_of_the_connection_leaves_an_open_question(string kind)
    {
        var prompt = new OpenPrompt(_application, "late");
        await using ScriptedLogin login = Scripted(kind, prompt);
        Task<string> running = login.Start(MethodsFor(kind, prompt));
        await ReachAsync(login, kind);
        await prompt.Asked.WaitAsync(login.Token);
        var cause = new RemoteConnectionException("The server is gone.", isTransient: true);

        login.Link.End(cause);

        Assert.Same(cause, await Record.ExceptionAsync(() => login.EndAsync(running)));
        await AssertLeftAloneAsync(prompt, kind, login.Token);
    }

    [Theory(Timeout = Limit)]
    [MemberData(nameof(Prompts))]
    public async Task A_caller_that_cancels_leaves_an_open_question(string kind)
    {
        using var cancel = new CancellationTokenSource();
        var prompt = new OpenPrompt(_application, "late");
        await using ScriptedLogin login = Scripted(kind, prompt);
        Task<string> running = login.Start(MethodsFor(kind, prompt), cancel.Token);
        await ReachAsync(login, kind);
        await prompt.Asked.WaitAsync(login.Token);

        await cancel.CancelAsync();

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login.EndAsync(running));
        Assert.Equal(cancel.Token, error.CancellationToken);
        await AssertLeftAloneAsync(prompt, kind, login.Token);
    }

    [Theory(Timeout = Limit)]
    [MemberData(nameof(Prompts))]
    public Task What_a_callback_throws_after_the_end_of_the_login_is_observed(string kind) =>
        LateFailure.IsObservedAsync(async late =>
        {
            var prompt = new OpenPrompt(_application, null) { Thrown = late };
            await using ScriptedLogin login = Scripted(kind, prompt);
            Task<string> running = login.Start(MethodsFor(kind, prompt));
            await ReachAsync(login, kind);
            await prompt.Asked.WaitAsync(login.Token);
            login.Link.End(new RemoteConnectionException("The server is gone.", isTransient: true));
            await Assert.ThrowsAsync<RemoteConnectionException>(() => login.EndAsync(running));

            prompt.Answer();
        });

    // An application may close its dialog as soon as the token of the question is cancelled, which takes its time and may fail.
    // The connect waits for that as little as for the answer.
    [Fact(Timeout = Limit)]
    public Task What_a_callback_does_when_its_token_is_cancelled_holds_nobody_up() =>
        LateFailure.IsObservedAsync(async late =>
        {
            using var closed = new ManualResetEventSlim();
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var left = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var answer = new TaskCompletionSource<RemoteSecret?>(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var login = new ScriptedLogin();
            CancellationToken limit = login.Token;
            Task<string> running = login.Start([
                new SshPasswordAuthentication(
                    (_, token) =>
                    {
                        token.Register(() =>
                        {
                            closed.Wait(limit);
                            left.SetResult();
                            throw late;
                        });
                        asked.SetResult();
                        return new ValueTask<RemoteSecret?>(answer.Task);
                    }
                ),
            ]);
            await login.GreetAsync("password");
            await asked.Task.WaitAsync(limit);

            login.Link.End(new RemoteConnectionException("The server is gone.", isTransient: true));

            await Assert.ThrowsAsync<RemoteConnectionException>(() => login.EndAsync(running));
            closed.Set();
            answer.SetResult(null);
            await left.Task.WaitAsync(limit);
        });

    // A prompt on the console blocks its thread. That must not keep the login from ending.
    [Fact(Timeout = Limit)]
    public async Task A_callback_that_blocks_its_thread_does_not_hold_up_the_end()
    {
        using var typed = new ManualResetEventSlim();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([
            new SshPasswordAuthentication(
                (_, _) =>
                {
                    asked.SetResult();
                    typed.Wait(TestContext.Current.CancellationToken);
                    return ValueTask.FromResult(_application.Give("late"));
                }
            ),
        ]);
        await login.GreetAsync("password");
        await asked.Task.WaitAsync(login.Token);

        login.Link.End(new RemoteConnectionException("The server is gone.", isTransient: true));

        await Assert.ThrowsAsync<RemoteConnectionException>(() => login.EndAsync(running));
        typed.Set();
        await LoginApplication.WaitUntilAsync(() => _application is { Given: 1, Undisposed: 0 }, login.Token);
    }

    // The thread pool may come to a callback long after the login has given it up. The application has disposed of what its
    // callback needs by then.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_has_not_started_when_the_login_ends_never_does(bool isAgent)
    {
        using var cancel = new CancellationTokenSource();
        var pool = new LatePool();
        SshAuthenticationMethod method = isAgent
            ? new SshAgentAuthentication(
                new StubConnector(_ =>
                {
                    _application.Note("connect");
                    throw new IOException("There is no agent.");
                })
            )
            : _application.Password("p");
        await using var login = new ScriptedLogin { Scheduler = pool };
        Task<string> running = login.Start([method], cancel.Token);
        await login.GreetAsync("password", "publickey");
        await LoginApplication.WaitUntilAsync(() => pool.Waiting == 1, login.Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login.EndAsync(running));
        pool.Run();

        Assert.Equal(0, pool.Waiting);
        Assert.Empty(_application.Asked);
    }

    public static TheoryData<string, string> Thrown
    {
        get
        {
            var rows = new TheoryData<string, string>();
            foreach (string prompt in (string[])[PasswordPrompt, ChangePrompt, InteractivePrompt, PassphrasePrompt, BannerPrompt])
            {
                foreach (string error in (string[])["mistake", "cancellation", "connection", "protocol"])
                {
                    rows.Add(prompt, error);
                }
            }

            return rows;
        }
    }

    // A closed dialog that throws a cancellation is not the caller's cancellation, and a callback that connects somewhere
    // itself does not break this connection's protocol. The login has no part in it: it ends, and its owner closes the link.
    [Theory(Timeout = Limit)]
    [MemberData(nameof(Thrown))]
    public async Task What_a_callback_throws_comes_out_unchanged(string kind, string error)
    {
        Exception thrown = error switch
        {
            "mistake" => new NotSupportedException("mine"),
            "cancellation" => new OperationCanceledException("mine"),
            "connection" => new RemoteConnectionException("mine", isTransient: true),
            _ => new RemoteProtocolException("mine"),
        };
        var prompt = new OpenPrompt(_application, null) { Thrown = thrown };
        prompt.Answer();
        await using ScriptedLogin login = Scripted(kind, prompt);
        Task<string> running = login.Start(MethodsFor(kind, prompt));
        await ReachAsync(login, kind);

        Assert.Same(thrown, await Record.ExceptionAsync(() => running.WaitAsync(login.Token)));

        Assert.False(login.Link.Closed.IsCompleted);
        Assert.False(login.Next.WasAttached);
    }

    // What came before the connection was lost, whether the same attempt may succeed later, and whether that is a refused login.
    // The server may restart, or its two minutes run out while a person types: nobody was refused then. A server that has had
    // enough of a user says so as a rule, and some only hang up.
    [Theory(Timeout = Limit)]
    [InlineData("nothing", true, false)]
    [InlineData("nothing", false, true)]
    [InlineData("a key that was not tried", true, false)]
    [InlineData("a key that was not tried", false, true)]
    [InlineData("a partial success", true, false)]
    [InlineData("a partial success", false, true)]
    [InlineData("a refusal", true, true)]
    [InlineData("a refusal", false, true)]
    public async Task A_lost_connection_is_a_refused_login_where_the_server_refused(
        string before,
        bool isTransient,
        bool isRefused
    )
    {
        SshPrivateKey[] keys = before switch
        {
            "nothing" => [LoginKeys.P256],
            "a key that was not tried" => [LoginKeys.SmallRsa, LoginKeys.P256],
            _ => [LoginKeys.Ed25519, LoginKeys.P256],
        };
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new SshPublicKeyAuthentication(keys)]);
        await login.GreetAsync("publickey");
        LoginMessage message = await login.ReceiveAsync();
        while (message.ToString() != "query p256 ecdsa-sha2-nistp256")
        {
            login.Send(
                before == "a refusal" ? Failure("publickey")
                : message.IsFlagged ? Partial("publickey")
                : PublicKeyOk(message)
            );
            message = await login.ReceiveAsync();
        }

        var cause = new RemoteConnectionException("The server is gone.", isTransient);
        login.Link.End(cause);

        Exception? error = await Record.ExceptionAsync(() => login.EndAsync(running));
        if (!isRefused)
        {
            Assert.Same(cause, error);
            return;
        }

        SshAuthenticationException refused = Assert.IsType<SshAuthenticationException>(error);
        Assert.Same(cause, refused.InnerException);
        Assert.False(refused.IsTransient);
        Assert.Equal(keys.Length - 1, refused.Attempts.Count);
        Assert.Contains(cause.Message, refused.Message, StringComparison.Ordinal);
        Assert.All(
            refused.Attempts,
            attempt => Assert.Contains(attempt.WhyNotTried ?? cause.Message, refused.Message, StringComparison.Ordinal)
        );
    }

    // Some servers hang up on a wrong password without a word. The empty answer to a request that asks nothing is none: sshd ends
    // each login through PAM with one.
    [Theory(Timeout = Limit)]
    [InlineData("password old", true)]
    [InlineData("password old > new", true)]
    [InlineData("answer typed", true)]
    [InlineData("answer", false)]
    public async Task A_connection_lost_in_place_of_the_answer_to_a_secret_is_a_refused_login(string last, bool isRefused)
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([
            last.StartsWith("password", StringComparison.Ordinal)
                ? new SshPasswordAuthentication((request, _) => _application.Password(request, ["old"]))
                {
                    ChangePassword = _application.NewPassword("new"),
                }
                : _application.Interactive(["typed"]),
        ]);
        LoginMessage message;
        while ((message = await login.ReceiveAsync()).ToString().TrimEnd() != last)
        {
            login.Send(
                message.ToString() switch
                {
                    "service ssh-userauth" => ServiceAccept,
                    "none" => Failure("password", "keyboard-interactive"),
                    "interactive" => Questions("", "", ("? ", false)),
                    "answer typed" => Questions("", ""),
                    _ => PasswordChange("It has expired."),
                }
            );
        }

        var cause = new RemoteConnectionException("The server is gone.", isTransient: true);
        login.Link.End(cause);

        Exception? error = await Record.ExceptionAsync(() => login.EndAsync(running));
        if (!isRefused)
        {
            Assert.Same(cause, error);
            return;
        }

        // Whoever keeps passwords goes by the attempts, and has to find the one that went out last.
        SshAuthenticationException refused = Assert.IsType<SshAuthenticationException>(error);
        Assert.Same(cause, refused.InnerException);
        string method = last.StartsWith("password", StringComparison.Ordinal) ? "password" : "keyboard-interactive";
        Assert.Equal([new SshAuthenticationAttempt(method, null, SshAuthenticationOutcome.Refused)], refused.Attempts);
    }

    // The failure holds what was tried before.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_hangs_up_after_refusals_ends_the_login_with_its_attempts()
    {
        await using var login = new ScriptedLogin();
        Task<string> running = login.Start([new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256, LoginKeys.Rsa)]);
        await login.GreetAsync("publickey", "hostbased");
        await login.ReceiveAsync();
        login.Send(Failure("publickey", "hostbased"));
        await login.ReceiveAsync();
        login.Send(Failure("publickey"));
        await login.ReceiveAsync();
        var cause = new RemoteConnectionException("The server said: Too many authentication failures", isTransient: false)
        {
            DisconnectCode = 2,
        };

        login.Link.End(cause);

        SshAuthenticationException error = await Assert.ThrowsAsync<SshAuthenticationException>(() => login.EndAsync(running));
        Assert.Same(cause, error.InnerException);
        Assert.Equal(login.Link.Endpoint, error.Endpoint);
        Assert.False(error.IsTransient);
        Assert.Contains("Too many authentication failures", error.Message, StringComparison.Ordinal);
        Assert.Equal(["publickey"], error.AcceptedMethods);
        SshAuthenticationAttempt[] attempts =
        [
            new("publickey", LoginKeys.Ed25519.PublicKey.Fingerprint, SshAuthenticationOutcome.Refused),
            new("publickey", LoginKeys.P256.PublicKey.Fingerprint, SshAuthenticationOutcome.Refused),
        ];
        Assert.Equal(attempts, error.Attempts);
    }

    // A rekey that fails, say: no login has to do with it.
    [Fact(Timeout = Limit)]
    public async Task Any_other_end_of_the_link_comes_out_as_it_is()
    {
        RemoteException[] causes =
        [
            new RemoteTimeoutException("A key exchange took too long.") { Phase = RemotePhase.Rekeying },
            new RemoteProtocolException("The server broke the protocol."),
            new RemoteException("The tunnel is gone.", isTransient: true),
        ];
        foreach (RemoteException cause in causes)
        {
            await using var login = new ScriptedLogin();
            Task<string> running = login.Start([]);
            await login.ReceiveAsync();

            login.Link.End(cause);

            Assert.Same(cause, await Record.ExceptionAsync(() => login.EndAsync(running)));
        }
    }

    // The link was closed before the login came to it, by the server or by this side.
    [Theory(Timeout = Limit)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_login_on_a_closed_link_fails_at_once(bool isServersDoing)
    {
        await using var login = new ScriptedLogin();
        RemoteConnectionException? cause = isServersDoing ? new("The server is gone.", isTransient: true) : null;
        login.Link.End(cause);
        await login.Link.DisposeAsync();

        Exception? error = await Record.ExceptionAsync(() => login.Start([_application.Password("p")]).WaitAsync(login.Token));

        if (cause is not null)
        {
            Assert.Same(cause, error);
            return;
        }

        SshAuthenticationException failed = Assert.IsType<SshAuthenticationException>(error);
        Assert.Empty(failed.Attempts);
        Assert.Empty(failed.AcceptedMethods);
        Assert.False(Assert.IsType<RemoteConnectionException>(failed.InnerException).IsTransient);
    }

    [Fact(Timeout = Limit)]
    public async Task A_login_that_is_cancelled_beforehand_says_nothing()
    {
        await using var login = new ScriptedLogin();
        var cancelled = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login.RunAsync([], _ => [Success], cancelled));

        Assert.Empty(login.Messages);
    }

    // The deployment tool: one list of methods and one key for many hosts at once. Each login counts for itself.
    [Fact(Timeout = Limit)]
    public async Task One_list_of_methods_serves_many_logins_at_once()
    {
        using RemoteSecret password = RemoteSecret.FromText("given");
        IReadOnlyList<SshAuthenticationMethod> methods =
        [
            new SshPasswordAuthentication(password),
            new SshPublicKeyAuthentication(LoginKeys.Ed25519, LoginKeys.P256),
            _application.Password("asked"),
        ];

        await Task.WhenAll(
            Enumerable
                .Range(0, 16)
                .Select(async number =>
                {
                    await using var login = new ScriptedLogin();
                    int asked = 0;
                    string method = await login.RunAsync(
                        methods,
                        message =>
                            message.ToString() switch
                            {
                                "password given" => [Partial("publickey", "password")],
                                "query ed25519 ssh-ed25519" => [Failure("publickey", "password")],
                                "query p256 ecdsa-sha2-nistp256" => [PublicKeyOk(message)],
                                "sign p256 ecdsa-sha2-nistp256" => [Failure("publickey", "password")],
                                "password asked" => ++asked == 3 ? [Success] : [Failure("password")],
                                _ => [Failure("password", "publickey")],
                            }
                    );
                    Assert.Equal("password", method);
                    Assert.Equal(8, login.Heard.Count());
                })
        );

        Assert.Equal(16 * 3, _application.Asked.Count());
        Assert.Equal(0, _application.Undisposed);
        Assert.False(LoginApplication.IsDisposed(password));
    }

    // Its token has told the callback that nobody waits for it, and the secret that it gives all the same is disposed of. The
    // one for a banner has no token and gives nothing. A changed password comes after the one that has expired.
    private async Task AssertLeftAloneAsync(OpenPrompt prompt, string kind, CancellationToken cancellationToken)
    {
        if (kind == BannerPrompt)
        {
            prompt.Answer();
            return;
        }

        await prompt.Left.WaitAsync(cancellationToken);
        prompt.Answer();
        int given = kind == ChangePrompt ? 2 : 1;
        await LoginApplication.WaitUntilAsync(
            () => _application.Given == given && _application.Undisposed == 0,
            cancellationToken
        );
    }

    private static ScriptedLogin Scripted(string kind, OpenPrompt prompt) =>
        new() { Banner = kind == BannerPrompt ? _ => prompt.Show() : null };

    // The methods of a login that comes to this question, and to no other.
    private SshAuthenticationMethod[] MethodsFor(string kind, OpenPrompt prompt)
    {
        switch (kind)
        {
            case ChangePrompt:
                return
                [
                    new SshPasswordAuthentication((_, _) => ValueTask.FromResult(_application.Give("old")))
                    {
                        ChangePassword = (_, token) => prompt.AskAsync(token),
                    },
                ];
            case InteractivePrompt:
                return
                [
                    new SshKeyboardInteractiveAuthentication(
                        async (_, token) =>
                            await prompt.AskAsync(token) is { } answer ? (IReadOnlyList<RemoteSecret>)[answer] : null
                    ),
                ];
            case PassphrasePrompt:
                string path = Path.Combine(_folder.FullName, "id");
                File.WriteAllText(path, OpenSshKeyFileTests.Aes256Ctr);
                return [new SshPublicKeyAuthentication([path], (_, token) => prompt.AskAsync(token))];
            default:
                return [new SshPasswordAuthentication((_, token) => prompt.AskAsync(token))];
        }
    }

    // Plays the server up to the message that raises the question.
    private static async Task ReachAsync(ScriptedLogin login, string kind)
    {
        if (kind == BannerPrompt)
        {
            await login.ReceiveAsync();
            login.Send(Banner("hi"));
            return;
        }

        await login.GreetAsync("password", "publickey", "keyboard-interactive");
        if (kind == PasswordPrompt)
        {
            return;
        }

        LoginMessage message = await login.ReceiveAsync();
        login.Send(
            kind switch
            {
                ChangePrompt => PasswordChange("Expired."),
                InteractivePrompt => Questions("", "", ("Code: ", false)),
                _ => PublicKeyOk(message),
            }
        );
    }

    // A thread pool that starts nothing until the test lets it.
    private sealed class LatePool : TaskScheduler
    {
        private readonly ConcurrentQueue<Task> _tasks = new();

        public int Waiting => _tasks.Count;

        public void Run()
        {
            while (_tasks.TryDequeue(out Task? task))
            {
                TryExecuteTask(task);
            }
        }

        protected override void QueueTask(Task task) => _tasks.Enqueue(task);

        protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

        protected override IEnumerable<Task> GetScheduledTasks() => _tasks;
    }

    // A question that stays open until the test answers it, whatever becomes of its token.
    private sealed class OpenPrompt(LoginApplication application, string? answer)
    {
        private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _left = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // What it throws in place of an answer.
        public Exception? Thrown { get; init; }

        public Task Asked => _asked.Task;

        // Completes when the token of the question is cancelled.
        public Task Left => _left.Task;

        public void Answer() => _answered.TrySetResult();

        public async ValueTask<RemoteSecret?> AskAsync(CancellationToken cancellationToken)
        {
            application.Note("question");
            await using CancellationTokenRegistration left = cancellationToken.UnsafeRegister(
                static state => ((TaskCompletionSource)state!).TrySetResult(),
                _left
            );
            _asked.TrySetResult();
            await _answered.Task;
            return Thrown is null ? application.Give(answer) : throw Thrown;
        }

        // The callback for a banner, which blocks its thread.
        public void Show()
        {
            _asked.TrySetResult();
            _answered.Task.Wait(TestContext.Current.CancellationToken);
            if (Thrown is not null)
            {
                throw Thrown;
            }
        }
    }
}
