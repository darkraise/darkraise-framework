using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// What the two proxy routes have in common: the stream they return, how they fail, and the application's Credentials.
public sealed class ProxyRouteTests
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);
    private static readonly RemoteEndpoint Target = new("host.example", 22);
    private static readonly byte[] ServerLine = "SSH-2.0-server\r\n"u8.ToArray();
    private static readonly byte[] ClientLine = "SSH-2.0-client\r\n"u8.ToArray();

    // Each kind of proxy, without a login and with one, and each message of the route that it may fail to answer.
    public static TheoryData<string, bool, int> Questions =>
        new()
        {
            { "socks5", false, 0 },
            { "socks5", false, 1 },
            { "socks5", true, 0 },
            { "socks5", true, 1 },
            { "socks5", true, 2 },
            { "http", false, 0 },
            { "http", true, 0 },
        };

    // The server behind the proxy speaks first, so its first line comes in one piece with the proxy's last answer.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5", false)]
    [InlineData("socks5", true)]
    [InlineData("http", false)]
    [InlineData("http", true)]
    public async Task The_tunnel_is_the_very_stream_to_the_proxy_at_its_first_byte(string kind, bool withLogin)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        (byte[] Heard, byte[] Said)[] steps = Steps(kind, withLogin);
        await using var proxy = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, steps[..^1]);
            await session.ExpectAsync(steps[^1].Heard);
            await session.SendAsync([.. steps[^1].Said, .. ServerLine]);
            await session.ExpectAsync(ClientLine);
            await session.ExpectEndAsync();
        });
        var via = new RecordingRoute();
        ConnectionRoute route = Route(kind, proxy.Endpoint, withLogin ? Give(TestLogin.Create()) : null, via);

        Stream stream = await route.OpenAsync(new ConnectionRequest(Target), token);

        Assert.Same(via.Opened, stream);
        Assert.Equal(proxy.Endpoint, via.Request?.Target);
        byte[] first = new byte[ServerLine.Length];
        await stream.ReadExactlyAsync(first, token);
        Assert.Equal(ServerLine, first);
        await stream.WriteAsync(ClientLine, token);
        await stream.DisposeAsync();
        await proxy.Script;
    }

    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Questions))]
    public async Task A_proxy_that_hangs_up_is_a_transient_failure_unless_it_owes_the_answer_to_a_login(
        string kind,
        bool withLogin,
        int question
    )
    {
        bool isLogin = withLogin && question == (kind == "http" ? 0 : 1);
        CancellationToken token = TestContext.Current.CancellationToken;
        (byte[] Heard, byte[] Said)[] steps = Steps(kind, withLogin);
        foreach (int said in new[] { 0, steps[question].Said.Length - 1 })
        {
            await using var proxy = new ScriptedProxy(async session =>
            {
                await PlayAsync(session, steps[..question]);
                await session.ExpectAsync(steps[question].Heard);
                await session.SendAsync(steps[question].Said[..said]);
            });
            var via = new RecordingRoute();
            ConnectionRoute route = Route(kind, proxy.Endpoint, withLogin ? Give(TestLogin.Create()) : null, via);

            Exception? error = await Record.ExceptionAsync(() => route.OpenAsync(new ConnectionRequest(Target), token));
            if (isLogin)
            {
                // Some proxies do that to a wrong password, and nobody should send it again.
                var refused = Assert.IsType<RemoteAuthenticationException>(error);
                Assert.Equal(proxy.Endpoint, refused.Endpoint);
                error = refused.InnerException;
            }

            var lost = Assert.IsType<RemoteConnectionException>(error);
            Assert.Equal(RemotePhase.ProxyHandshake, lost.Phase);
            Assert.True(lost.IsTransient);
            Assert.Equal(proxy.Endpoint, lost.Endpoint);
            Assert.False(via.Opened?.CanRead);
            await proxy.Script;
        }
    }

    // An hour passes while the application is asked. It does not count, and the clock runs on afterwards.
    [Theory(Timeout = 30_000)]
    [MemberData(nameof(Questions))]
    public async Task A_silent_proxy_is_a_timeout_of_the_handshake(string kind, bool withLogin, int question)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        (byte[] Heard, byte[] Said)[] steps = Steps(kind, withLogin);
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var proxy = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, steps[..question]);
            await session.ExpectAsync(steps[question].Heard);
            heard.SetResult();
            await session.ExpectEndAsync();
        });
        var clock = new ManualClock();
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Connecting, Target, clock, token);
        Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>> slow = (_, _) =>
        {
            clock.Advance(TimeSpan.FromHours(1));
            return ValueTask.FromResult<ProxyCredentials?>(TestLogin.Create());
        };
        ConnectionRoute route = Route(kind, proxy.Endpoint, withLogin ? slow : null);

        Task<Stream> open = route.OpenAsync(new ConnectionRequest(Target) { Time = clock, Deadline = deadline }, deadline.Token);
        await heard.Task.WaitAsync(token);
        clock.Advance(ConnectTimeout - TimeSpan.FromTicks(1));
        Assert.False(deadline.IsExpired);
        Assert.False(open.IsCompleted);
        clock.Advance(TimeSpan.FromTicks(1));

        var timeout = await Assert.ThrowsAsync<RemoteTimeoutException>(() => open.WaitAsync(token));
        Assert.Equal(RemotePhase.ProxyHandshake, timeout.Phase);
        Assert.Equal(proxy.Endpoint, timeout.Endpoint);
        await proxy.Script;
    }

    // The proxy that does not answer is the one to look at, and not the host behind it.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task A_proxy_that_cannot_be_reached_is_the_host_that_the_timeout_names(string kind)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var proxy = new RemoteEndpoint("proxy.example", 1080);
        var clock = new ManualClock();
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Resolving, Target, clock, token);
        var via = new RecordingRoute(
            async (request, cancellationToken) =>
            {
                request.Enter(RemotePhase.Connecting, request.Target);
                await new TaskCompletionSource().Task.WaitAsync(cancellationToken);
                throw new InvalidOperationException("The wait ends with its token alone.");
            }
        );

        Task<Stream> open = Route(kind, proxy, via: via)
            .OpenAsync(new ConnectionRequest(Target) { Time = clock, Deadline = deadline }, deadline.Token);
        clock.Advance(ConnectTimeout);

        var timeout = await Assert.ThrowsAsync<RemoteTimeoutException>(() => open.WaitAsync(token));
        Assert.Equal(RemotePhase.Connecting, timeout.Phase);
        Assert.Equal(proxy, timeout.Endpoint);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task A_callback_that_takes_longer_than_the_connect_timeout_still_connects(string kind)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var proxy = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, Steps(kind, withLogin: true));
            await session.ExpectEndAsync();
        });
        var clock = new ManualClock();
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Connecting, Target, clock, token);
        ConnectionRoute route = Route(
            kind,
            proxy.Endpoint,
            async (_, cancellationToken) =>
            {
                await Task.Yield();
                clock.Advance(2 * ConnectTimeout);
                return cancellationToken.IsCancellationRequested ? null : TestLogin.Create();
            }
        );

        Stream stream = await route.OpenAsync(
            new ConnectionRequest(Target) { Time = clock, Deadline = deadline },
            deadline.Token
        );

        await stream.DisposeAsync();
        await proxy.Script;
    }

    [Theory(Timeout = 30_000)]
    [InlineData("socks5", false)]
    [InlineData("socks5", true)]
    [InlineData("http", false)]
    [InlineData("http", true)]
    public async Task A_cancelled_handshake_ends_with_the_callers_token(string kind, bool withDeadline)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var proxy = new ScriptedProxy(async session =>
        {
            await session.ExpectAsync(Steps(kind, withLogin: false)[0].Heard);
            heard.SetResult();
            await session.ExpectEndAsync();
        });
        using var caller = new CancellationTokenSource();
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Connecting, Target, new ManualClock(), caller.Token);
        var request = new ConnectionRequest(Target) { Deadline = withDeadline ? deadline : null };

        Task<Stream> open = Route(kind, proxy.Endpoint).OpenAsync(request, withDeadline ? deadline.Token : caller.Token);
        await heard.Task.WaitAsync(token);
        await caller.CancelAsync();

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.WaitAsync(token));
        Assert.Equal(caller.Token, cancelled.CancellationToken);
        await proxy.Script;
    }

    // A route or a stream of the application's may link the token it is given to one of its own, and throw with that one.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task A_cancellation_carries_the_callers_token_whatever_threw_it(string kind)
    {
        using var caller = new CancellationTokenSource();
        var via = new RecordingRoute(
            async (_, cancellationToken) =>
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                await caller.CancelAsync();
                throw new OperationCanceledException(linked.Token);
            }
        );

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Route(kind, Target, via: via).OpenAsync(new ConnectionRequest(Target), caller.Token)
        );

        Assert.Equal(caller.Token, cancelled.CancellationToken);
    }

    // Of the callbacks that ignore their token, one that blocks its thread is the worst. What it registers on the token runs
    // apart from the connect as well.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5", false)]
    [InlineData("socks5", true)]
    [InlineData("http", false)]
    [InlineData("http", true)]
    public async Task A_cancelled_connect_does_not_wait_for_the_callback(string kind, bool blocks)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        await using var proxy = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, Steps(kind, withLogin: true)[..1]);
            await session.ExpectEndAsync();
        });
        using var caller = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        var asked = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<ProxyCredentials?>(TaskCreationOptions.RunContinuationsAsynchronously);
        ProxyCredentials late = TestLogin.Create();
        ConnectionRoute route = Route(
            kind,
            proxy.Endpoint,
            (_, cancellationToken) =>
            {
                cancellationToken.Register(() => release.Wait(token));
                asked.SetResult(cancellationToken);
                if (blocks)
                {
                    release.Wait(token);
                    return ValueTask.FromResult<ProxyCredentials?>(late);
                }

                return new ValueTask<ProxyCredentials?>(answer.Task);
            }
        );

        Task<Stream> open = route.OpenAsync(new ConnectionRequest(Target), caller.Token);
        CancellationToken given = await asked.Task.WaitAsync(token);
        Assert.False(given.IsCancellationRequested);
        await caller.CancelAsync();

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.WaitAsync(token));
        Assert.Equal(caller.Token, cancelled.CancellationToken);
        Assert.True(given.IsCancellationRequested);
        Assert.False(TestLogin.IsDisposed(late));

        release.Set();
        answer.SetResult(late);
        await TestLogin.DisposedAsync(late, token);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task A_token_that_is_cancelled_already_asks_and_opens_nothing(string kind)
    {
        var cancelled = new CancellationToken(canceled: true);
        bool asked = false;
        var via = new RecordingRoute();
        ConnectionRoute route = Route(
            kind,
            Target,
            (_, _) =>
            {
                asked = true;
                return ValueTask.FromResult<ProxyCredentials?>(null);
            },
            via
        );

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            route.OpenAsync(new ConnectionRequest(Target), cancelled)
        );

        Assert.Equal(cancelled, thrown.CancellationToken);
        Assert.False(asked);
        Assert.Null(via.Opened);
    }

    // The callback was still being asked, or the read of a stream that ignores its token was still open, when the connect was
    // cancelled.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5", true)]
    [InlineData("socks5", false)]
    [InlineData("http", true)]
    [InlineData("http", false)]
    public Task What_fails_after_the_connect_has_ended_is_observed(string kind, bool inTheCallback) =>
        LateFailure.IsObservedAsync(async late =>
        {
            using var caller = new CancellationTokenSource();
            var answer = new TaskCompletionSource<ProxyCredentials?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var read = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool wantsLogin = inTheCallback && kind == "socks5";
            bool isReading = false;
            var stream = new ScriptedStream(
                (buffer, _) =>
                {
                    if (wantsLogin)
                    {
                        wantsLogin = false;
                        Convert.FromHexString("0502").CopyTo(buffer);
                        return ValueTask.FromResult(2);
                    }

                    isReading = true;
                    return new ValueTask<int>(read.Task);
                }
            );
            ConnectionRoute route = Route(
                kind,
                Target,
                inTheCallback
                    ? (_, _) =>
                    {
                        asked.SetResult();
                        return new ValueTask<ProxyCredentials?>(answer.Task);
                    }
                    : null,
                new RecordingRoute((_, _) => Task.FromResult<Stream>(stream))
            );

            Task<Stream> open = route.OpenAsync(new ConnectionRequest(Target), caller.Token);
            if (inTheCallback)
            {
                await asked.Task;
            }

            await caller.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
            if (inTheCallback)
            {
                answer.SetException(late);
            }

            if (isReading)
            {
                read.SetException(new IOException("The connection is gone.", late));
            }
        });

    [Theory(Timeout = 30_000)]
    [InlineData("socks5", true)]
    [InlineData("socks5", false)]
    [InlineData("http", true)]
    [InlineData("http", false)]
    public async Task What_the_callback_throws_comes_out_unchanged(string kind, bool atOnce)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        Exception[] failures =
        [
            new InvalidOperationException("There is no password store."),
            new OperationCanceledException("The user closed the prompt."),
            new RemoteConnectionException("The password server is gone.", isTransient: true),
        ];
        foreach (Exception failure in failures)
        {
            await using var proxy = new ScriptedProxy(async session =>
            {
                await PlayAsync(session, Steps(kind, withLogin: true)[..1]);
                await session.ExpectEndAsync();
            });
            using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Connecting, Target, new ManualClock(), token);
            ConnectionRoute route = Route(
                kind,
                proxy.Endpoint,
                (_, _) => atOnce ? throw failure : ValueTask.FromException<ProxyCredentials?>(failure)
            );

            Exception? thrown = await Record.ExceptionAsync(() =>
                route.OpenAsync(new ConnectionRequest(Target) { Deadline = deadline }, deadline.Token)
            );

            Assert.Same(failure, thrown);
            if (kind == "socks5")
            {
                // The connection it was asked for is closed.
                await proxy.Script;
            }
        }
    }

    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task An_answer_longer_than_the_limit_of_the_request_breaks_the_protocol(string kind)
    {
        await using var proxy = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, Steps(kind, withLogin: false));
            await session.ExpectEndAsync();
        });
        var via = new RecordingRoute();
        var request = new ConnectionRequest(Target) { Limits = new RemoteLimits { MaxProxyResponseLength = 9 } };

        var breach = await Assert.ThrowsAsync<RemoteProtocolException>(() =>
            Route(kind, proxy.Endpoint, via: via).OpenAsync(request, TestContext.Current.CancellationToken)
        );

        Assert.Equal(nameof(RemoteLimits.MaxProxyResponseLength), breach.Limit);
        Assert.Equal(proxy.Endpoint, breach.Endpoint);
        Assert.False(via.Opened?.CanRead);
        await proxy.Script;
    }

    // The proxy answers only when it sees them gone.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5", 1)]
    [InlineData("http", 0)]
    public async Task Credentials_are_disposed_as_soon_as_they_are_sent(string kind, int login)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        ProxyCredentials credentials = TestLogin.Create();
        (byte[] Heard, byte[] Said)[] steps = Steps(kind, withLogin: true);
        await using var proxy = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, steps[..login]);
            await session.ExpectAsync(steps[login].Heard);
            await TestLogin.DisposedAsync(credentials, token);
            await session.SendAsync(steps[login].Said);
            await PlayAsync(session, steps[(login + 1)..]);
            await session.ExpectEndAsync();
        });

        Stream stream = await Route(kind, proxy.Endpoint, Give(credentials)).OpenAsync(new ConnectionRequest(Target), token);

        await stream.DisposeAsync();
        await proxy.Script;
    }

    // The interface that a zone names is one of this machine: without it, the proxy would be asked for another address.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task The_zone_of_an_address_is_refused_before_anybody_is_asked(string kind)
    {
        var via = new RecordingRoute();
        bool asked = false;
        ConnectionRoute route = Route(
            kind,
            Target,
            (_, _) =>
            {
                asked = true;
                return ValueTask.FromResult<ProxyCredentials?>(null);
            },
            via
        );

        foreach (string host in new[] { "fe80::1%1", "[fe80::1%eth0]" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() =>
                route.OpenAsync(new ConnectionRequest(new RemoteEndpoint(host, 22)), TestContext.Current.CancellationToken)
            );
        }

        Assert.Null(via.Request);
        Assert.False(asked);
    }

    // Closing a connection that is gone may fail as well, and nobody needs to hear of it.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5", false)]
    [InlineData("socks5", true)]
    [InlineData("http", false)]
    [InlineData("http", true)]
    public async Task The_failure_of_a_connection_that_the_stream_runs_through_passes_unchanged(string kind, bool onWrite)
    {
        var cause = new RemoteConnectionException(
            "The jump host is gone.",
            isTransient: true,
            new RemoteEndpoint("jump.example", 22)
        );
        var stream = new ScriptedStream((_, _) => ValueTask.FromException<int>(cause))
        {
            WriteFailure = onWrite ? cause : null,
            CloseFailure = new IOException("There is nothing to close."),
        };

        Exception? thrown = await Record.ExceptionAsync(() => OpenOverAsync(kind, stream, TestContext.Current.CancellationToken));

        Assert.Same(cause, thrown);
        Assert.True(stream.IsDisposed);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("socks5", false)]
    [InlineData("socks5", true)]
    [InlineData("http", false)]
    [InlineData("http", true)]
    public async Task A_connection_that_breaks_is_a_transient_failure_with_the_cause_inside(string kind, bool onWrite)
    {
        Exception[] causes =
        [
            new IOException("The read failed.", new SocketException((int)SocketError.ConnectionReset)),
            new IOException("The pipe is broken."),
            new ObjectDisposedException("stream"),
        ];
        string[] reasons = ["ConnectionReset", nameof(IOException), nameof(ObjectDisposedException)];
        for (int i = 0; i < causes.Length; i++)
        {
            Exception cause = causes[i];
            var stream = new ScriptedStream((_, _) => ValueTask.FromException<int>(cause))
            {
                WriteFailure = onWrite ? cause : null,
            };

            var lost = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
                OpenOverAsync(kind, stream, TestContext.Current.CancellationToken)
            );

            Assert.Same(cause, lost.InnerException);
            Assert.True(lost.IsTransient);
            Assert.Equal(RemotePhase.ProxyHandshake, lost.Phase);
            Assert.Contains(reasons[i], lost.Message, StringComparison.Ordinal);
            Assert.True(stream.IsDisposed);
        }
    }

    // That is what a socket reports now and then when its call is cancelled in the moment in which it begins.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task A_call_that_was_aborted_by_the_token_is_no_lost_connection(string kind)
    {
        using var caller = new CancellationTokenSource();
        var stream = new ScriptedStream(
            (_, _) =>
            {
                caller.Cancel();
                var aborted = new SocketException((int)SocketError.OperationAborted);
                return ValueTask.FromException<int>(new IOException("The read failed.", aborted));
            }
        );

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => OpenOverAsync(kind, stream, caller.Token));

        Assert.Equal(caller.Token, cancelled.CancellationToken);
        Assert.True(stream.IsDisposed);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task A_stream_that_ignores_its_token_does_not_hold_the_connect_up(string kind)
    {
        var never = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stream = new ScriptedStream((_, _) => new ValueTask<int>(never.Task));
        using var caller = new CancellationTokenSource();

        Task<Stream> open = OpenOverAsync(kind, stream, caller.Token);
        Assert.False(open.IsCompleted);
        await caller.CancelAsync();

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            open.WaitAsync(TestContext.Current.CancellationToken)
        );
        Assert.Equal(caller.Token, cancelled.CancellationToken);
        Assert.True(stream.IsDisposed);
    }

    [Fact(Timeout = 30_000)]
    public async Task Each_host_on_the_way_is_reported_and_logged_in_order()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var far = new RemoteEndpoint("far.example", 3128);
        await using var near = new ScriptedProxy(async session =>
        {
            await session.ExpectAsync(Convert.FromHexString("050100"));
            await session.SendAsync(Convert.FromHexString("0500"));
            await session.ExpectAsync(Convert.FromHexString("050100030B6661722E6578616D706C650C38"));
            await session.SendAsync(Convert.FromHexString("05000001000000000000"));
            await PlayAsync(session, Steps("http", withLogin: true));
            await session.ExpectEndAsync();
        });
        var progress = new RecordingProgress();
        var logger = new RecordingLogger();
        var route = new HttpConnectRoute(far) { Credentials = Give(TestLogin.Create()), Via = new Socks5Route(near.Endpoint) };

        Stream stream = await route.OpenAsync(new ConnectionRequest(Target) { Progress = progress, Logger = logger }, token);

        await stream.DisposeAsync();
        await near.Script;
        Assert.Equal(
            [
                new RemoteProgress(RemotePhase.Connecting, near.Endpoint),
                new RemoteProgress(RemotePhase.ProxyHandshake, near.Endpoint),
                new RemoteProgress(RemotePhase.ProxyHandshake, far),
            ],
            progress.Steps
        );
        Assert.Equal(
            [
                $"Connecting to {near.Endpoint} at 127.0.0.1.",
                $"Connected to {near.Endpoint} at 127.0.0.1.",
                $"Asking the proxy {near.Endpoint} for a tunnel to far.example:3128.",
                $"The proxy {near.Endpoint} opened a tunnel to far.example:3128.",
                "Asking the proxy far.example:3128 for a tunnel to host.example:22.",
                "The proxy far.example:3128 opened a tunnel to host.example:22.",
            ],
            logger.Lines
        );
    }

    // Each question names its own proxy, whichever comes first: a login that went to the other one would be a password given
    // away.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5", "socks5")]
    [InlineData("socks5", "http")]
    [InlineData("http", "socks5")]
    [InlineData("http", "http")]
    public async Task Each_of_two_proxies_is_named_in_its_question_and_gets_its_own_login(string nearKind, string farKind)
    {
        var far = new RemoteEndpoint("far.example", 3128);
        await using var proxies = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, Steps(nearKind, far, "near", "first"));
            await PlayAsync(session, Steps(farKind, Target, "far", "second"));
            await session.ExpectEndAsync();
        });
        var asked = new ConcurrentQueue<RemoteEndpoint>();
        ConnectionRoute near = Route(nearKind, proxies.Endpoint, FindLogin);

        Stream stream = await Route(farKind, far, FindLogin, near)
            .OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken);

        await stream.DisposeAsync();
        await proxies.Script;
        Assert.Equal(2, asked.Count);
        Assert.Contains(proxies.Endpoint, asked);
        Assert.Contains(far, asked);

        ValueTask<ProxyCredentials?> FindLogin(ProxyCredentialsRequest request, CancellationToken cancellationToken)
        {
            asked.Enqueue(request.Proxy);
            return ValueTask.FromResult<ProxyCredentials?>(
                request.Proxy == far ? TestLogin.Create("far", "second") : TestLogin.Create("near", "first")
            );
        }
    }

    // What the user has to look at: the host when the proxy did not reach it, and else the proxy, which will not.
    [Theory(Timeout = 30_000)]
    [InlineData("socks5", "0501", true)]
    [InlineData("socks5", "0502", false)]
    [InlineData("socks5", "0503", true)]
    [InlineData("socks5", "0504", true)]
    [InlineData("socks5", "0505", true)]
    [InlineData("socks5", "0506", true)]
    [InlineData("socks5", "0507", false)]
    [InlineData("socks5", "0508", false)]
    [InlineData("http", "HTTP/1.1 403 Forbidden\r\n\r\n", false)]
    [InlineData("http", "HTTP/1.1 407 Proxy Authentication Required\r\n\r\n", false)]
    [InlineData("http", "HTTP/1.1 502 Bad Gateway\r\n\r\n", true)]
    [InlineData("http", "HTTP/1.1 504 Gateway Timeout\r\n\r\n", true)]
    public async Task A_refusal_is_about_the_host_only_where_the_proxy_did_not_reach_it(string kind, string said, bool isHost)
    {
        (byte[] Heard, byte[] Said)[] steps = Steps(kind, withLogin: false);
        await using var proxy = new ScriptedProxy(async session =>
        {
            await PlayAsync(session, steps[..^1]);
            await session.ExpectAsync(steps[^1].Heard);
            await session.SendAsync(kind == "http" ? Encoding.ASCII.GetBytes(said) : Convert.FromHexString(said));
            await session.ExpectEndAsync();
        });

        var refusal = await Assert.ThrowsAnyAsync<RemoteException>(() =>
            Route(kind, proxy.Endpoint).OpenAsync(new ConnectionRequest(Target), TestContext.Current.CancellationToken)
        );

        Assert.Equal(isHost ? Target : proxy.Endpoint, refusal.Endpoint);
        Assert.Equal(isHost, refusal.IsTransient);
        await proxy.Script;
    }

    // The timeout is logged by the route it ends, once, and names the phase it ended.
    [Fact(Timeout = 30_000)]
    public async Task A_failure_is_logged_once()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var heard = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var proxy = new ScriptedProxy(async session =>
        {
            await session.ExpectAsync(Steps("http", withLogin: false)[0].Heard);
            heard.SetResult();
            await session.ExpectEndAsync();
        });
        var clock = new ManualClock();
        var logger = new RecordingLogger();
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Connecting, Target, clock, token);
        Task<Stream> open = new HttpConnectRoute(proxy.Endpoint).OpenAsync(
            new ConnectionRequest(Target) { Logger = logger, Deadline = deadline },
            deadline.Token
        );
        await heard.Task.WaitAsync(token);
        clock.Advance(ConnectTimeout);

        var timeout = await Assert.ThrowsAsync<RemoteTimeoutException>(() => open.WaitAsync(token));

        Assert.Single(logger.Lines, line => line == timeout.Message);

        var refused = new RecordingLogger();
        var lost = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            new HttpConnectRoute(new RemoteEndpoint("127.0.0.1", 1))
            {
                Via = new DirectRoute { LocalAddress = IPAddress.Parse("192.0.2.1") },
            }.OpenAsync(new ConnectionRequest(Target) { Logger = refused }, token)
        );
        Assert.Single(refused.Lines, line => line == lost.Message);
    }

    [Theory]
    [InlineData("socks5")]
    [InlineData("http")]
    public async Task What_a_route_cannot_do_without_is_not_null(string kind)
    {
        Assert.Throws<ArgumentNullException>(() => Route(kind, null!));
        Assert.Throws<ArgumentNullException>(() =>
            kind == "socks5" ? new Socks5Route(Target) { Via = null! } : (object)new HttpConnectRoute(Target) { Via = null! }
        );
        await Assert.ThrowsAsync<ArgumentNullException>(() => Route(kind, Target).OpenAsync(null!));
        Assert.Throws<ArgumentNullException>(() => new ProxyCredentialsRequest(null!));
        Assert.Throws<ArgumentNullException>(() => new ProxyCredentialsRequest(Target) { Proxy = null! });
        var empty = new RecordingRoute((_, _) => Task.FromResult<Stream>(null!));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Route(kind, Target, via: empty).OpenAsync(new ConnectionRequest(Target))
        );
        Assert.Same(ConnectionRoute.Direct, kind == "socks5" ? new Socks5Route(Target).Via : new HttpConnectRoute(Target).Via);
    }

    private static Task<Stream> OpenOverAsync(string kind, ScriptedStream stream, CancellationToken cancellationToken) =>
        Route(kind, new RemoteEndpoint("proxy.example", 1080), via: new RecordingRoute((_, _) => Task.FromResult<Stream>(stream)))
            .OpenAsync(new ConnectionRequest(Target), cancellationToken);

    private static ConnectionRoute Route(
        string kind,
        RemoteEndpoint proxy,
        Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>>? credentials = null,
        ConnectionRoute? via = null
    ) =>
        kind switch
        {
            "socks5" => new Socks5Route(proxy) { Credentials = credentials, Via = via ?? ConnectionRoute.Direct },
            "http" => new HttpConnectRoute(proxy) { Credentials = credentials, Via = via ?? ConnectionRoute.Direct },
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown kind of proxy."),
        };

    private static Func<ProxyCredentialsRequest, CancellationToken, ValueTask<ProxyCredentials?>> Give(
        ProxyCredentials credentials
    ) => (_, _) => ValueTask.FromResult<ProxyCredentials?>(credentials);

    // What a proxy hears from a route to host.example:22, with the login user and password or without one, and what it says
    // to that until the tunnel stands (RFC 1928, RFC 1929, RFC 9110 section 9.3.6, RFC 7617).
    private static (byte[] Heard, byte[] Said)[] Steps(string kind, bool withLogin)
    {
        (string Heard, string Said)[] steps = (kind, withLogin) switch
        {
            ("socks5", false) => [("050100", "0500"), ("050100030C686F73742E6578616D706C650016", "05000001000000000000")],
            ("socks5", true) =>
            [
                ("05020002", "0502"),
                ("0104757365720870617373776F7264", "0100"),
                ("050100030C686F73742E6578616D706C650016", "05000001000000000000"),
            ],
            (_, false) =>
            [
                (Hex("CONNECT host.example:22 HTTP/1.1\r\nHost: host.example:22\r\n\r\n"), Hex("HTTP/1.1 200 OK\r\n\r\n")),
            ],
            (_, true) =>
            [
                (
                    Hex(
                        "CONNECT host.example:22 HTTP/1.1\r\nHost: host.example:22\r\n"
                            + "Proxy-Authorization: Basic dXNlcjpwYXNzd29yZA==\r\n\r\n"
                    ),
                    Hex("HTTP/1.1 200 OK\r\n\r\n")
                ),
            ],
        };
        return [.. steps.Select(step => (Convert.FromHexString(step.Heard), Convert.FromHexString(step.Said)))];
    }

    // The same for another target, a name, and another login.
    private static (byte[] Heard, byte[] Said)[] Steps(string kind, RemoteEndpoint target, string userName, string password)
    {
        if (kind == "http")
        {
            string login = Convert.ToBase64String(Encoding.ASCII.GetBytes($"{userName}:{password}"));
            string request = $"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\nProxy-Authorization: Basic {login}\r\n\r\n";
            return [(Encoding.ASCII.GetBytes(request), "HTTP/1.1 200 OK\r\n\r\n"u8.ToArray())];
        }

        return
        [
            ([5, 2, 0, 2], [5, 2]),
            ([1, .. Counted(userName), .. Counted(password)], [1, 0]),
            ([5, 1, 0, 3, .. Counted(target.Host), (byte)(target.Port >> 8), (byte)target.Port], [5, 0, 0, 1, 0, 0, 0, 0, 0, 0]),
        ];

        static byte[] Counted(string text) => [(byte)text.Length, .. Encoding.ASCII.GetBytes(text)];
    }

    private static string Hex(string text) => Convert.ToHexString(Encoding.ASCII.GetBytes(text));

    private static async Task PlayAsync(ScriptedProxy.Session session, (byte[] Heard, byte[] Said)[] steps)
    {
        foreach ((byte[] heard, byte[] said) in steps)
        {
            await session.ExpectAsync(heard);
            await session.SendAsync(said);
        }
    }
}
