using System.Collections.Concurrent;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Ssh;

// A connection that is made again when it is lost: when it goes on, how long it waits, when it stops, and what everybody who
// works with it sees of that. Each connect meets a scripted server of its own, and the clock moves only when the test moves it.
public sealed class SshReconnectingConnectionTests
{
    private const int Limit = 60_000;

    private static readonly RemoteEndpoint ProxyHost = new("proxy.test", 1080);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The first connect has the caller there to see how it fails, so a misspelt name is not looked up until the end of time.
    [Fact(Timeout = Limit)]
    public async Task The_first_connect_fails_as_any_other_and_is_not_repeated()
    {
        var clock = new ManualClock();
        var away = new RemoteConnectionException("The host is away.", isTransient: true);
        await using var host = new ReconnectHost { Arriving = (_, _) => Task.FromException(away) };
        Assert.Same(away, await Record.ExceptionAsync(() => ConnectAsync(host.OptionsOn(clock))));
        await clock.WaitUntilDisarmedAsync();
        clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, host.Connects);

        ArgumentNullException nothing = await Assert.ThrowsAsync<ArgumentNullException>(() => ConnectAsync(null!));
        Assert.Equal("options", nothing.ParamName);
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Port = 0;
        ArgumentException wrong = await Assert.ThrowsAsync<ArgumentException>(() => ConnectAsync(options));
        Assert.StartsWith("Port is 0;", wrong.Message, StringComparison.Ordinal);
        options = host.OptionsOn(clock);
        options.HostKeyVerifier = null!;
        await Assert.ThrowsAsync<ArgumentException>(() => ConnectAsync(options));

        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshReconnectingConnection.ConnectAsync(host.OptionsOn(clock), cancellationToken: source.Token)
        );
        Assert.Equal(source.Token, cancelled.CancellationToken);
        Assert.Equal(1, host.Connects);
    }

    // The network goes away and comes back. What was open on the lost connection stays failed, and the next one works.
    [Fact(Timeout = Limit)]
    public async Task A_lost_connection_is_made_again()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        using var source = new CancellationTokenSource();
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            host.OptionsOn(clock),
            cancellationToken: source.Token
        );

        // The token was that of the first connect alone.
        await source.CancelAsync();
        var events = new ReconnectEvents(connection);
        SshConnection first = connection.Current!;
        Assert.Equal(SshReconnectState.Connected, connection.State);
        Assert.Same(first, await connection.WaitForConnectionAsync(Token));
        await using SshShell shell = await first.OpenShellAsync(cancellationToken: Token);
        Task<int> read = shell.ReadAsync(new byte[8], Token).AsTask();

        host.Server.Cut();
        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() => read);

        // Whoever has just lost a shell waits for the next connection and is never given the one that is gone.
        Assert.Null(connection.Current);
        Task<SshConnection> next = connection.WaitForConnectionAsync(Token);
        SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
        Assert.Equal(1, waiting.Attempt);
        Assert.InRange(waiting.Delay, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1));
        Assert.Same(cause, waiting.Failure);
        Assert.Same(cause, await Record.ExceptionAsync(() => first.Closed));
        Assert.Equal(SshReconnectState.Waiting, connection.State);
        clock.Advance(waiting.Delay - TimeSpan.FromMilliseconds(1));
        Assert.Equal(1, host.Connects);
        Assert.False(next.IsCompleted);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        SshReconnectEventArgs connecting = await events.NextAsync(SshReconnectState.Connecting);
        Assert.Equal(1, connecting.Attempt);
        Assert.Equal(TimeSpan.Zero, connecting.Delay);
        Assert.Same(cause, connecting.Failure);
        SshReconnectEventArgs connected = await events.NextAsync(SshReconnectState.Connected);
        Assert.Equal(1, connected.Attempt);
        Assert.Equal(TimeSpan.Zero, connected.Delay);
        Assert.Null(connected.Failure);

        SshConnection second = await next.WaitAsync(Token);
        Assert.NotSame(first, second);
        Assert.Same(second, connection.Current);
        Assert.Same(second, await connection.WaitForConnectionAsync(Token));
        Assert.Equal(SshReconnectState.Connected, connection.State);
        Assert.Equal(0, (await second.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
        Assert.Same(cause, await Record.ExceptionAsync(() => shell.ReadAsync(new byte[8], Token).AsTask()));
        Assert.False(connection.Closed.IsCompleted);
        Assert.True(events.IsEmpty);
        Assert.Equal(2, host.Connects);
    }

    // The options are those of the first connect, whatever has become of the object since, and their callbacks are asked anew.
    [Fact(Timeout = Limit)]
    public async Task Every_attempt_goes_by_the_options_of_the_first_connect()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost(static _ => new SshServerPeerOptions { Banner = "Hello." });
        var verifier = new StubVerifier();
        var progress = new RecordingProgress();
        var banners = new ConcurrentQueue<string>();
        int prompts = 0;
        SshConnectionOptions options = host.OptionsOn(clock);
        options.HostKeyVerifier = verifier;
        options.Progress = progress;
        options.Banner = banners.Enqueue;
        options.Authentication =
        [
            new SshPasswordAuthentication(
                (_, _) =>
                {
                    Interlocked.Increment(ref prompts);
                    return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText("password"));
                }
            ),
        ];
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        options.Host = "elsewhere.test";
        options.Port = 2222;
        options.UserName = "nobody";
        options.HostKeyVerifier = null!;
        options.Authentication = [];
        options.Progress = null;
        options.Banner = null;
        options.Route = ConnectionRoute.Direct;

        SshConnection second = await host.ComeBackAsync(connection, events, clock);
        Assert.Equal("password", second.Info.AuthenticationMethod);
        Assert.Equal(2, host.Connects);
        Assert.All(host.Targets, static target => Assert.Equal(new RemoteEndpoint(SshFace.Host, 22), target));
        Assert.Equal(2, verifier.Asked.Count());
        Assert.Equal(2, prompts);
        Assert.Equal(2, banners.Count);
        Assert.Equal(2, progress.Steps.Count(static step => step.Phase == RemotePhase.Authentication));
    }

    // So are the jump hosts on the way, wherever they stand on it. An application that takes the same object for its next host
    // would otherwise lead a connection there that was made long ago.
    [Theory(Timeout = Limit)]
    [InlineData("alone")]
    [InlineData("behind another jump host")]
    [InlineData("behind a SOCKS5 proxy")]
    [InlineData("behind an HTTP proxy")]
    public async Task Every_attempt_goes_by_the_jump_hosts_of_the_first_connect(string where)
    {
        var clock = new ManualClock();
        var second = new RemoteEndpoint("second-jump.test", 22);
        int logins = 0;
        await using var host = new ReconnectHost(_ => JumpServer());
        SshConnectionOptions jumpHost = host.OptionsOn(clock);
        jumpHost.Host = "jump.test";
        var jump = new SshJumpRoute(jumpHost);
        SshConnectionOptions options = host.OptionsOn(clock);
        SshConnectionOptions behind = host.OptionsOn(clock);
        (behind.Host, behind.UserName, behind.Route) = (second.Host, "somebody else", jump);
        options.Route = where switch
        {
            "behind another jump host" => new SshJumpRoute(behind),
            "behind a SOCKS5 proxy" => new Socks5Route(ProxyHost) { Via = jump, Credentials = LogIn },
            "behind an HTTP proxy" => new HttpConnectRoute(ProxyHost) { Via = jump, Credentials = LogIn },
            _ => jump,
        };

        // What is changed before the first connect counts, although the routes are there.
        jumpHost.UserName = "somebody else";
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        foreach (SshConnectionOptions changed in new[] { jumpHost, behind })
        {
            changed.Host = "elsewhere.test";
            changed.UserName = "nobody";
            changed.HostKeyVerifier = null!;
            changed.Authentication = [];
            changed.Route = ConnectionRoute.Direct;
        }

        SshConnection next = await host.ComeBackAsync(connection, events, clock);
        Assert.Equal(0, (await next.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
        Assert.Equal(2, host.Connects);
        Assert.All(host.Targets, static target => Assert.Equal(new RemoteEndpoint("jump.test", 22), target));
        Assert.Equal(where.EndsWith("proxy", StringComparison.Ordinal) ? 2 : 0, logins);

        ValueTask<ProxyCredentials?> LogIn(ProxyCredentialsRequest request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref logins);
            return ValueTask.FromResult<ProxyCredentials?>(TestLogin.Create());
        }

        SshServerPeerOptions JumpServer() => new() { UserName = "somebody else", Program = LeadOnAsync };

        // The tunnel of a jump host: to the next jump host, to a proxy with the host behind it, or to the host.
        async Task LeadOnAsync(PeerSession session)
        {
            var tunnel = new PeerTunnel(session);
            if (session.Target == ProxyHost)
            {
                await (where == "behind an HTTP proxy" ? PlayHttpProxyAsync(tunnel) : PlayProxyAsync(tunnel, login: 0, reply: 0));
            }

            await using var server = new SshServerPeer(session.Target == second ? JumpServer() : null);
            await server.ServeAsync(tunnel, Token);
        }
    }

    // Attempt n waits twice as long as the one before it, up to LongestDelay. Only a connection that has lasted that long lets
    // the count begin again, so a server that lets the user in and hangs up is asked less and less often.
    [Fact(Timeout = Limit)]
    public async Task The_waits_double_until_a_connection_has_lasted()
    {
        var clock = new ManualClock();
        var away = new RemoteConnectionException("The host is away.", isTransient: true);
        await using var host = new ReconnectHost
        {
            Arriving = (number, _) => number is > 1 and < 7 ? Task.FromException(away) : Task.CompletedTask,
        };
        var policy = new SshReconnectPolicy { FirstDelay = TimeSpan.FromSeconds(1), LongestDelay = TimeSpan.FromSeconds(10) };
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            host.OptionsOn(clock),
            policy,
            Token
        );
        var events = new ReconnectEvents(connection);
        host.Server.Cut();
        int[] seconds = [1, 2, 4, 8, 10, 10];
        for (int attempt = 1; attempt <= seconds.Length; attempt++)
        {
            SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
            TimeSpan most = TimeSpan.FromSeconds(seconds[attempt - 1]);
            Assert.Equal(attempt, waiting.Attempt);
            Assert.InRange(waiting.Delay, most / 2, most);
            Assert.Equal(attempt > 1, ReferenceEquals(away, waiting.Failure));
            clock.Advance(waiting.Delay);
            Assert.Equal(attempt, (await events.NextAsync(SshReconnectState.Connecting)).Attempt);
        }

        Assert.Equal(6, (await events.NextAsync(SshReconnectState.Connected)).Attempt);
        clock.Advance(TimeSpan.FromSeconds(9.999));
        host.Server.Cut();
        SshReconnectEventArgs early = await events.NextAsync(SshReconnectState.Waiting);
        Assert.Equal(7, early.Attempt);
        Assert.InRange(early.Delay, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10));
        clock.Advance(early.Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        Assert.Equal(7, (await events.NextAsync(SshReconnectState.Connected)).Attempt);

        clock.Advance(TimeSpan.FromSeconds(10));
        host.Server.Cut();
        SshReconnectEventArgs late = await events.NextAsync(SshReconnectState.Waiting);
        Assert.Equal(1, late.Attempt);
        Assert.InRange(late.Delay, TimeSpan.FromSeconds(0.5), TimeSpan.FromSeconds(1));
    }

    [Fact(Timeout = Limit)]
    public async Task After_the_last_attempt_it_stops_with_what_that_one_met()
    {
        var clock = new ManualClock();
        RemoteConnectionException[] failures =
        [
            .. new[] { "one", "two", "three" }.Select(static name => new RemoteConnectionException(name, isTransient: true)),
        ];
        await using var host = new ReconnectHost
        {
            Arriving = (number, _) => number == 1 ? Task.CompletedTask : Task.FromException(failures[number - 2]),
        };
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            host.OptionsOn(clock),
            new SshReconnectPolicy { MaxAttempts = 3 },
            Token
        );
        var events = new ReconnectEvents(connection);
        host.Server.Cut();
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
            Assert.Equal(attempt, waiting.Attempt);
            clock.Advance(waiting.Delay);
            await events.NextAsync(SshReconnectState.Connecting);
        }

        await ExpectStopAsync(connection, events, failures[2]);
        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(4, host.Connects);
    }

    // A login that worked is no success as long as the server drops the connection right behind it.
    [Fact(Timeout = Limit)]
    public async Task A_connection_that_did_not_last_counts_as_an_attempt_that_failed()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        await using SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
            host.OptionsOn(clock),
            new SshReconnectPolicy { MaxAttempts = 2 },
            Token
        );
        var events = new ReconnectEvents(connection);
        await host.ComeBackAsync(connection, events, clock);
        SshConnection last = await host.ComeBackAsync(connection, events, clock);
        host.Server.Cut();
        RemoteConnectionException cause = await Assert.ThrowsAsync<RemoteConnectionException>(() => last.Closed.WaitAsync(Token));
        Assert.True(cause.IsTransient);
        await ExpectStopAsync(connection, events, cause);
        Assert.Equal(3, host.Connects);
    }

    // What the next attempt would only meet again stops it at once, on the open connection as in an attempt. A wrong password
    // that is sent once a minute locks the account.
    [Theory(Timeout = Limit)]
    [InlineData("the server says goodbye for good")]
    [InlineData("the server breaks the protocol")]
    [InlineData("the host has another key")]
    [InlineData("the password is another one")]
    [InlineData("the password prompt throws")]
    [InlineData("the verifier cancels by itself")]
    [InlineData("the key was disposed too early")]
    [InlineData("the password was disposed too early")]
    public async Task What_time_does_not_mend_stops_it_at_once(string what)
    {
        var clock = new ManualClock();
        var failure = new TestFailure();
        var cancelled = new OperationCanceledException("The application's own.");
        using SshPrivateKey key = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(PeerKeys.Ed25519UserFile));
        using RemoteSecret password = RemoteSecret.FromText("password");
        int asked = 0;
        await using var host = new ReconnectHost(number => new SshServerPeerOptions
        {
            Password = what == "the password is another one" && number > 1 ? "changed" : "password",
        });
        SshConnectionOptions options = host.OptionsOn(clock);
        Type expected = typeof(RemoteConnectionException);
        switch (what)
        {
            case "the server breaks the protocol":
                expected = typeof(RemoteProtocolException);
                break;
            case "the host has another key":
                options.HostKeyVerifier = new StubVerifier(
                    (_, _) =>
                        ValueTask.FromResult(
                            Interlocked.Increment(ref asked) == 1 ? HostKeyDecision.Accept : HostKeyDecision.Reject
                        )
                );
                expected = typeof(SshHostKeyException);
                break;
            case "the password is another one":
                expected = typeof(SshAuthenticationException);
                break;
            case "the password prompt throws":
                options.Authentication =
                [
                    new SshPasswordAuthentication(
                        (_, _) =>
                            Interlocked.Increment(ref asked) == 1
                                ? ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText("password"))
                                : throw failure
                    ),
                ];
                expected = typeof(TestFailure);
                break;
            case "the verifier cancels by itself":
                options.HostKeyVerifier = new StubVerifier(
                    (_, _) =>
                        Interlocked.Increment(ref asked) == 1 ? ValueTask.FromResult(HostKeyDecision.Accept) : throw cancelled
                );
                expected = typeof(OperationCanceledException);
                break;
            case "the key was disposed too early":
                options.Authentication = [new SshPublicKeyAuthentication(key)];
                expected = typeof(ObjectDisposedException);
                break;
            case "the password was disposed too early":
                options.Authentication = [new SshPasswordAuthentication(password)];
                expected = typeof(ObjectDisposedException);
                break;
        }

        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        int connects = 1;
        switch (what)
        {
            case "the server says goodbye for good":
                await host.Server.DisconnectAsync(2, "Goodbye.").WaitAsync(Token);
                break;
            case "the server breaks the protocol":
                // Data of a channel that ends behind the number of the message.
                await host.Server.SendAsync(new byte[] { SshMessage.ChannelData }).WaitAsync(Token);
                break;
            default:
                key.Dispose();
                password.Dispose();
                clock.Advance((await host.LoseAsync(events)).Delay);
                await events.NextAsync(SshReconnectState.Connecting);
                connects = 2;
                break;
        }

        SshReconnectEventArgs stopped = await events.NextAsync(SshReconnectState.Stopped);
        Assert.Equal(expected, stopped.Failure?.GetType());
        Assert.True(stopped.Failure is not TestFailure || ReferenceEquals(failure, stopped.Failure));
        Assert.True(stopped.Failure is not OperationCanceledException || ReferenceEquals(cancelled, stopped.Failure));
        Assert.True(stopped.Failure is not RemoteException { IsTransient: true });
        Assert.Equal(0, stopped.Attempt);
        Assert.Equal(TimeSpan.Zero, stopped.Delay);
        await ExpectStoppedAsync(connection, events, stopped.Failure!);
        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(connects, host.Connects);
    }

    // Each connection says again what is old about it.
    [Fact(Timeout = Limit)]
    public async Task A_connection_to_an_old_server_comes_back_with_the_same_algorithms_and_warns_again()
    {
        var clock = new ManualClock();
        var logger = new RecordingLogger();
        await using var host = new ReconnectHost(static _ => OldServer());
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Algorithms = SshAlgorithms.Legacy;
        options.Logger = logger;
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);

        // The connection goes by its own copy.
        options.Algorithms = SshAlgorithms.Modern;
        SshConnection second = await host.ComeBackAsync(connection, events, clock);

        Assert.Equal(2, host.Connects);
        Assert.Equal(["diffie-hellman-group14-sha1", "ssh-rsa", "hmac-sha1"], second.Info.LegacyAlgorithms);
        string warning = $"Warning: {SshFace.Host}:22: in use for an old server: diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1";
        Assert.Equal(
            [warning, warning],
            logger.Lines.Where(static line => line.Contains("an old server", StringComparison.Ordinal))
        );
    }

    // Whoever is on the path can make a host look old once the connection is lost, and nobody is asked at that moment.
    [Fact(Timeout = Limit)]
    public async Task A_host_that_seems_to_be_an_old_one_all_at_once_stops_it()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost(static number => number == 1 ? new SshServerPeerOptions() : OldServer());
        await using SshReconnectingConnection connection = await ConnectAsync(host.OptionsOn(clock));
        var events = new ReconnectEvents(connection);

        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        SshReconnectEventArgs stopped = await events.NextAsync(SshReconnectState.Stopped);

        SshAlgorithmException refused = Assert.IsType<SshAlgorithmException>(stopped.Failure);
        Assert.True(refused.LegacyWouldHelp);
        Assert.False(refused.IsTransient);
        await ExpectStoppedAsync(connection, events, refused);
        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(2, host.Connects);
    }

    // The proxy answers with code 5, connection refused (RFC 1928 section 6): the host is still starting.
    [Fact(Timeout = Limit)]
    public async Task A_proxy_that_does_not_reach_the_host_is_asked_again()
    {
        var clock = new ManualClock();
        byte[] replies = [0, 5, 5, 0];
        await using var host = new ReconnectHost
        {
            Proxy = (number, stream) => PlayProxyAsync(stream, login: null, replies[number - 1]),
        };
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Route = new Socks5Route(ProxyHost) { Via = host };
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        host.Server.Cut();
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
            Assert.Equal(attempt, waiting.Attempt);
            RemoteConnectionException failure = Assert.IsType<RemoteConnectionException>(waiting.Failure);
            if (attempt > 1)
            {
                Assert.Equal(RemotePhase.ProxyHandshake, failure.Phase);
            }

            clock.Advance(waiting.Delay);
            await events.NextAsync(SshReconnectState.Connecting);
        }

        await events.NextAsync(SshReconnectState.Connected);
        Assert.Equal(0, (await connection.Current!.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
        Assert.Equal(4, host.Connects);
    }

    // Its refusal of the login, or of the host by its rules (code 2), will be the same in a minute, and the login would be sent
    // once more each time.
    [Theory(Timeout = Limit)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_proxy_that_refuses_is_asked_once(bool refusesLogin, bool hangsUp)
    {
        var clock = new ManualClock();
        int logins = 0;
        await using var host = new ReconnectHost
        {
            Proxy = (number, stream) =>
                PlayProxyAsync(
                    stream,
                    login: number > 1 && refusesLogin ? (byte)1 : (byte)0,
                    reply: number > 1 ? (byte)2 : (byte)0,
                    hangsUp: number > 1 && hangsUp
                ),
        };
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Route = new Socks5Route(ProxyHost)
        {
            Via = host,
            Credentials = (_, _) =>
            {
                Interlocked.Increment(ref logins);
                return ValueTask.FromResult<ProxyCredentials?>(TestLogin.Create());
            },
        };
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);

        SshReconnectEventArgs stopped = await events.NextAsync(SshReconnectState.Stopped);
        Assert.Equal(
            refusesLogin ? typeof(RemoteAuthenticationException) : typeof(RemoteConnectionException),
            stopped.Failure?.GetType()
        );
        await ExpectStoppedAsync(connection, events, stopped.Failure!);
        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(2, logins);
        Assert.Equal(2, host.Connects);
    }

    // The server goes away while a person types the password. It has refused nothing, so this is a lost link and no failed login.
    [Fact(Timeout = Limit)]
    public async Task A_link_that_breaks_during_the_login_is_tried_again()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        int prompts = 0;
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Authentication =
        [
            new SshPasswordAuthentication(
                async (_, token) =>
                {
                    if (Interlocked.Increment(ref prompts) == 2)
                    {
                        host.Server.Cut();
                        await Task.Delay(Timeout.Infinite, token);
                    }

                    return RemoteSecret.FromText("password");
                }
            ),
        ];
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);

        SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
        Assert.Equal(2, waiting.Attempt);
        RemoteConnectionException broken = Assert.IsType<RemoteConnectionException>(waiting.Failure);
        Assert.Equal(RemotePhase.Authentication, broken.Phase);
        clock.Advance(waiting.Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
        Assert.Equal(3, prompts);
    }

    // Some servers hang up on a wrong password without a word. Sent again at every attempt, it would lock the account.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_password_that_got_no_answer_is_not_sent_again(bool isPrompted)
    {
        var clock = new ManualClock();
        ReconnectHost host = null!;
        host = new ReconnectHost(number => new SshServerPeerOptions
        {
            Outgoing = payload =>
            {
                if (number != 2 || payload.IsEmpty || payload.Span[0] != SshMessage.UserAuthSuccess)
                {
                    return [payload];
                }

                host.Server.Cut();
                return [];
            },
        });
        await using ReconnectHost owned = host;
        SshConnectionOptions options = host.OptionsOn(clock);
        using RemoteSecret password = RemoteSecret.FromText("password");
        options.Authentication =
        [
            isPrompted
                ? new SshKeyboardInteractiveAuthentication(
                    (_, _) => ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>([RemoteSecret.FromText("password")])
                )
                : new SshPasswordAuthentication(password),
        ];
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);

        SshReconnectEventArgs stopped = await events.NextAsync(SshReconnectState.Stopped);
        SshAuthenticationException failure = Assert.IsType<SshAuthenticationException>(stopped.Failure);
        Assert.IsType<RemoteConnectionException>(failure.InnerException);
        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(2, host.Connects);
    }

    // A server that keeps the link and says nothing has judged nothing: it hangs, or the network does.
    [Fact(Timeout = Limit)]
    public async Task A_password_that_only_waits_too_long_is_sent_again()
    {
        var clock = new ManualClock();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new ReconnectHost(number => new SshServerPeerOptions
        {
            Outgoing = payload =>
            {
                if (number != 2 || payload.IsEmpty || payload.Span[0] != SshMessage.UserAuthSuccess)
                {
                    return [payload];
                }

                arrived.SetResult();
                return [];
            },
        });
        SshConnectionOptions options = host.OptionsOn(clock);
        using RemoteSecret password = RemoteSecret.FromText("password");
        options.Authentication = [new SshPasswordAuthentication(password)];
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await arrived.Task.WaitAsync(Token);

        clock.Advance(options.AuthenticationTimeout);

        SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
        Assert.Equal(RemotePhase.Authentication, Assert.IsType<RemoteTimeoutException>(waiting.Failure).Phase);
        clock.Advance(waiting.Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
    }

    // Each attempt has the whole of ConnectTimeout, and one that it ends is followed by another.
    [Fact(Timeout = Limit)]
    public async Task An_attempt_that_takes_too_long_is_followed_by_another()
    {
        var clock = new ManualClock();
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new ReconnectHost
        {
            Arriving = (number, token) =>
            {
                if (number != 2)
                {
                    return Task.CompletedTask;
                }

                arrived.SetResult();
                return Task.Delay(Timeout.Infinite, token);
            },
        };
        SshConnectionOptions options = host.OptionsOn(clock);
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await arrived.Task.WaitAsync(Token);
        clock.Advance(options.ConnectTimeout - TimeSpan.FromMilliseconds(1));
        Assert.Equal(SshReconnectState.Connecting, connection.State);
        clock.Advance(TimeSpan.FromMilliseconds(1));

        SshReconnectEventArgs waiting = await events.NextAsync(SshReconnectState.Waiting);
        Assert.Equal(2, waiting.Attempt);
        Assert.IsType<RemoteTimeoutException>(waiting.Failure);
        clock.Advance(waiting.Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
    }

    // The application ends it. That is the end in order, whatever it was doing, and it leaves neither an attempt nor a timer.
    [Theory(Timeout = Limit)]
    [InlineData(SshReconnectState.Connected)]
    [InlineData(SshReconnectState.Waiting)]
    [InlineData(SshReconnectState.Connecting)]
    public async Task Disposing_it_ends_whatever_it_is_doing(SshReconnectState state)
    {
        var clock = new ManualClock();
        var arrived = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new ReconnectHost
        {
            Arriving = (number, token) =>
            {
                if (number == 1)
                {
                    return Task.CompletedTask;
                }

                arrived.SetResult(token);
                return Task.Delay(Timeout.Infinite, token);
            },
        };
        SshReconnectingConnection connection = await ConnectAsync(host.OptionsOn(clock));
        var events = new ReconnectEvents(connection);
        SshConnection first = connection.Current!;
        Task<SshConnection>? next = null;
        if (state != SshReconnectState.Connected)
        {
            SshReconnectEventArgs waiting = await host.LoseAsync(events);
            next = connection.WaitForConnectionAsync(Token);
            if (state == SshReconnectState.Connecting)
            {
                clock.Advance(waiting.Delay);
                await events.NextAsync(SshReconnectState.Connecting);
                await arrived.Task.WaitAsync(Token);
            }
        }

        await connection.DisposeAsync();
        await ExpectEndInOrderAsync(connection, events);
        Assert.True(first.Closed.IsCompleted);
        Assert.Throws<ObjectDisposedException>(() =>
            connection.AddForward(SshForwardRequest.Dynamic(SshForwardAddress.Loopback(0)))
        );
        if (next is not null)
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => next.WaitAsync(Token));
        }

        if (state == SshReconnectState.Connecting)
        {
            Assert.True((await arrived.Task).IsCancellationRequested);
        }

        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(state == SshReconnectState.Connecting ? 2 : 1, host.Connects);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(async () => await connection.DisposeAsync(), Token)));
        Assert.True(events.IsEmpty);
    }

    // The connection belongs to this object, and ending the one says that the other is not wanted any more.
    [Fact(Timeout = Limit)]
    public async Task Disposing_the_current_connection_ends_it_in_order()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        await using SshReconnectingConnection connection = await ConnectAsync(host.OptionsOn(clock));
        var events = new ReconnectEvents(connection);
        SshConnection second = await host.ComeBackAsync(connection, events, clock);

        await second.DisposeAsync();
        await ExpectEndInOrderAsync(connection, events);
        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(2, host.Connects);
    }

    // A connection whose link has just broken closes a moment later. Who disposes it in that moment, because he wants no more of
    // it, gets no other one.
    [Fact(Timeout = Limit)]
    public async Task Disposing_the_connection_while_it_is_being_lost_ends_it_in_order()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        var route = new HeldRoute(host);
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Route = route;
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        SshConnection current = connection.Current!;
        host.Server.Cut();
        await route.Closing.WaitAsync(Token);
        Assert.False(current.Closed.IsCompleted);

        Task disposing = current.DisposeAsync().AsTask();
        route.Release();
        await disposing.WaitAsync(Token);

        // Closed still says how the link has ended.
        await Assert.ThrowsAsync<RemoteConnectionException>(() => current.Closed);
        await ExpectEndInOrderAsync(connection, events);
        await clock.WaitUntilDisarmedAsync();
        Assert.Equal(1, host.Connects);
    }

    // An application disposes what it had, late, and goes on with the next one.
    [Fact(Timeout = Limit)]
    public async Task Disposing_a_connection_that_has_closed_changes_nothing()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        await using SshReconnectingConnection connection = await ConnectAsync(host.OptionsOn(clock));
        var events = new ReconnectEvents(connection);
        SshConnection first = connection.Current!;
        host.Server.Cut();
        await Assert.ThrowsAsync<RemoteConnectionException>(() => first.Closed.WaitAsync(Token));

        await first.DisposeAsync();
        clock.Advance((await events.NextAsync(SshReconnectState.Waiting)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
        Assert.NotSame(first, await connection.WaitForConnectionAsync(Token));
    }

    [Fact(Timeout = Limit)]
    public async Task Cancelling_a_wait_ends_that_wait_alone()
    {
        var clock = new ManualClock();
        await using var host = new ReconnectHost();
        await using SshReconnectingConnection connection = await ConnectAsync(host.OptionsOn(clock));
        var events = new ReconnectEvents(connection);
        SshReconnectEventArgs waiting = await host.LoseAsync(events);
        using var source = new CancellationTokenSource();
        Task<SshConnection> givenUp = connection.WaitForConnectionAsync(source.Token);
        Task<SshConnection> patient = connection.WaitForConnectionAsync(Token);

        await source.CancelAsync();
        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => givenUp);
        Assert.Equal(source.Token, cancelled.CancellationToken);
        cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            connection.WaitForConnectionAsync(source.Token)
        );
        Assert.Equal(source.Token, cancelled.CancellationToken);
        Assert.False(patient.IsCompleted);

        clock.Advance(waiting.Delay);
        SshConnection next = await patient.WaitAsync(Token);
        Assert.Same(next, connection.Current);
    }

    // The handlers are the application's. They hear every change, one at a time and in order. One that takes its time holds up no
    // connection, and one that throws keeps nothing from the others.
    [Fact(Timeout = Limit)]
    public async Task Handlers_hear_the_changes_in_order_and_hold_nothing_up()
    {
        CancellationToken token = Token;
        var clock = new ManualClock();
        var log = new SessionLog();
        var released = new TaskCompletionSource();
        int inside = 0;
        int together = 0;
        await using var host = new ReconnectHost();
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Logger = log;
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var first = new ReconnectEvents(connection);
        connection.StateChanged += static (_, _) => throw new TestFailure();
        connection.StateChanged += (_, _) =>
        {
            together += Interlocked.Increment(ref inside) - 1;
            released.Task.Wait(token);
            Interlocked.Decrement(ref inside);
        };
        var last = new ReconnectEvents(connection);

        SshReconnectEventArgs waiting = await host.LoseAsync(first);
        Task<SshConnection> next = connection.WaitForConnectionAsync(token);
        clock.Advance(waiting.Delay);
        SshConnection second = await next.WaitAsync(token);
        Assert.Equal(0, (await second.RunCommandAsync("true", cancellationToken: token)).Exit.ExitCode);
        Assert.Equal(SshReconnectState.Connected, connection.State);
        Assert.True(first.IsEmpty);
        Assert.True(last.IsEmpty);

        released.SetResult();
        await connection.DisposeAsync();
        await last.NextAsync(SshReconnectState.Waiting);
        await last.NextAsync(SshReconnectState.Connecting);
        await last.NextAsync(SshReconnectState.Connected);
        await last.NextAsync(SshReconnectState.Stopped);
        Assert.Equal(0, together);
        Assert.Equal(4, log.Lines.Count(static line => line.Level == LogLevel.Warning));
    }

    // A handler that ends it and waits for that sits on the thread that tells the handlers, and on none that the end needs.
    [Fact(Timeout = Limit)]
    public async Task A_handler_may_end_it_and_wait_for_the_end()
    {
        var clock = new ManualClock();
        var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = new ReconnectHost();
        await using SshReconnectingConnection connection = await ConnectAsync(host.OptionsOn(clock));
        connection.StateChanged += (sender, change) =>
        {
            if (change.State == SshReconnectState.Waiting)
            {
                var sending = (SshReconnectingConnection)sender!;
                ended.SetResult(sending.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(30)));
            }
        };

        host.Server.Cut();
        Assert.True(await ended.Task.WaitAsync(Token));
        Assert.True(connection.Closed.IsCompletedSuccessfully);
        Assert.Equal(SshReconnectState.Stopped, connection.State);
    }

    // What an operator reads at Information: the loss with its cause, each attempt, the return, and the end. What a callback of
    // the application or its route has thrown shows by its type alone, at every level, for its words may hold anything.
    [Fact(Timeout = Limit)]
    public async Task Each_step_is_a_line_at_information_and_foreign_words_are_none()
    {
        const string Mark = "k3yb0ard-c4t";
        var clock = new ManualClock();
        var log = new SessionLog();
        await using var host = new ReconnectHost
        {
            Arriving = static (number, _) =>
                number switch
                {
                    2 => Task.FromException(new RemoteConnectionException("The host is away.", isTransient: true)),
                    4 => Task.FromException(new InvalidOperationException(Mark)),
                    _ => Task.CompletedTask,
                },
        };
        SshConnectionOptions options = host.OptionsOn(clock);
        options.Logger = log;
        await using SshReconnectingConnection connection = await ConnectAsync(options);
        var events = new ReconnectEvents(connection);
        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        clock.Advance((await events.NextAsync(SshReconnectState.Waiting)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
        clock.Advance((await host.LoseAsync(events)).Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Stopped);

        string[] lines =
        [
            .. log.Lines.Where(static line => line.Level == LogLevel.Information).Select(static line => line.Message),
        ];
        Assert.All(
            new[] { "attempt 1", "attempt 2", "attempt 3" },
            attempt =>
            {
                // The wait for it, and its start.
                Assert.True(lines.Count(line => line.Contains(attempt, StringComparison.OrdinalIgnoreCase)) >= 2, attempt);
            }
        );
        Assert.Contains(lines, static line => line.Contains("The host is away.", StringComparison.Ordinal));
        Assert.Contains(lines, static line => line.Contains("is back after attempt 2", StringComparison.Ordinal));
        Assert.Contains(lines, static line => line.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, static line => line.Message.Contains(Mark, StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, static line => line.Level > LogLevel.Information);
    }

    // An application that goes by the events need look at neither Closed nor the wait.
    [Fact(Timeout = Limit)]
    public Task Nobody_has_to_look_at_how_it_stopped() =>
        LateFailure.IsObservedAsync(async late =>
        {
            var clock = new ManualClock();
            await using var host = new ReconnectHost
            {
                Arriving = (number, _) => number == 1 ? Task.CompletedTask : Task.FromException(late),
            };
            SshReconnectingConnection connection = await ConnectAsync(host.OptionsOn(clock));
            var events = new ReconnectEvents(connection);
            clock.Advance((await host.LoseAsync(events)).Delay);
            await events.NextAsync(SshReconnectState.Connecting);
            Assert.Same(late, (await events.NextAsync(SshReconnectState.Stopped)).Failure);
            await connection.DisposeAsync();
        });

    // Links break, connects fail and the application ends it, each at a moment that the seed decides. Whoever works with it goes
    // on with the next connection until he hears of the end, the changes follow one another as they may, and nothing comes later.
    [Theory(Timeout = Limit)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task An_end_at_any_moment_leaves_nobody_waiting(int seed)
    {
        var random = new Random(seed);
        var away = new RemoteConnectionException("The host is away.", isTransient: true);
        var policy = new SshReconnectPolicy
        {
            FirstDelay = TimeSpan.FromMilliseconds(1),
            LongestDelay = TimeSpan.FromMilliseconds(1),
        };
        for (int round = 0; round < 4; round++)
        {
            await using var host = new ReconnectHost(static _ => new SshServerPeerOptions
            {
                KeyExchanges = ["curve25519-sha256"],
            })
            {
                Arriving = (number, _) => number % 3 == 0 ? Task.FromException(away) : Task.CompletedTask,
            };
            SshReconnectingConnection connection = await SshReconnectingConnection.ConnectAsync(
                SshFace.OptionsFor(host),
                policy,
                Token
            );
            var events = new ReconnectEvents(connection);
            Task[] users = [.. Enumerable.Range(0, 4).Select(_ => UseAsync(connection))];
            for (int cuts = random.Next(5); cuts > 0; cuts--)
            {
                await PauseAsync(random);
                host.Server.Cut();
            }

            await PauseAsync(random);
            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () => await connection.DisposeAsync(), Token)));
            await Task.WhenAll(users).WaitAsync(Token);
            Assert.True(connection.Closed.IsCompletedSuccessfully);
            int connects = host.Connects;
            SshReconnectState last = SshReconnectState.Connected;
            while (last != SshReconnectState.Stopped)
            {
                SshReconnectEventArgs change = await events.NextAsync();
                Assert.True(MayFollow(last, change.State), $"{change.State} came after {last}.");
                last = change.State;
            }

            Assert.True(events.IsEmpty);
            Assert.Equal(connects, host.Connects);
        }
    }

    // A server with nothing that SshAlgorithms.Modern has but its cipher.
    private static SshServerPeerOptions OldServer() =>
        new()
        {
            KeyExchanges = ["diffie-hellman-group14-sha1"],
            HostKeys = [PeerKeys.RsaHost],
            HostKeyAlgorithms = ["ssh-rsa"],
            Ciphers = ["aes256-ctr"],
            Macs = ["hmac-sha1"],
            Markers = [],
        };

    private static Task<SshReconnectingConnection> ConnectAsync(SshConnectionOptions options) =>
        SshReconnectingConnection.ConnectAsync(options, cancellationToken: Token);

    // The next change is the end with this failure, and everybody hears the same of it.
    private static async Task ExpectStopAsync(SshReconnectingConnection connection, ReconnectEvents events, Exception failure)
    {
        Assert.Same(failure, (await events.NextAsync(SshReconnectState.Stopped)).Failure);
        await ExpectStoppedAsync(connection, events, failure);
    }

    // The change to Stopped has been heard.
    private static async Task ExpectStoppedAsync(SshReconnectingConnection connection, ReconnectEvents events, Exception failure)
    {
        Assert.Same(failure, await Record.ExceptionAsync(() => connection.Closed.WaitAsync(Token)));
        Assert.True(connection.Closed.IsFaulted);
        Assert.Equal(SshReconnectState.Stopped, connection.State);
        Assert.Null(connection.Current);
        Assert.Same(failure, await Record.ExceptionAsync(() => connection.WaitForConnectionAsync(Token)));

        // Disposing it is allowed, throws nothing, and changes nothing about how it ended.
        await connection.DisposeAsync();
        Assert.True(connection.Closed.IsFaulted);
        Assert.Same(failure, await Record.ExceptionAsync(() => connection.WaitForConnectionAsync(Token)));
        Assert.True(events.IsEmpty);
    }

    private static async Task ExpectEndInOrderAsync(SshReconnectingConnection connection, ReconnectEvents events)
    {
        SshReconnectEventArgs stopped = await events.NextAsync(SshReconnectState.Stopped);
        Assert.Equal(0, stopped.Attempt);
        Assert.Equal(TimeSpan.Zero, stopped.Delay);
        Assert.Null(stopped.Failure);
        await connection.Closed.WaitAsync(Token);
        Assert.Equal(SshReconnectState.Stopped, connection.State);
        Assert.Null(connection.Current);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => connection.WaitForConnectionAsync(Token));
    }

    // Works on whatever connection there is until there will be no other one.
    private static async Task UseAsync(SshReconnectingConnection connection)
    {
        while (true)
        {
            SshConnection current;
            try
            {
                current = await connection.WaitForConnectionAsync(Token);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            try
            {
                SshCommandResult result = await current.RunCommandAsync("true", cancellationToken: Token);
                Assert.Equal(new TerminalExit(0), result.Exit);
            }
            catch (Exception e) when (e is RemoteConnectionException or ObjectDisposedException)
            {
                // The connection is gone, or its owner has just ended it.
            }
        }
    }

    private static async Task PauseAsync(Random random)
    {
        for (int pause = random.Next(3_000); pause > 0; pause--)
        {
            await Task.Yield();
        }
    }

    private static bool MayFollow(SshReconnectState before, SshReconnectState after) =>
        after switch
        {
            SshReconnectState.Waiting => before is SshReconnectState.Connected or SshReconnectState.Connecting,
            SshReconnectState.Connecting => before == SshReconnectState.Waiting,
            SshReconnectState.Connected => before == SshReconnectState.Connecting,
            _ => true,
        };

    // The proxy's side of RFC 1928, up to the first byte of the tunnel, and in it the login of RFC 1929 when there is a status to
    // answer it with, of which 0 alone takes it. It says whether the host was reached, which is what the reply 0 means.
    private static async Task<bool> PlayProxyAsync(Stream stream, byte? login, byte reply, bool hangsUp = false)
    {
        await stream.ReadExactlyAsync(new byte[login is null ? 3 : 4]);
        await stream.WriteAsync(new byte[] { 5, login is null ? (byte)0 : (byte)2 });
        if (login is { } status)
        {
            // A version, and behind a length each "user" and "password".
            await stream.ReadExactlyAsync(new byte[1 + 1 + 4 + 1 + 8]);
            if (hangsUp)
            {
                return false;
            }

            await stream.WriteAsync(new byte[] { 1, status });
            if (status != 0)
            {
                return false;
            }
        }

        byte[] head = new byte[5];
        await stream.ReadExactlyAsync(head);
        await stream.ReadExactlyAsync(new byte[head[4] + 2]);
        await stream.WriteAsync(new byte[] { 5, reply, 0, 1, 0, 0, 0, 0, 0, 0 });
        return reply == 0;
    }

    // The proxy's side of RFC 9110 section 9.3.6 for a request without a body, which it grants.
    private static async Task PlayHttpProxyAsync(Stream stream)
    {
        var request = new StringBuilder();
        byte[] next = new byte[1];
        while (!request.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            await stream.ReadExactlyAsync(next);
            request.Append((char)next[0]);
        }

        await stream.WriteAsync("HTTP/1.1 200 OK\r\n\r\n"u8.ToArray());
    }

    private sealed class TestFailure() : Exception("The application's own.");
}

// Leads where another route leads, by a stream that is not disposed until the test lets it be.
internal sealed class HeldRoute(ConnectionRoute inner) : ConnectionRoute
{
    private readonly TaskCompletionSource _closing = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Ends when a stream is to be disposed.
    public Task Closing => _closing.Task;

    public void Release() => _released.TrySetResult();

    public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default) =>
        new HeldStream(this, await inner.OpenAsync(request, cancellationToken));

    private sealed class HeldStream(HeldRoute route, Stream inner) : PeerStream
    {
        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(buffer, cancellationToken);

        public override async ValueTask DisposeAsync()
        {
            route._closing.TrySetResult();
            await route._released.Task;
            await inner.DisposeAsync();
            await base.DisposeAsync();
        }
    }
}
