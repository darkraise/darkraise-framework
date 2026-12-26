using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Channels;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;

namespace Darkraise.Tests.Remote.Ssh;

// A host that is reached through another SSH server. A jump host here is a scripted server, and what runs on its tunnels is the
// next one.
public sealed class SshJumpRouteTests
{
    private const int Limit = 60_000;
    private const string OpenTunnel = "direct-tcpip";

    private static readonly RemoteEndpoint Jump = new("jump.test", 22);
    private static readonly RemoteEndpoint SecondJump = new("second-jump.test", 22);
    private static readonly RemoteEndpoint Target = new("db.internal", 2222);
    private static readonly RemoteEndpoint Proxy = new("proxy.test", 1080);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_host_is_checked_and_logged_in_to_through_the_jump_host(bool isShared)
    {
        await using var target = new SshServerPeer(new SshServerPeerOptions { HostKeys = [PeerKeys.EcdsaP256Host] });
        var led = new TaskCompletionSource<RemoteEndpoint?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using SshServerPeer jump = JumpHost(session =>
        {
            led.SetResult(session.Target);
            return LeadAsync(session, target);
        });
        SshConnectionOptions jumpOptions = OptionsFor(Jump, jump.Route);
        var jumpVerifier = new StubVerifier();
        jumpOptions.HostKeyVerifier = jumpVerifier;
        await using SshConnection? shared = isShared ? await SshConnection.ConnectAsync(jumpOptions, Token) : null;
        SshJumpRoute route = shared is null ? new SshJumpRoute(jumpOptions) : new SshJumpRoute(shared);
        SshConnectionOptions options = OptionsFor(Target, route);
        var verifier = new StubVerifier();
        options.HostKeyVerifier = verifier;

        await using (SshConnection connection = await SshConnection.ConnectAsync(options, Token))
        {
            Assert.Equal(Target, connection.Endpoint);
            Assert.Equal(Target, await led.Task);
            HostKeyContext ofJump = Assert.Single(jumpVerifier.Asked);
            Assert.Equal(Jump, ofJump.Endpoint);
            Assert.Equal(PeerKeys.OtherEd25519Host.PublicKey, ofJump.Key);
            HostKeyContext ofTarget = Assert.Single(verifier.Asked);
            Assert.Equal(Target, ofTarget.Endpoint);
            Assert.Equal(PeerKeys.EcdsaP256Host.PublicKey, ofTarget.Key);

            byte[] typed = [.. Enumerable.Range(0, 300_000).Select(static i => (byte)(i * 7))];
            await using SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
            Task typing = TypeAsync(command.StandardInput, typed);
            byte[] echo = new byte[typed.Length];
            await command.StandardOutput.ReadExactlyAsync(echo, Token);
            await typing;
            Assert.Equal(typed, echo);
        }

        // The tunnel is closed, and with it the connection that was made for it alone.
        await target.Completion.WaitAsync(Token);
        if (shared is null)
        {
            await jump.Completion.WaitAsync(Token);
        }
        else
        {
            await jump.ReceivedAsync(SshMessage.ChannelClose, Token);
            await AssertLivesAsync(shared);
        }

        static async Task TypeAsync(Stream input, byte[] typed)
        {
            await input.WriteAsync(typed, Token);
            await input.DisposeAsync();
        }
    }

    // The exception is made for one host of the way. What the one behind it is offered is what it gets without a hop, to the byte
    // behind the number of the message and its random cookie.
    [Fact(Timeout = Limit)]
    public async Task An_old_jump_host_gets_the_old_algorithms_and_the_host_behind_it_none()
    {
        const int cookieEnd = 17;
        await using var direct = new SshServerPeer();
        await using (await SshConnection.ConnectAsync(OptionsFor(Target, direct.Route), Token)) { }
        byte[] expected = await direct.ReceivedAsync(SshMessage.KexInit, Token);

        await using var target = new SshServerPeer();
        await using var jump = new SshServerPeer(
            new SshServerPeerOptions
            {
                KeyExchanges = ["diffie-hellman-group14-sha1"],
                HostKeys = [PeerKeys.RsaHost],
                HostKeyAlgorithms = ["ssh-rsa"],
                Ciphers = ["aes256-ctr"],
                Macs = ["hmac-sha1"],
                Markers = [],
                Program = session => LeadAsync(session, target),
            }
        );
        var logger = new RecordingLogger();
        SshConnectionOptions jumpOptions = OptionsFor(Jump, jump.Route);
        jumpOptions.Algorithms = SshAlgorithms.Legacy;
        jumpOptions.Logger = logger;
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(jumpOptions));
        options.Logger = logger;

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        byte[] offered = await target.ReceivedAsync(SshMessage.KexInit, Token);
        Assert.Equal(expected[cookieEnd..], offered[cookieEnd..]);
        Assert.Empty(connection.Info.LegacyAlgorithms);
        Assert.False(connection.Info.UsesLegacy);
        Assert.Equal(
            [$"Warning: {Jump}: in use for an old server: diffie-hellman-group14-sha1, ssh-rsa, hmac-sha1"],
            logger.Lines.Where(static line => line.StartsWith("Warning: ", StringComparison.Ordinal))
        );
    }

    // Two connections through one route have nothing in common but the options, which are read at each connect.
    [Fact(Timeout = Limit)]
    public async Task Each_connection_makes_its_own_to_the_jump_host_with_what_the_options_hold_by_then()
    {
        await using var target = new SshServerPeer();
        await using var nextTarget = new SshServerPeer();
        await using SshServerPeer jump = JumpHost(session => LeadAsync(session, target));
        await using var nextJump = new SshServerPeer(
            new SshServerPeerOptions { UserName = "somebody else", Program = session => LeadAsync(session, nextTarget) }
        );
        SshConnectionOptions jumpOptions = OptionsFor(Jump, jump.Route);
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(jumpOptions));
        SshConnection first = await SshConnection.ConnectAsync(options, Token);

        jumpOptions.UserName = "somebody else";
        jumpOptions.Route = nextJump.Route;
        await using SshConnection second = await SshConnection.ConnectAsync(options, Token);

        await first.DisposeAsync();
        await jump.Completion.WaitAsync(Token);
        await AssertLivesAsync(second);
    }

    // The first jump host is asked about while the second is still to be connected to: too late to send the connect elsewhere.
    [Fact(Timeout = Limit)]
    public async Task What_the_options_of_a_jump_host_held_when_the_connect_began_counts()
    {
        await using var target = new SshServerPeer();
        await using var second = new SshServerPeer(
            new SshServerPeerOptions { UserName = "somebody else", Program = session => LeadAsync(session, target) }
        );
        RemoteEndpoint? led = null;
        await using SshServerPeer first = JumpHost(session =>
        {
            led = session.Target;
            return LeadAsync(session, second);
        });
        SshConnectionOptions firstOptions = OptionsFor(Jump, first.Route);
        SshConnectionOptions secondOptions = OptionsFor(SecondJump, new SshJumpRoute(firstOptions));
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(secondOptions));
        firstOptions.HostKeyVerifier = new StubVerifier(
            (_, _) =>
            {
                (secondOptions.Host, secondOptions.UserName) = ("elsewhere.test", "nobody");
                return ValueTask.FromResult(HostKeyDecision.Accept);
            }
        );
        secondOptions.UserName = "somebody else";

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        await AssertLivesAsync(connection);
        Assert.Equal(SecondJump, led);
        Assert.Equal("elsewhere.test", secondOptions.Host);
    }

    // Two jump hosts, and a SOCKS5 proxy in front of the first. Each host's options have a progress of their own.
    [Fact(Timeout = Limit)]
    public async Task Jump_hosts_nest_and_each_reports_to_the_progress_of_its_own_options()
    {
        await using var target = new SshServerPeer();
        await using SshServerPeer second = JumpHost(session =>
        {
            Assert.Equal(Target, session.Target);
            return LeadAsync(session, target);
        });
        await using SshServerPeer first = JumpHost(session =>
        {
            Assert.Equal(SecondJump, session.Target);
            return LeadAsync(session, second);
        });
        Task proxying = Task.CompletedTask;
        var toProxy = new RecordingRoute(
            (request, _) =>
            {
                request.Enter(RemotePhase.Connecting, request.Target);
                var wire = new MemoryDuplex();
                proxying = ProxyAsync(wire.Second, first);
                return Task.FromResult<Stream>(wire.First);
            }
        );
        SshConnectionOptions firstOptions = OptionsFor(Jump, new Socks5Route(Proxy) { Via = toProxy });
        SshConnectionOptions secondOptions = OptionsFor(SecondJump, new SshJumpRoute(firstOptions));
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(secondOptions));
        options.Limits = new RemoteLimits { MaxJumpHosts = 2 };
        var ofFirst = new RecordingProgress();
        var ofSecond = new RecordingProgress();
        var ofTarget = new RecordingProgress();
        firstOptions.Progress = ofFirst;
        secondOptions.Progress = ofSecond;
        options.Progress = ofTarget;

        await using (SshConnection connection = await SshConnection.ConnectAsync(options, Token))
        {
            await AssertLivesAsync(connection);
        }

        Assert.Equal(Proxy, toProxy.Request!.Target);
        RemoteProgress[] expected =
        [
            new(RemotePhase.Connecting, Proxy),
            new(RemotePhase.ProxyHandshake, Proxy),
            .. LoginAt(Jump),
        ];
        Assert.Equal(expected, ofFirst.Steps);
        expected = [new(RemotePhase.Connecting, SecondJump), .. LoginAt(SecondJump)];
        Assert.Equal(expected, ofSecond.Steps);
        expected = [new(RemotePhase.Connecting, Target), .. LoginAt(Target)];
        Assert.Equal(expected, ofTarget.Steps);
        await target.Completion.WaitAsync(Token);
        await second.Completion.WaitAsync(Token);
        await first.Completion.WaitAsync(Token);
        await proxying.WaitAsync(Token);

        static RemoteProgress[] LoginAt(RemoteEndpoint host) =>
            [
                new(RemotePhase.Identification, host),
                new(RemotePhase.KeyExchange, host),
                new(RemotePhase.HostKeyVerification, host),
                new(RemotePhase.Authentication, host),
            ];
    }

    // A person who takes half an hour over the jump host's key costs neither connect any of its ten seconds. What is left then is
    // for the tunnel, and the timeout names the host that was not reached.
    [Fact(Timeout = Limit)]
    public async Task The_clock_of_the_target_stands_while_the_jump_host_connects()
    {
        var clock = new ManualClock();
        var held = new HeldAnswers { HoldOpens = true };
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<HostKeyDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var jump = new SshServerPeer(new SshServerPeerOptions { Outgoing = held.Pass });
        SshConnectionOptions jumpOptions = TimedOptionsFor(Jump, jump.Route, clock);
        jumpOptions.HostKeyVerifier = new StubVerifier(
            async (_, token) =>
            {
                asked.SetResult();
                return await answer.Task.WaitAsync(token);
            }
        );
        SshConnectionOptions options = TimedOptionsFor(Target, new SshJumpRoute(jumpOptions), clock);

        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, Token);
        await asked.Task.WaitAsync(Token);
        clock.Advance(TimeSpan.FromMinutes(30));
        answer.SetResult(HostKeyDecision.Accept);

        Assert.Equal(OpenTunnel, (await jump.NextOpenAsync()).Type);
        clock.Advance(TimeSpan.FromSeconds(9.999));
        await jump.CatchUpAsync();
        Assert.False(connecting.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(0.001));

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
        Assert.Equal(RemotePhase.Connecting, late.Phase);
        Assert.Equal(Target, late.Endpoint);
        await jump.Completion.WaitAsync(Token);
    }

    [Fact(Timeout = Limit)]
    public async Task A_jump_host_that_says_nothing_runs_out_of_its_own_time()
    {
        var clock = new ManualClock();
        var wire = new MemoryDuplex();
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var silent = new RecordingRoute(
            (_, _) =>
            {
                opened.SetResult();
                return Task.FromResult<Stream>(wire.First);
            }
        );
        SshConnectionOptions jumpOptions = TimedOptionsFor(Jump, silent, clock);
        jumpOptions.ConnectTimeout = TimeSpan.FromSeconds(30);
        SshConnectionOptions options = TimedOptionsFor(Target, new SshJumpRoute(jumpOptions), clock);

        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, Token);
        await opened.Task.WaitAsync(Token);
        clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(connecting.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(1));

        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
        Assert.Equal(Jump, late.Endpoint);
    }

    // The reasons of RFC 4254 section 5.1. Whether another try can help is what the reason says of it.
    [Theory(Timeout = Limit)]
    [InlineData(1u, false, false)]
    [InlineData(2u, true, false)]
    [InlineData(3u, false, false)]
    [InlineData(4u, true, false)]
    [InlineData(1u, false, true)]
    [InlineData(2u, true, true)]
    [InlineData(3u, false, true)]
    [InlineData(4u, true, true)]
    public async Task A_jump_host_that_does_not_lead_to_the_target_says_why(uint reason, bool isTransient, bool isShared)
    {
        await using var jump = new SshServerPeer(
            new SshServerPeerOptions { Refuses = static type => type == OpenTunnel, RefusalReason = reason }
        );
        SshConnectionOptions jumpOptions = OptionsFor(Jump, jump.Route);
        await using SshConnection? shared = isShared ? await SshConnection.ConnectAsync(jumpOptions, Token) : null;
        SshJumpRoute route = shared is null ? new SshJumpRoute(jumpOptions) : new SshJumpRoute(shared);

        RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            SshConnection.ConnectAsync(OptionsFor(Target, route), Token)
        );

        Assert.Equal(RemotePhase.Connecting, error.Phase);
        Assert.Equal(Target, error.Endpoint);
        Assert.Equal(isTransient, error.IsTransient);
        Assert.Contains("db.internal:2222", error.Message, StringComparison.Ordinal);
        Assert.Contains("jump.test:22", error.Message, StringComparison.Ordinal);
        SshChannelException refusal = Assert.IsType<SshChannelException>(error.InnerException);
        Assert.Equal((SshChannelError)reason, refusal.Reason);
        if (shared is null)
        {
            await jump.Completion.WaitAsync(Token);
        }
        else
        {
            await AssertLivesAsync(shared);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task What_fails_at_the_jump_host_comes_out_as_it_is()
    {
        var unreachable = new RemoteConnectionException("nobody answers", isTransient: true, Jump);
        SshConnectionOptions jumpOptions = OptionsFor(
            Jump,
            new RecordingRoute((_, _) => Task.FromException<Stream>(unreachable))
        );
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(jumpOptions));
        Assert.Same(
            unreachable,
            await Assert.ThrowsAsync<RemoteConnectionException>(() => SshConnection.ConnectAsync(options, Token))
        );

        await using var refusing = new SshServerPeer();
        jumpOptions.Route = refusing.Route;
        jumpOptions.Authentication = [new SshPasswordAuthentication(SshFace.WrongPassword)];
        SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );
        Assert.Equal(Jump, refused.Endpoint);

        await using var stranger = new SshServerPeer();
        jumpOptions.Route = stranger.Route;
        jumpOptions.HostKeyVerifier = new StubVerifier(static (_, _) => ValueTask.FromResult(HostKeyDecision.Reject));
        SshHostKeyException unknown = await Assert.ThrowsAsync<SshHostKeyException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );
        Assert.Equal(Jump, unknown.Endpoint);
        await stranger.Completion.WaitAsync(Token);
    }

    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_shared_jump_host_that_has_ended_leads_nowhere(bool isDisposed)
    {
        await using var jump = new SshServerPeer();
        await using SshConnection shared = await SshConnection.ConnectAsync(OptionsFor(Jump, jump.Route), Token);
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(shared));
        RemoteConnectionException? cause = null;
        if (isDisposed)
        {
            await shared.DisposeAsync();
        }
        else
        {
            jump.Cut();
            cause = await Assert.ThrowsAsync<RemoteConnectionException>(() => shared.Closed.WaitAsync(Token));
            Assert.True(cause.IsTransient);
        }

        RemoteConnectionException error = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );

        // The route has no other jump host to try, so it is no use to try again.
        Assert.False(error.IsTransient);
        Assert.Equal(Target, error.Endpoint);
        Assert.Equal(RemotePhase.Connecting, error.Phase);
        if (cause is null)
        {
            Assert.IsType<ObjectDisposedException>(error.InnerException);
        }
        else
        {
            Assert.Same(cause, error.InnerException);
        }
    }

    // Nothing links the two connections but the tunnel, whose reads and writes throw what has ended the first.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_end_of_the_jump_host_is_the_end_of_what_runs_through_it(bool isShared)
    {
        await using var target = new SshServerPeer();
        await using SshServerPeer jump = JumpHost(session => LeadAsync(session, target));
        SshConnectionOptions jumpOptions = OptionsFor(Jump, jump.Route);
        await using SshConnection? shared = isShared ? await SshConnection.ConnectAsync(jumpOptions, Token) : null;
        SshJumpRoute route = shared is null ? new SshJumpRoute(jumpOptions) : new SshJumpRoute(shared);
        await using SshConnection connection = await SshConnection.ConnectAsync(OptionsFor(Target, route), Token);
        await using SshShell shell = await connection.OpenShellAsync(cancellationToken: Token);
        Task<int> reading = shell.ReadAsync(new byte[8], Token).AsTask();

        await jump.DisconnectAsync(11, "the jump host goes home");

        RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connection.Closed.WaitAsync(Token)
        );
        Assert.Equal(Jump, ended.Endpoint);
        Assert.Equal("the jump host goes home", ended.DisconnectMessage);
        Assert.Same(ended, await Assert.ThrowsAsync<RemoteConnectionException>(() => reading));
        if (shared is not null)
        {
            Assert.Same(ended, await Assert.ThrowsAsync<RemoteConnectionException>(() => shared.Closed.WaitAsync(Token)));
        }
    }

    // Whoever closes the way knows that it does not come back.
    [Fact(Timeout = Limit)]
    public async Task Disposing_of_a_shared_jump_host_ends_what_runs_through_it_for_good()
    {
        await using var target = new SshServerPeer();
        await using SshServerPeer jump = JumpHost(session => LeadAsync(session, target));
        await using SshConnection shared = await SshConnection.ConnectAsync(OptionsFor(Jump, jump.Route), Token);
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(shared));
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        await shared.DisposeAsync();

        RemoteConnectionException ended = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connection.Closed.WaitAsync(Token)
        );
        Assert.Equal(Jump, ended.Endpoint);
        Assert.False(ended.IsTransient);
        await shared.Closed.WaitAsync(Token);
    }

    [Fact(Timeout = Limit)]
    public async Task A_jump_host_that_was_connected_for_a_host_goes_when_that_is_lost()
    {
        await using var target = new SshServerPeer();
        await using SshServerPeer jump = JumpHost(session => LeadAsync(session, target));
        SshConnectionOptions options = OptionsFor(Target, new SshJumpRoute(OptionsFor(Jump, jump.Route)));
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        target.Cut();

        RemoteConnectionException lost = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            connection.Closed.WaitAsync(Token)
        );
        Assert.Equal(Target, lost.Endpoint);
        await jump.Completion.WaitAsync(Token);
    }

    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_cancelled_connect_leaves_no_jump_host_behind(bool isInTunnel)
    {
        var held = new HeldAnswers { HoldOpens = true };
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var jump = new SshServerPeer(new SshServerPeerOptions { Outgoing = held.Pass });
        SshConnectionOptions jumpOptions = OptionsFor(Jump, jump.Route);
        if (!isInTunnel)
        {
            jumpOptions.HostKeyVerifier = new StubVerifier(
                async (_, token) =>
                {
                    asked.SetResult();
                    await Task.Delay(Timeout.Infinite, token);
                    return HostKeyDecision.Accept;
                }
            );
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<SshConnection> connecting = SshConnection.ConnectAsync(
            OptionsFor(Target, new SshJumpRoute(jumpOptions)),
            stop.Token
        );
        if (isInTunnel)
        {
            await jump.NextOpenAsync();
        }
        else
        {
            await asked.Task.WaitAsync(Token);
        }

        await stop.CancelAsync();

        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting);
        Assert.Equal(stop.Token, cancelled.CancellationToken);
        await jump.Completion.WaitAsync(Token);
    }

    // Three jump hosts where two are allowed. The first of them would be connected to first, and it is the last that is checked.
    [Fact(Timeout = Limit)]
    public async Task A_way_through_too_many_jump_hosts_is_not_begun()
    {
        var untouched = new RecordingRoute();
        SshConnectionOptions options = OptionsFor(Target, untouched);
        options.Limits = new RemoteLimits { MaxJumpHosts = 2 };
        for (int i = 0; i < 3; i++)
        {
            options.Route = new SshJumpRoute(OptionsFor(Jump, options.Route));
        }

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => SshConnection.ConnectAsync(options, Token));

        Assert.StartsWith("Route ", error.Message, StringComparison.Ordinal);
        Assert.Contains("MaxJumpHosts", error.Message, StringComparison.Ordinal);
        Assert.Null(untouched.Request);
    }

    // Options can be changed after a route was made of them.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_way_that_leads_back_to_itself_is_not_begun(bool hasProxies)
    {
        SshJumpRoute toItself = RouteToItself(hasProxies);

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
            SshConnection.ConnectAsync(OptionsFor(Target, toItself), Token)
        );

        Assert.StartsWith("Route ", error.Message, StringComparison.Ordinal);
    }

    // The copy that a connect makes of the options comes to an end on such a way too, wherever it gets onto it.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Options_that_lead_back_to_themselves_are_copied_and_then_refused(bool hasProxies)
    {
        SshJumpRoute toItself = RouteToItself(hasProxies);
        Func<SshConnectionOptions, Task>[] connects =
        [
            static options => SshConnection.ConnectAsync(options, Token),
            static options => SshReconnectingConnection.ConnectAsync(options, cancellationToken: Token),
        ];
        foreach (Func<SshConnectionOptions, Task> connect in connects)
        {
            // From the host behind it, and from the one that is on the circle itself.
            foreach (SshConnectionOptions options in new[] { OptionsFor(Target, toItself), toItself.JumpHost! })
            {
                ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => connect(options));
                Assert.StartsWith("Route is a way through more than ", error.Message, StringComparison.Ordinal);
                Assert.Contains("in a circle", error.Message, StringComparison.Ordinal);
            }
        }
    }

    // Whatever the jump host's own connect would refuse is refused before the first byte, and says whose options are meant.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_options_of_every_jump_host_are_checked_first(bool isBehindAnother)
    {
        (string Name, Action<SshConnectionOptions> Break)[] cases =
        [
            ("HostKeyVerifier", static options => options.HostKeyVerifier = null!),
            ("Port", static options => options.Port = 0),
            ("UserName", static options => options.UserName = ""),
            ("ConnectTimeout", static options => options.ConnectTimeout = TimeSpan.Zero),
            ("Route", static options => options.Route = null!),
        ];
        foreach ((string name, Action<SshConnectionOptions> breakIt) in cases)
        {
            var untouched = new RecordingRoute();
            SshConnectionOptions broken = OptionsFor(SecondJump, untouched);
            breakIt(broken);
            ConnectionRoute route = new SshJumpRoute(broken);
            if (isBehindAnother)
            {
                route = new Socks5Route(Proxy) { Via = new SshJumpRoute(OptionsFor(Jump, route)) };
            }

            ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
                SshConnection.ConnectAsync(OptionsFor(Target, route), Token)
            );

            Assert.StartsWith(
                $"Route leads through the jump host second-jump.test, whose {name} ",
                error.Message,
                StringComparison.Ordinal
            );
            Assert.Null(untouched.Request);
        }
    }

    // The constructor takes no null, but the property can be set to one after the route was made.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_jump_host_behind_a_proxy_that_lost_its_verifier_is_refused_before_anything_is_sent(bool isHttp)
    {
        var untouched = new RecordingRoute();
        SshConnectionOptions jumpOptions = OptionsFor(Jump, untouched);
        var jump = new SshJumpRoute(jumpOptions);
        ConnectionRoute route = isHttp ? new HttpConnectRoute(Proxy) { Via = jump } : new Socks5Route(Proxy) { Via = jump };
        jumpOptions.HostKeyVerifier = null!;

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
            SshConnection.ConnectAsync(OptionsFor(Target, route), Token)
        );

        Assert.Contains("whose HostKeyVerifier ", error.Message, StringComparison.Ordinal);
        Assert.Null(untouched.Request);
    }

    // An application may use the tunnel for something else than SSH.
    [Fact(Timeout = Limit)]
    public async Task The_stream_of_the_route_is_the_tunnel_and_its_end_that_of_the_jump_host()
    {
        await using var jump = new SshServerPeer();
        var route = new SshJumpRoute(OptionsFor(Jump, jump.Route));
        var progress = new RecordingProgress();
        Stream stream = await route.OpenAsync(new ConnectionRequest(Target) { Progress = progress }, Token);
        Assert.Equal([new RemoteProgress(RemotePhase.Connecting, Target)], progress.Steps);
        Assert.True(stream.CanRead);
        Assert.True(stream.CanWrite);
        Assert.False(stream.CanSeek);
        byte[] echo = new byte[4];

        await stream.WriteAsync(new byte[] { 1, 2 }, Token);
#pragma warning disable CA1835 // The array overloads are what is tested.
        await stream.WriteAsync([9, 3, 4, 9], 1, 2, Token);
        await stream.FlushAsync(Token);
        await stream.ReadExactlyAsync(echo.AsMemory(0, 3), Token);
        Assert.Equal(1, await stream.ReadAsync(echo, 3, 1, Token));
#pragma warning restore CA1835
        byte[] expected = [1, 2, 3, 4];
        Assert.Equal(expected, echo);
        Assert.Throws<NotSupportedException>(() => stream.Length);
        Assert.Throws<NotSupportedException>(() => stream.Read(echo, 0, 1));
        Assert.Throws<NotSupportedException>(() => stream.Write(echo, 0, 1));

        await stream.DisposeAsync();
        await stream.DisposeAsync();

        // The connection to the jump host was made for this tunnel and does not outlive it.
        await jump.Completion.WaitAsync(Token);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => stream.ReadAsync(echo, Token).AsTask());
    }

    // Whoever has waited for its end may dispose of what the options of the jump host hold.
    [Fact(Timeout = Limit)]
    public async Task The_stream_has_not_ended_before_the_connection_to_the_jump_host_has()
    {
        await using var jump = new SshServerPeer();
        var held = new HeldRoute(jump.Route);
        var route = new SshJumpRoute(TimedOptionsFor(Jump, held, new ManualClock()));
        Stream stream = await route.OpenAsync(new ConnectionRequest(Target), Token);

        Task disposing = stream.DisposeAsync().AsTask();
        await held.Closing.WaitAsync(Token);
        Assert.False(disposing.IsCompleted);

        held.Release();
        await disposing.WaitAsync(Token);
    }

    // Whoever disposes of it without waiting has it closed all the same.
    [Fact(Timeout = Limit)]
    public async Task Disposing_the_stream_at_once_ends_the_jump_host_too()
    {
        await using var jump = new SshServerPeer();
        var route = new SshJumpRoute(OptionsFor(Jump, jump.Route));
        Stream stream = await route.OpenAsync(new ConnectionRequest(Target), Token);

        stream.Dispose();

        await jump.Completion.WaitAsync(Token);
    }

    [Fact(Timeout = Limit)]
    public async Task A_route_needs_a_jump_host_and_a_request()
    {
        Assert.Throws<ArgumentNullException>(() => new SshJumpRoute((SshConnection)null!));
        Assert.Throws<ArgumentNullException>(() => new SshJumpRoute((SshConnectionOptions)null!));
        var route = new SshJumpRoute(OptionsFor(Jump, ConnectionRoute.Direct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => route.OpenAsync(null!, Token));
    }

    // The sample of the README's section "Connecting through a jump host": the body between the two markers, line for line. The
    // jump host is a scripted server on a loopback port.
    [Fact(Timeout = Limit)]
    public async Task The_sample_of_the_readme_reaches_a_host_behind_another_one()
    {
        CancellationToken cancellationToken = Token;
        await using var target = new SshServerPeer(new SshServerPeerOptions { UserName = "deploy" });
        await using var jump = new SshServerPeer(
            new SshServerPeerOptions { UserName = "deploy", Program = session => LeadAsync(session, target) }
        );
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        Task serving = ServeOneAsync();
        const string JumpHostName = "127.0.0.1";
        int jumpHostPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        var verifier = new StubVerifier();
        SshPrivateKey key = PeerKeys.Ed25519User;

        // README:ssh-jump-host
        // Each host is checked and logged in to from here, so the jump host sees neither the key nor what is said to the database
        // host. The connection to it is made for this one and ends with it.
        var jumpHost = new SshConnectionOptions(JumpHostName, "deploy", verifier)
        {
            Port = jumpHostPort,
            Authentication = [new SshPublicKeyAuthentication(key)],
        };
        var options = new SshConnectionOptions("db.internal", "deploy", verifier)
        {
            Authentication = [new SshPublicKeyAuthentication(key)],
            Route = new SshJumpRoute(jumpHost),
        };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, cancellationToken);
        // README:end

        await AssertLivesAsync(connection);
        Assert.Equal("db.internal", connection.Endpoint.Host);
        Assert.Equal([JumpHostName, "db.internal"], verifier.Asked.Select(static asked => asked.Endpoint.Host));
        await connection.DisposeAsync();
        await serving.WaitAsync(Token);

        async Task ServeOneAsync()
        {
            using TcpClient accepted = await listener.AcceptTcpClientAsync(Token);
            await jump.ServeAsync(accepted.GetStream(), Token);
        }
    }

    // A route to a jump host that is reached by the same route, with two proxies on the way or none.
    private static SshJumpRoute RouteToItself(bool hasProxies)
    {
        SshConnectionOptions jumpOptions = OptionsFor(Jump, ConnectionRoute.Direct);
        var toItself = new SshJumpRoute(jumpOptions);
        jumpOptions.Route = hasProxies
            ? new HttpConnectRoute(Proxy) { Via = new Socks5Route(Proxy) { Via = toItself } }
            : toItself;
        return toItself;
    }

    private static SshConnectionOptions OptionsFor(RemoteEndpoint host, ConnectionRoute route) =>
        new(host.Host, "user", new StubVerifier())
        {
            Port = host.Port,
            Authentication = [new SshPasswordAuthentication(SshFace.Password)],
            Route = route,
        };

    // Ten seconds for the connect, and nothing else that looks at the clock in the first hour.
    private static SshConnectionOptions TimedOptionsFor(RemoteEndpoint host, ConnectionRoute route, ManualClock clock)
    {
        SshConnectionOptions options = OptionsFor(host, route);
        options.Time = clock;
        options.ConnectTimeout = TimeSpan.FromSeconds(10);
        options.KeepAliveInterval = TimeSpan.Zero;
        return options;
    }

    // A server that runs `lead` on its tunnels. A command there ends at once.
    private static SshServerPeer JumpHost(Func<PeerSession, Task> lead) =>
        new(
            new SshServerPeerOptions
            {
                HostKeys = [PeerKeys.OtherEd25519Host],
                Program = session => session.Target is null ? session.ExitAsync(0) : lead(session),
            }
        );

    internal static Task LeadAsync(PeerSession tunnel, SshServerPeer to) => to.ServeAsync(new PeerTunnel(tunnel), Token);

    // The server's side of RFC 1928 without a login, up to the first byte of the tunnel, and then the server behind the proxy. It
    // hangs up when it fails, so that the connect fails too.
    private static async Task ProxyAsync(MemoryDuplexStream client, SshServerPeer to)
    {
        await using (client)
        {
            await client.ReadExactlyAsync(new byte[3], Token);
            await client.WriteAsync(new byte[] { 5, 0 }, Token);
            byte[] head = new byte[5];
            await client.ReadExactlyAsync(head, Token);
            byte[] address = new byte[head[4] + 2];
            await client.ReadExactlyAsync(address, Token);
            Assert.Equal(Jump.Host, Encoding.ASCII.GetString(address, 0, head[4]));
            await client.WriteAsync(new byte[] { 5, 0, 0, 1, 0, 0, 0, 0, 0, 0 }, Token);
            await to.ServeAsync(client, Token);
        }
    }

    private static async Task AssertLivesAsync(SshConnection connection)
    {
        SshCommandResult result = await connection.RunCommandAsync("true", cancellationToken: Token);
        Assert.Equal(0, result.Exit.ExitCode);
    }
}
