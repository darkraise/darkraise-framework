using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Logging;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Ssh.Authentication;
using Darkraise.Remote.Ssh.Keys;
using Darkraise.Remote.Ssh.KnownHosts;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Connections;
using Darkraise.Tests.Remote.Ssh.KnownHosts;
using Darkraise.Tests.Remote.Ssh.Transport;

namespace Darkraise.Tests.Remote.Ssh;

// SshConnection.ConnectAsync from its options to a connection that is logged in, over a scripted server.
public sealed class SshConnectionTests
{
    private const int Limit = 60_000;

    private static readonly RemoteEndpoint Peer = new(SshFace.Host, 22);
    private static readonly RemoteEndpoint Proxy = new("proxy.test", 1080);

    // Each option that is a time, and whether zero is one of its values.
    private static readonly (string Name, bool AllowsZero, Action<SshConnectionOptions, TimeSpan> Set)[] Times =
    [
        ("ConnectTimeout", false, (options, value) => options.ConnectTimeout = value),
        ("AuthenticationTimeout", false, (options, value) => options.AuthenticationTimeout = value),
        ("RekeyTimeout", false, (options, value) => options.RekeyTimeout = value),
        ("RekeyAfter", false, (options, value) => options.RekeyAfter = value),
        ("KeepAliveInterval", true, (options, value) => options.KeepAliveInterval = value),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Options_begin_with_their_defaults()
    {
        var verifier = new StubVerifier();
        var options = new SshConnectionOptions("example.org", "user", verifier);

        Assert.Equal("example.org", options.Host);
        Assert.Equal("user", options.UserName);
        Assert.Equal(22, options.Port);
        Assert.Same(verifier, options.HostKeyVerifier);
        Assert.Empty(options.Authentication);
        Assert.Same(SshAlgorithms.Modern, options.Algorithms);
        Assert.Same(ConnectionRoute.Direct, options.Route);
        Assert.Same(RemoteLimits.Default, options.Limits);
        Assert.Equal(TimeSpan.FromSeconds(30), options.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(120), options.AuthenticationTimeout);
        Assert.Equal(TimeSpan.FromSeconds(60), options.RekeyTimeout);
        Assert.Equal(TimeSpan.FromHours(1), options.RekeyAfter);
        Assert.Equal(1_073_741_824, options.RekeyAfterBytes);
        Assert.Equal(TimeSpan.FromSeconds(30), options.KeepAliveInterval);
        Assert.Equal(3, options.KeepAliveMaxUnanswered);
        Assert.Null(options.Logger);
        Assert.Null(options.Progress);
        Assert.Null(options.Banner);
        Assert.Equal(16_777_216, new SshCommandOptions().MaxOutputLength);

        Assert.Equal(
            "host",
            Assert.Throws<ArgumentNullException>(() => new SshConnectionOptions(null!, "user", verifier)).ParamName
        );
        Assert.Equal(
            "userName",
            Assert.Throws<ArgumentNullException>(() => new SshConnectionOptions("host", null!, verifier)).ParamName
        );
    }

    // Without the argument it does not compile.
    [Fact]
    public void Options_cannot_be_made_without_a_verifier() =>
        Assert.Equal(
            "hostKeyVerifier",
            Assert.Throws<ArgumentNullException>(() => new SshConnectionOptions("host", "user", null!)).ParamName
        );

    // The message starts with the property and its value, and the route was never asked for anything.
    [Fact(Timeout = Limit)]
    public async Task A_bad_value_is_named_before_anything_is_opened()
    {
        TimeSpan tooLong = TimeSpan.FromMilliseconds(uint.MaxValue);
        List<(string Start, Action<SshConnectionOptions> Spoil)> rows =
        [
            ("Host is null;", options => options.Host = null!),
            ("Host is empty;", options => options.Host = ""),
            ("Host is a b;", options => options.Host = "a b"),
            ("Host is a\\r\\nb;", options => options.Host = "a\r\nb"),
            ("Host is [::1]:22;", options => options.Host = "[::1]:22"),
            ("Port is 0;", options => options.Port = 0),
            ("Port is -1;", options => options.Port = -1),
            ("Port is 65536;", options => options.Port = 65_536),
            ("UserName is null;", options => options.UserName = null!),
            ("UserName is empty;", options => options.UserName = ""),
            ("UserName is root\\u0000;", options => options.UserName = "root\0"),
            ("Authentication is null;", options => options.Authentication = null!),
            ("Authentication[1] is null;", options => options.Authentication = [options.Authentication[0], null!]),
            ("Algorithms is null;", options => options.Algorithms = null!),
            ("Route is null;", options => options.Route = null!),
            ("Limits is null;", options => options.Limits = null!),
            ("KeepAliveMaxUnanswered is 0;", options => options.KeepAliveMaxUnanswered = 0),
            ("RekeyAfterBytes is 1048575;", options => options.RekeyAfterBytes = 1_048_575),
            ("RekeyAfterBytes is 68719476737;", options => options.RekeyAfterBytes = 68_719_476_737),
            (
                "Limits.MaxChannelPacketLength is 32768;",
                options => options.Limits = new RemoteLimits { InitialChannelWindow = 32_767 }
            ),
            (
                "Limits.MaxChannelPacketLength is 33977;",
                options => options.Limits = new RemoteLimits { MaxPacketLength = 35_000, MaxChannelPacketLength = 33_977 }
            ),
            (
                "Limits.InitialChannelWindow is 2097152;",
                options => options.Limits = new RemoteLimits { MaxChannelWindow = 2_097_151 }
            ),
            (
                "Limits.MaxTotalWindow is 33554431;",
                options => options.Limits = new RemoteLimits { MaxTotalWindow = (1_024 * 32_768) - 1 }
            ),
        ];
        foreach ((string name, bool allowsZero, Action<SshConnectionOptions, TimeSpan> set) in Times)
        {
            rows.Add(($"{name} is -00:00:01;", options => set(options, TimeSpan.FromSeconds(-1))));
            rows.Add(($"{name} is 49.17:02:47.2950000;", options => set(options, tooLong)));
            if (!allowsZero)
            {
                rows.Add(($"{name} is 00:00:00;", options => set(options, TimeSpan.Zero)));
            }
        }

        var route = new RecordingRoute((_, _) => throw new InvalidOperationException("The route was opened."));
        var wrong = new List<string>();
        foreach ((string start, Action<SshConnectionOptions> spoil) in rows)
        {
            SshConnectionOptions options = SshFace.OptionsFor(route);
            spoil(options);
            Exception? error = await Record.ExceptionAsync(() => SshConnection.ConnectAsync(options, Token));
            if (
                error is not ArgumentException refused
                || refused.GetType() != typeof(ArgumentException)
                || !refused.Message.StartsWith(start, StringComparison.Ordinal)
            )
            {
                wrong.Add($"{start} gave {error}");
            }
        }

        Assert.Empty(wrong);
        Assert.Null(route.Request);
    }

    // The outermost value of every range passes the check, which shows in the route being asked.
    [Fact(Timeout = Limit)]
    public async Task A_value_at_its_bound_is_allowed()
    {
        List<Action<SshConnectionOptions>> rows =
        [
            options => options.Port = 1,
            options => options.Port = 65_535,
            options => options.Host = "[::1]",
            options => options.Authentication = [],
            options => options.KeepAliveMaxUnanswered = 1,
            options => options.KeepAliveInterval = TimeSpan.Zero,
            options => options.RekeyAfterBytes = 1_048_576,
            options => options.RekeyAfterBytes = 68_719_476_736,
            options =>
                options.Limits = new RemoteLimits
                {
                    MaxPacketLength = 35_000,
                    MaxChannelPacketLength = 33_976,
                    InitialChannelWindow = 33_976,
                    MaxChannelWindow = 33_976,
                    MaxChannels = 10,
                    MaxTotalWindow = 339_760,
                },
        ];
        foreach ((_, _, Action<SshConnectionOptions, TimeSpan> set) in Times)
        {
            rows.Add(options => set(options, TimeSpan.FromTicks(1)));
            rows.Add(options => set(options, TimeSpan.FromMilliseconds(uint.MaxValue - 1)));
            rows.Add(options => set(options, Timeout.InfiniteTimeSpan));
        }

        var reached = new InvalidOperationException("The route was opened.");
        var route = new RecordingRoute((_, _) => throw reached);
        for (int i = 0; i < rows.Count; i++)
        {
            SshConnectionOptions options = SshFace.OptionsFor(route);
            options.Time = new ManualClock();
            rows[i](options);
            Exception? error = await Record.ExceptionAsync(() => SshConnection.ConnectAsync(options, Token));
            Assert.True(ReferenceEquals(reached, error), $"Row {i} gave {error}");
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_connect_without_options_or_a_verifier_is_refused()
    {
        var route = new RecordingRoute((_, _) => throw new InvalidOperationException("The route was opened."));
        SshConnectionOptions options = SshFace.OptionsFor(route);
        options.HostKeyVerifier = null!;

        ArgumentException refused = await Assert.ThrowsAsync<ArgumentException>(() => SshConnection.ConnectAsync(options, Token));
        Assert.StartsWith("HostKeyVerifier ", refused.Message, StringComparison.Ordinal);
        Assert.Null(route.Request);

        ArgumentNullException missing = await Assert.ThrowsAsync<ArgumentNullException>(() =>
            SshConnection.ConnectAsync(null!, Token)
        );
        Assert.Equal("options", missing.ParamName);
    }

    [Fact(Timeout = Limit)]
    public async Task Changing_the_options_changes_nothing_about_a_connect_that_has_begun()
    {
        await using var peer = new SshServerPeer();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        var methods = new List<SshAuthenticationMethod> { new SshPasswordAuthentication(SshFace.Password) };
        options.Authentication = methods;
        options.Route = new RecordingRoute(
            (request, token) =>
            {
                options.Host = "other.test";
                options.Port = 1;
                options.UserName = "nobody";
                options.HostKeyVerifier = null!;
                options.Limits = null!;
                options.Algorithms = null!;
                methods.Clear();
                return peer.Route.OpenAsync(request, token);
            }
        );

        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal("password", connection.Info.AuthenticationMethod);
        Assert.Equal(Peer, connection.Endpoint);
        Assert.Same(RemoteLimits.Default, connection.Limits);
    }

    [Fact(Timeout = Limit)]
    public async Task A_connect_goes_through_its_phases_and_says_what_was_agreed()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Identification = "SSH-2.0-Peer_9.9 with a comment" });
        var progress = new RecordingProgress();
        var verifier = new StubVerifier();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Port = 2222;
        options.Progress = progress;
        options.HostKeyVerifier = verifier;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        var endpoint = new RemoteEndpoint(SshFace.Host, 2222);
        Assert.Equal(
            [
                new RemoteProgress(RemotePhase.Connecting, endpoint),
                new RemoteProgress(RemotePhase.Identification, endpoint),
                new RemoteProgress(RemotePhase.KeyExchange, endpoint),
                new RemoteProgress(RemotePhase.HostKeyVerification, endpoint),
                new RemoteProgress(RemotePhase.Authentication, endpoint),
            ],
            progress.Steps
        );
        HostKeyContext asked = Assert.Single(verifier.Asked);
        Assert.Equal(endpoint, asked.Endpoint);

        SshConnectionInfo info = connection.Info;
        Assert.Equal("SSH-2.0-Peer_9.9 with a comment", info.ServerIdentification);
        Assert.Equal(PeerKeys.Ed25519Host.PublicKey, info.HostKey);
        Assert.Equal(SshSignatureAlgorithm.Ed25519, info.HostKeyAlgorithm);
        Assert.Equal(SshKeyExchangeAlgorithm.MLKem768X25519Sha256, info.KeyExchange);
        Assert.Equal(SshAlgorithms.Modern.Ciphers[0], info.CipherToServer);
        Assert.Equal(SshAlgorithms.Modern.Ciphers[0], info.CipherToClient);
        Assert.Null(info.MacToServer);
        Assert.Null(info.MacToClient);
        Assert.True(info.UsesStrictKeyExchange);
        Assert.Equal("password", info.AuthenticationMethod);
        Assert.False(connection.Closed.IsCompleted);
    }

    // The first connect stores the key by the one form and the second one finds it by the other.
    [Theory(Timeout = Limit)]
    [InlineData("::1", "[::1]", 22)]
    [InlineData("[::1]", "::1", 2222)]
    public async Task An_address_that_is_known_is_known_in_brackets_and_without(string first, string second, int port)
    {
        using var folder = new KnownHostsFolder();
        var asked = new ConcurrentQueue<RemoteEndpoint>();
        var verifier = new KnownHostsVerifier(
            folder.Write(""),
            (prompt, _) =>
            {
                asked.Enqueue(prompt.Context.Endpoint);
                return ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember);
            }
        )
        {
            ReadOnlyFiles = [],
        };

        foreach (string host in new[] { first, second })
        {
            await using var peer = new SshServerPeer();
            SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
            options.Host = host;
            options.Port = port;
            options.HostKeyVerifier = verifier;
            await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

            Assert.Equal(new RemoteEndpoint("::1", port), connection.Endpoint);
            Assert.Equal($"[::1]:{port}", connection.Endpoint.ToString());
        }

        Assert.Equal([new RemoteEndpoint("::1", port)], asked);
    }

    // The verifier's prompt would say yes. With the server's own key in the file the same connect
    // goes through.
    [Fact(Timeout = Limit)]
    public async Task A_host_that_shows_another_key_is_refused_unasked_and_before_the_login()
    {
        using var folder = new KnownHostsFolder();
        int asked = 0;
        var verifier = new KnownHostsVerifier(
            folder.Write($"{SshFace.Host} {PeerKeys.OtherEd25519Host.PublicKey}\n"),
            (_, _) =>
            {
                Interlocked.Increment(ref asked);
                return ValueTask.FromResult(HostKeyAnswer.AcceptAndRemember);
            }
        )
        {
            ReadOnlyFiles = [],
        };

        await using (var peer = new SshServerPeer())
        {
            var progress = new RecordingProgress();
            SshHostKeyException refused = await Assert.ThrowsAsync<SshHostKeyException>(() =>
                SshConnection.ConnectAsync(OptionsOver(peer, progress), Token)
            );
            Assert.Equal(HostKeyStatus.Changed, refused.Status);
            Assert.Equal(PeerKeys.Ed25519Host.PublicKey, refused.Context.Key);
            Assert.Equal([PeerKeys.OtherEd25519Host.PublicKey], refused.KnownKeys.ToArray());
            Assert.False(refused.IsDuringConnection);
            Assert.Contains(
                $"{PeerKeys.OtherEd25519Host.PublicKey.Fingerprint} ({folder.FilePath}:1)",
                refused.Message,
                StringComparison.Ordinal
            );
            Assert.Equal(RemotePhase.HostKeyVerification, progress.Steps.Last().Phase);
        }

        folder.Write($"{SshFace.Host} {PeerKeys.Ed25519Host.PublicKey}\n");
        await using (var peer = new SshServerPeer())
        {
            var progress = new RecordingProgress();
            await using SshConnection connection = await SshConnection.ConnectAsync(OptionsOver(peer, progress), Token);
            Assert.Equal(RemotePhase.Authentication, progress.Steps.Last().Phase);
        }

        Assert.Equal(0, asked);

        SshConnectionOptions OptionsOver(SshServerPeer peer, RecordingProgress progress)
        {
            SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
            options.HostKeyVerifier = verifier;
            options.Progress = progress;
            return options;
        }
    }

    // The policy of the options reaches the negotiation, and under counter mode each direction has a MAC of its own.
    [Fact(Timeout = Limit)]
    public async Task The_algorithms_of_the_options_are_the_ones_agreed_on()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { HostKeys = [PeerKeys.Ed25519Host, PeerKeys.EcdsaP384Host], Markers = [] }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Algorithms = new SshAlgorithms
        {
            KeyExchanges = [SshKeyExchangeAlgorithm.EcdhNistP384],
            Ciphers = [SshCipherAlgorithm.Aes128Ctr],
            Macs = [SshMacAlgorithm.HmacSha256Etm],
            HostKeys = [SshSignatureAlgorithm.EcdsaNistP384],
        };
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshConnectionInfo info = connection.Info;
        Assert.Equal(PeerKeys.EcdsaP384Host.PublicKey, info.HostKey);
        Assert.Equal(SshSignatureAlgorithm.EcdsaNistP384, info.HostKeyAlgorithm);
        Assert.Equal(SshKeyExchangeAlgorithm.EcdhNistP384, info.KeyExchange);
        Assert.Equal(SshCipherAlgorithm.Aes128Ctr, info.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes128Ctr, info.CipherToClient);
        Assert.Equal(SshMacAlgorithm.HmacSha256Etm, info.MacToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha256Etm, info.MacToClient);
        Assert.False(info.UsesStrictKeyExchange);
    }

    [Fact]
    public void Each_direction_has_its_own_algorithms()
    {
        var info = new SshConnectionInfo(SshTransportLogTests.TwoWays, new SshAuthenticationResult("none", []));

        Assert.Equal(SshCipherAlgorithm.Aes128Ctr, info.CipherToServer);
        Assert.Equal(SshCipherAlgorithm.Aes256Ctr, info.CipherToClient);
        Assert.Equal(SshMacAlgorithm.HmacSha256Etm, info.MacToServer);
        Assert.Equal(SshMacAlgorithm.HmacSha512Etm, info.MacToClient);
    }

    // The default route, over a socket.
    [Fact(Timeout = Limit)]
    public async Task By_default_the_connect_goes_to_the_host_itself()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        await using var peer = new SshServerPeer();
        Task serving = ServeAsync();
        var progress = new RecordingProgress();
        var options = new SshConnectionOptions("127.0.0.1", "user", new StubVerifier())
        {
            Port = ((IPEndPoint)listener.LocalEndpoint).Port,
            Authentication = [new SshPasswordAuthentication(SshFace.Password)],
            Progress = progress,
        };
        await using (SshConnection connection = await SshConnection.ConnectAsync(options, Token))
        {
            SshCommandResult result = await connection.RunCommandAsync("true", cancellationToken: Token);
            Assert.Equal(0, result.Exit.ExitCode);
        }

        await serving;
        Assert.Equal(
            [
                RemotePhase.Connecting,
                RemotePhase.Identification,
                RemotePhase.KeyExchange,
                RemotePhase.HostKeyVerification,
                RemotePhase.Authentication,
            ],
            progress.Steps.Select(static step => step.Phase)
        );

        async Task ServeAsync()
        {
            using TcpClient accepted = await listener.AcceptTcpClientAsync(Token);
            await peer.ServeAsync(accepted.GetStream(), Token);
        }
    }

    [Fact(Timeout = Limit)]
    public async Task A_key_logs_in_and_the_method_says_so()
    {
        await using var peer = new SshServerPeer();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Authentication = [new SshPublicKeyAuthentication(PeerKeys.Ed25519User)];
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal("publickey", connection.Info.AuthenticationMethod);
    }

    // Why the password or the first key was of no use is what a user wants to know who got in with the second.
    [Fact(Timeout = Limit)]
    public async Task The_connection_says_what_was_tried_on_the_way_in()
    {
        await using var peer = new SshServerPeer();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Authentication =
        [
            new SshPasswordAuthentication(SshFace.WrongPassword),
            new SshPublicKeyAuthentication(PeerKeys.OtherEd25519Host, PeerKeys.Ed25519User),
        ];
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        SshAuthenticationAttempt[] expected =
        [
            new("password", null, SshAuthenticationOutcome.Refused),
            new("publickey", PeerKeys.OtherEd25519Host.PublicKey.Fingerprint, SshAuthenticationOutcome.Refused),
            new("publickey", PeerKeys.Ed25519User.PublicKey.Fingerprint, SshAuthenticationOutcome.Accepted),
        ];
        Assert.Equal(expected, connection.Info.AuthenticationAttempts);
    }

    // The application disposes of the key and the password as soon as it has the connection. Nothing after that needs them, a
    // change of the connection's keys included.
    [Fact(Timeout = Limit)]
    public async Task What_a_user_logged_in_with_may_be_disposed_right_after_the_connect()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions { Methods = ["publickey", "password"], RequiresAllMethods = true }
        );
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        SshConnection connection;
        using (SshPrivateKey key = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(PeerKeys.Ed25519UserFile)))
        using (RemoteSecret password = RemoteSecret.FromText("password"))
        {
            options.Authentication = [new SshPublicKeyAuthentication(key), new SshPasswordAuthentication(password)];
            connection = await SshConnection.ConnectAsync(options, Token);
        }

        await using (connection)
        {
            Assert.Equal("password", connection.Info.AuthenticationMethod);
            await peer.RekeyAsync().WaitAsync(Token);
            Assert.Equal(0, (await connection.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
        }
    }

    // A server that asks for nothing has not checked who the user is, and the application has to be able to see that.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_asks_for_nothing_shows_as_the_method_none()
    {
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Methods = ["none"] });
        await using SshConnection connection = await SshFace.ConnectAsync(peer);
        Assert.Equal("none", connection.Info.AuthenticationMethod);
        Assert.Empty(connection.Info.AuthenticationAttempts);
    }

    [Fact(Timeout = Limit)]
    public async Task Without_a_method_the_refusal_names_those_the_server_accepts()
    {
        await using var peer = new SshServerPeer();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Authentication = [];

        SshAuthenticationException refused = await Assert.ThrowsAsync<SshAuthenticationException>(() =>
            SshConnection.ConnectAsync(options, Token)
        );
        Assert.Equal(["publickey", "password", "keyboard-interactive"], refused.AcceptedMethods);
        Assert.Empty(refused.Attempts);
        Assert.Equal(Peer, refused.Endpoint);
    }

    [Fact(Timeout = Limit)]
    public async Task The_banner_reaches_the_application_as_it_came()
    {
        const string Text = "Authorized users only.\r\n\u001b[31mred\u001b[0m\r\n";
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Banner = Text });
        var banners = new List<string>();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Banner = banners.Add;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal(Text, Assert.Single(banners));
    }

    [Fact(Timeout = Limit)]
    public async Task The_route_is_given_what_the_connect_goes_by()
    {
        await using var peer = new SshServerPeer();
        var route = new RecordingRoute(peer.Route.OpenAsync);
        var clock = new ManualClock();
        var limits = new RemoteLimits { MaxProxyResponseLength = 1_000 };
        var log = new SessionLog();
        SshConnectionOptions options = SshFace.OptionsFor(route);
        options.Time = clock;
        options.Limits = limits;
        options.Logger = log;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);

        ConnectionRequest request = route.Request!;
        Assert.Equal(Peer, request.Target);
        Assert.Same(limits, request.Limits);
        Assert.Same(log, request.Logger);
        Assert.Same(clock, request.Time);
        Assert.NotNull(request.Deadline);
        Assert.NotNull(request.Progress);
        Assert.Same(limits, connection.Limits);
        Assert.Same(log, connection.Logger);
        Assert.Same(clock, connection.Time);
    }

    // The clock starts with the route and names what the route said it was doing and with whom, which only its progress can tell.
    [Fact(Timeout = Limit)]
    public async Task A_route_that_takes_too_long_is_a_timeout_in_the_phase_it_reported()
    {
        var clock = new ManualClock();
        var progress = new RecordingProgress();
        var reported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new RecordingRoute(
            async (request, token) =>
            {
                request.Progress!.Report(new RemoteProgress(RemotePhase.ProxyHandshake, Proxy));
                reported.SetResult();
                await Task.Delay(Timeout.Infinite, token);
                throw new InvalidOperationException("The wait has no other end.");
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(route);
        options.Time = clock;
        options.Progress = progress;
        options.ConnectTimeout = TimeSpan.FromSeconds(10);

        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, Token);
        await reported.Task.WaitAsync(Token);
        clock.Advance(TimeSpan.FromSeconds(9.999));
        Assert.False(connecting.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(0.001));
        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
        Assert.Equal(RemotePhase.ProxyHandshake, late.Phase);
        Assert.Equal(Proxy, late.Endpoint);
        Assert.Equal([new RemoteProgress(RemotePhase.ProxyHandshake, Proxy)], progress.Steps);
    }

    // An application's own route may look at no token. The connect ends in time all the same, and what the route comes to
    // afterwards is closed and told to nobody.
    [Fact(Timeout = Limit)]
    public async Task A_route_that_ignores_its_token_holds_nothing_up()
    {
        var clock = new ManualClock();
        var progress = new RecordingProgress();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var opening = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new RecordingRoute(
            (_, _) =>
            {
                asked.SetResult();
                return opening.Task;
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(route);
        options.Time = clock;
        options.Progress = progress;

        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, Token);
        await asked.Task.WaitAsync(Token);
        clock.Advance(options.ConnectTimeout);
        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
        Assert.Equal(RemotePhase.Connecting, late.Phase);

        route.Request!.Progress!.Report(new RemoteProgress(RemotePhase.Connecting, Peer));
        var stream = new WatchedStream(new MemoryStream());
        opening.SetResult(stream);
        await stream.Disposed.WaitAsync(Token);
        Assert.Empty(progress.Steps);
    }

    // One that looks at its token may fail in a way of its own when that is cancelled, as a socket does that is closed under a
    // read. The caller gets his cancellation, or the timeout, and not that.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_route_that_fails_because_the_connect_has_ended_is_not_the_cause(bool isCancelled)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var clock = new ManualClock();
        var begun = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var listening = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SshConnectionOptions options = SshFace.OptionsFor(
            new RecordingRoute(
                async (_, token) =>
                {
                    // The connect waits on this token by now, so the registration below, the later one, hears of the end first.
                    await begun.Task;
                    var reading = new TaskCompletionSource<Stream>();
                    token.Register(() => reading.SetException(new IOException("The socket is closed.")));
                    listening.SetResult();
                    return await reading.Task;
                }
            )
        );
        options.Time = clock;

        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, source.Token);
        begun.SetResult();
        await listening.Task.WaitAsync(Token);
        if (isCancelled)
        {
            await source.CancelAsync();
            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting);
            Assert.Equal(source.Token, cancelled.CancellationToken);
        }
        else
        {
            clock.Advance(options.ConnectTimeout);
            RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
            Assert.Equal(RemotePhase.Connecting, late.Phase);
        }
    }

    // What it fails with later is looked at all the same.
    [Fact(Timeout = Limit)]
    public Task What_a_route_throws_after_the_connect_has_ended_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            var clock = new ManualClock();
            var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var opening = new TaskCompletionSource<Stream>(TaskCreationOptions.RunContinuationsAsynchronously);
            SshConnectionOptions options = SshFace.OptionsFor(
                new RecordingRoute(
                    (_, _) =>
                    {
                        asked.SetResult();
                        return opening.Task;
                    }
                )
            );
            options.Time = clock;
            Task<SshConnection> connecting = SshConnection.ConnectAsync(options, Token);
            await asked.Task.WaitAsync(Token);
            clock.Advance(options.ConnectTimeout);
            await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);

            opening.SetException(late);
        });

    // Nor does one that blocks the thread on which it is asked: the application goes on, and the time and the caller's cancel end
    // the connect as ever.
    [Theory(Timeout = Limit)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_route_that_blocks_its_thread_holds_nothing_up(bool isCancelled)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var clock = new ManualClock();
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource();
        var stream = new WatchedStream(new MemoryStream());
        var route = new RecordingRoute(
            (_, _) =>
            {
                asked.SetResult();
                released.Task.Wait(Token);
                return Task.FromResult<Stream>(stream);
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(route);
        options.Time = clock;

        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, source.Token);
        await asked.Task.WaitAsync(Token);
        if (isCancelled)
        {
            await source.CancelAsync();
            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting);
            Assert.Equal(source.Token, cancelled.CancellationToken);
        }
        else
        {
            clock.Advance(options.ConnectTimeout);
            RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
            Assert.Equal(RemotePhase.Connecting, late.Phase);
        }

        Assert.False(stream.Disposed.IsCompleted);
        released.SetResult();
        await stream.Disposed.WaitAsync(Token);
    }

    // A server that has accepted the connection and says nothing. What the route took is gone from the connect's time, and the
    // proxy on the way has done its part.
    [Fact(Timeout = Limit)]
    public async Task The_same_clock_goes_on_after_the_route()
    {
        var clock = new ManualClock();
        var wire = new MemoryDuplex(time: clock);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        SshConnectionOptions options = SshFace.OptionsFor(
            new RecordingRoute(
                (request, _) =>
                {
                    request.Progress!.Report(new RemoteProgress(RemotePhase.ProxyHandshake, Proxy));
                    clock.Advance(TimeSpan.FromSeconds(29));
                    return Task.FromResult<Stream>(wire.First);
                }
            )
        );
        options.Time = clock;
        options.Progress = new StubProgress(step =>
        {
            if (step.Phase == RemotePhase.Identification)
            {
                waiting.TrySetResult();
            }
        });

        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, Token);
        await waiting.Task.WaitAsync(Token);
        clock.Advance(TimeSpan.FromSeconds(0.999));
        Assert.False(connecting.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(0.001));
        await clock.AdvanceUntilAsync(connecting, TimeSpan.FromSeconds(1));
        RemoteTimeoutException late = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connecting);
        Assert.Equal(RemotePhase.Identification, late.Phase);
        Assert.Equal(Peer, late.Endpoint);
    }

    // A person takes longer to type a password than a host may take to answer.
    [Fact(Timeout = Limit)]
    public async Task The_connects_clock_ends_before_the_login()
    {
        await using var peer = new SshServerPeer();
        var clock = new ManualClock();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Time = clock;
        options.Authentication =
        [
            new SshPasswordAuthentication(
                (_, _) =>
                {
                    clock.Advance(TimeSpan.FromMinutes(30));
                    return ValueTask.FromResult<RemoteSecret?>(RemoteSecret.FromText("password"));
                }
            ),
        ];
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Assert.Equal("password", connection.Info.AuthenticationMethod);
    }

    // Each way a connect can fail after the route has given a stream. The exception is the one the rule names, and by the time
    // the application sees it the stream is closed.
    [Theory(Timeout = Limit)]
    [InlineData("the key is not accepted")]
    [InlineData("the verifier throws")]
    [InlineData("the verifier cancels by itself")]
    [InlineData("the password is wrong")]
    [InlineData("the password prompt throws")]
    [InlineData("the banner throws")]
    [InlineData("the server is stopped during the login")]
    [InlineData("the server has had enough of the user")]
    [InlineData("the server does not answer the login")]
    [InlineData("nothing is in common")]
    public async Task A_connect_that_fails_leaves_nothing_open(string how)
    {
        var failure = new TestFailure();
        var cancelled = new OperationCanceledException("The application's own.");
        WatchedStream? stream = null;
        bool isSilent = how == "the server does not answer the login";
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Banner = "Hello.",
                Ciphers = how == "nothing is in common" ? ["aes192-ctr"] : null,
                Outgoing = payload => isSilent && payload.Span[0] == SshMessage.UserAuthFailure ? [] : [payload],
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(
            new RecordingRoute(async (request, token) => stream = new WatchedStream(await peer.Route.OpenAsync(request, token)))
        );
        Type expected = typeof(TestFailure);
        switch (how)
        {
            case "the key is not accepted":
                options.HostKeyVerifier = new StubVerifier((_, _) => ValueTask.FromResult(HostKeyDecision.Reject));
                expected = typeof(SshHostKeyException);
                break;
            case "the verifier throws":
                options.HostKeyVerifier = new StubVerifier((_, _) => throw failure);
                break;
            case "the verifier cancels by itself":
                options.HostKeyVerifier = new StubVerifier((_, _) => throw cancelled);
                expected = typeof(OperationCanceledException);
                break;
            case "the password is wrong":
                options.Authentication = [new SshPasswordAuthentication(SshFace.WrongPassword)];
                expected = typeof(SshAuthenticationException);
                break;
            case "the password prompt throws":
                options.Authentication = [new SshPasswordAuthentication((_, _) => throw failure)];
                break;
            case "the banner throws":
                options.Banner = _ => throw failure;
                break;
            case "the server is stopped during the login":
            case "the server has had enough of the user":
                bool isStopped = how == "the server is stopped during the login";
                options.Authentication =
                [
                    new SshPasswordAuthentication(
                        async (_, token) =>
                        {
                            await peer.DisconnectAsync(isStopped ? 11u : 2u, "Goodbye.");
                            await Task.Delay(Timeout.Infinite, token);
                            return null;
                        }
                    ),
                ];
                expected = isStopped ? typeof(RemoteConnectionException) : typeof(SshAuthenticationException);
                break;
            case "the server does not answer the login":
                options.AuthenticationTimeout = TimeSpan.FromSeconds(7);
                expected = typeof(RemoteTimeoutException);
                break;
            case "nothing is in common":
                expected = typeof(SshAlgorithmException);
                break;
        }

        var clock = new ManualClock();
        options.Time = isSilent ? clock : TimeProvider.System;
        Task<SshConnection> connecting = SshConnection.ConnectAsync(options, Token);
        if (isSilent)
        {
            await peer.ReceivedAsync(SshMessage.UserAuthRequest, Token);
            await clock.AdvanceUntilAsync(connecting, options.AuthenticationTimeout);
        }

        Exception? error = await Record.ExceptionAsync(() => connecting);
        Assert.Equal(expected, error?.GetType());
        Assert.True(stream is { Disposed.IsCompleted: true });
        switch (error)
        {
            case TestFailure:
                Assert.Same(failure, error);
                break;
            case OperationCanceledException:
                Assert.Same(cancelled, error);
                break;
            case RemoteTimeoutException late:
                Assert.StartsWith("Timed out after 7 s in phase Authentication", late.Message, StringComparison.Ordinal);
                Assert.Equal(RemotePhase.Authentication, late.Phase);
                Assert.Equal(Peer, late.Endpoint);
                break;
            case RemoteConnectionException lost:
                Assert.Equal(RemotePhase.Authentication, lost.Phase);
                Assert.Equal(Peer, lost.Endpoint);
                break;
            case RemoteException remote:
                Assert.Equal(Peer, remote.Endpoint);
                break;
        }
    }

    // The caller gives up while something is under way that does not look at its token. The connect ends all the same, with a
    // cancellation that carries the caller's own token.
    [Theory(Timeout = Limit)]
    [InlineData("before the connect")]
    [InlineData("while the route opens")]
    [InlineData("while the verifier is asked")]
    [InlineData("while the password is asked")]
    [InlineData("while the server is silent")]
    public async Task A_connect_can_be_cancelled_at_any_time(string moment)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        WatchedStream? stream = null;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Outgoing = payload =>
                {
                    if (moment != "while the server is silent" || payload.Span[0] != SshMessage.UserAuthFailure)
                    {
                        return [payload];
                    }

                    source.CancelAfter(TimeSpan.Zero);
                    return [];
                },
            }
        );
        var route = new RecordingRoute(
            async (request, token) =>
            {
                if (moment == "while the route opens")
                {
                    await CancelAndWaitAsync();
                }

                return stream = new WatchedStream(await peer.Route.OpenAsync(request, token));
            }
        );
        SshConnectionOptions options = SshFace.OptionsFor(route);
        if (moment == "while the verifier is asked")
        {
            options.HostKeyVerifier = new StubVerifier(
                async (_, _) =>
                {
                    await CancelAndWaitAsync();
                    return HostKeyDecision.Accept;
                }
            );
        }

        if (moment == "while the password is asked")
        {
            options.Authentication =
            [
                new SshPasswordAuthentication(
                    async (_, _) =>
                    {
                        await CancelAndWaitAsync();
                        return null;
                    }
                ),
            ];
        }

        if (moment == "before the connect")
        {
            await source.CancelAsync();
        }

        OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SshConnection.ConnectAsync(options, source.Token)
        );
        Assert.Equal(source.Token, cancelled.CancellationToken);
        Assert.Equal(moment != "before the connect", route.Request is not null);
        Assert.True(stream is null or { Disposed.IsCompleted: true });
        never.SetResult();

        async Task CancelAndWaitAsync()
        {
            source.CancelAfter(TimeSpan.Zero);
            await never.Task;
            throw new InvalidOperationException("Nobody waits for this any more.");
        }
    }

    // A callback inside the route may cancel for a reason of its own, which is not the caller's cancellation and no timeout.
    [Fact(Timeout = Limit)]
    public async Task What_the_route_throws_comes_out_unchanged()
    {
        Exception[] thrown =
        [
            new OperationCanceledException("The application's own."),
            new RemoteConnectionException("The proxy said no.", isTransient: false, Proxy),
            new RemoteTimeoutException("The proxy was slow.", Proxy),
            new TestFailure(),
        ];
        foreach (Exception expected in thrown)
        {
            var route = new RecordingRoute((_, _) => Task.FromException<Stream>(expected));
            Exception? error = await Record.ExceptionAsync(() => SshConnection.ConnectAsync(SshFace.OptionsFor(route), Token));
            Assert.Same(expected, error);
            Assert.Null((error as RemoteTimeoutException)?.Phase);
        }

        var empty = new RecordingRoute((_, _) => Task.FromResult<Stream>(null!));
        InvalidOperationException nothing = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SshConnection.ConnectAsync(SshFace.OptionsFor(empty), Token)
        );
        Assert.Equal("The route gave no stream.", nothing.Message);
    }

    // A route of the application's own can say that its proxy did not take the login, as those of the module do.
    [Fact(Timeout = Limit)]
    public async Task A_login_that_a_route_was_refused_comes_out_with_the_proxy()
    {
        var cause = new TestFailure();
        var refused = new RemoteAuthenticationException("The proxy did not take the login.", Proxy, cause);
        var route = new RecordingRoute((_, _) => Task.FromException<Stream>(refused));

        RemoteAuthenticationException error = await Assert.ThrowsAsync<RemoteAuthenticationException>(() =>
            SshConnection.ConnectAsync(SshFace.OptionsFor(route), Token)
        );

        Assert.Same(refused, error);
        Assert.Equal(Proxy, error.Endpoint);
        Assert.Same(cause, error.InnerException);
        Assert.False(error.IsTransient);
    }

    // What the options say of the open connection reaches it: how long a server may be silent, and how often it is asked.
    [Fact(Timeout = Limit)]
    public async Task A_server_that_falls_silent_is_asked_and_then_given_up()
    {
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Outgoing = static payload =>
                    payload.Span[0] is SshMessage.RequestSuccess or SshMessage.RequestFailure ? [] : [payload],
            }
        );
        var clock = new ManualClock();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Time = clock;
        options.KeepAliveInterval = TimeSpan.FromSeconds(7);
        options.KeepAliveMaxUnanswered = 1;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        Task<byte[]> asked = peer.ReceivedAsync(SshMessage.GlobalRequest, Token);

        // The connect may be over a moment before the time of the silence begins to run, but no answer comes before that.
        await connection.RunCommandAsync("true", cancellationToken: Token);
        clock.Advance(TimeSpan.FromSeconds(6.999));
        Assert.False(asked.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(0.001));
        await asked;
        await clock.AdvanceUntilAsync(connection.Closed, TimeSpan.FromSeconds(7));
        RemoteTimeoutException ended = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connection.Closed);
        Assert.Equal(RemotePhase.KeepAlive, ended.Phase);
        Assert.Equal(Peer, ended.Endpoint);
    }

    // And when its keys are replaced, how long that may take, and how many bytes they serve.
    [Fact(Timeout = Limit)]
    public async Task The_keys_are_replaced_as_the_options_say()
    {
        int offers = 0;
        await using var peer = new SshServerPeer(
            new SshServerPeerOptions
            {
                Outgoing = payload =>
                    payload.Span[0] == SshMessage.KexInit && Interlocked.Increment(ref offers) > 2 ? [] : [payload],
            }
        );
        var clock = new ManualClock();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Time = clock;
        options.KeepAliveInterval = TimeSpan.Zero;
        options.RekeyAfter = TimeSpan.FromMinutes(5);
        options.RekeyAfterBytes = 1024 * 1024;
        options.RekeyTimeout = TimeSpan.FromSeconds(9);
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        await using SshCommand command = await connection.StartCommandAsync("cat", cancellationToken: Token);
        await peer.ReceivedAsync(SshMessage.KexInit, Token);

        // The second exchange, for the bytes. The server makes it. The first half of them comes back before the other one leaves,
        // so that too few are left for the new keys to wear these out as well.
        byte[] half = new byte[512 * 1024];
        for (int i = 0; i < 2; i++)
        {
            Task reading = command.StandardOutput.ReadExactlyAsync(new byte[half.Length], Token).AsTask();
            await command.StandardInput.WriteAsync(half, Token);
            await reading;
        }

        await peer.ReceivedAsync(SshMessage.KexInit, Token);
        await peer.ReceivedAsync(SshMessage.NewKeys, Token);
        await peer.ReceivedAsync(SshMessage.NewKeys, Token);
        await peer.CatchUpAsync();

        // The third one, for the age of the keys. The server does not answer it.
        Task<byte[]> third = peer.ReceivedAsync(SshMessage.KexInit, Token);
        clock.Advance(TimeSpan.FromMinutes(4));
        Assert.False(third.IsCompleted);
        clock.Advance(TimeSpan.FromMinutes(1));
        await third;
        clock.Advance(TimeSpan.FromSeconds(8.999));
        Assert.False(connection.Closed.IsCompleted);
        clock.Advance(TimeSpan.FromSeconds(0.001));
        await clock.AdvanceUntilAsync(connection.Closed, TimeSpan.FromSeconds(1));
        RemoteTimeoutException ended = await Assert.ThrowsAsync<RemoteTimeoutException>(() => connection.Closed);
        Assert.Equal(RemotePhase.Rekeying, ended.Phase);
    }

    // For a server that knows neither: with both of them off the connection says nothing by itself, however old it gets.
    [Fact(Timeout = Limit)]
    public async Task Without_the_questions_and_new_keys_a_connection_keeps_quiet()
    {
        await using var peer = new SshServerPeer();
        var clock = new ManualClock();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Time = clock;
        options.KeepAliveInterval = Timeout.InfiniteTimeSpan;
        options.RekeyAfter = Timeout.InfiniteTimeSpan;
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        await peer.ReceivedAsync(SshMessage.KexInit, Token);
        Task<byte[]> asked = peer.ReceivedAsync(SshMessage.GlobalRequest, Token);
        Task<byte[]> offered = peer.ReceivedAsync(SshMessage.KexInit, Token);
        clock.Advance(TimeSpan.FromDays(40));
        await peer.CatchUpAsync();
        Assert.False(asked.IsCompleted);
        Assert.False(offered.IsCompleted);
        Assert.Equal(0, (await connection.RunCommandAsync("true", cancellationToken: Token)).Exit.ExitCode);
    }

    // A sink with a full disk and a progress bar with a bug end no connection.
    [Fact(Timeout = Limit)]
    public async Task A_logger_and_a_progress_that_throw_end_nothing()
    {
        await using var peer = new SshServerPeer();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Logger = new ThrowingLogger();
        options.Progress = new StubProgress(_ => throw new TestFailure());
        await using SshConnection connection = await SshConnection.ConnectAsync(options, Token);
        SshCommandResult result = await connection.RunCommandAsync("true", cancellationToken: Token);
        Assert.Equal(0, result.Exit.ExitCode);
    }

    // What an operator reads at Information is that the connection was made, who logged in and how it ended, and an ordinary
    // session warns of nothing.
    [Fact(Timeout = Limit)]
    public async Task An_ordinary_session_logs_three_lines_at_information()
    {
        await using var peer = new SshServerPeer();
        var log = new SessionLog();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Logger = log;
        await using (SshConnection connection = await SshConnection.ConnectAsync(options, Token))
        {
            await connection.RunCommandAsync("true", cancellationToken: Token);
        }

        Assert.Equal(3, log.Lines.Count(static line => line.Level == LogLevel.Information));
        Assert.DoesNotContain(log.Lines, static line => line.Level > LogLevel.Information);
        Assert.Contains(log.Lines, static line => line.Level == LogLevel.Debug);
        Assert.Contains(log.Lines, static line => line.Level == LogLevel.Trace);
    }

    // At no level does a line hold a secret or what a session carries, nor a command line or the value of a variable, in which
    // applications put secrets all the same.
    [Fact(Timeout = Limit)]
    public async Task No_line_of_the_log_holds_a_secret_or_the_content_of_a_session()
    {
        const string Mark = "k3yb0ard-c4t";
        await using var peer = new SshServerPeer(new SshServerPeerOptions { Password = $"password {Mark}" });
        var log = new SessionLog();
        SshConnectionOptions options = SshFace.OptionsFor(peer.Route);
        options.Logger = log;
        options.Authentication =
        [
            new SshPasswordAuthentication(SshFace.WrongPassword),
            new SshKeyboardInteractiveAuthentication(
                static (request, _) =>
                    ValueTask.FromResult<IReadOnlyList<RemoteSecret>?>([
                        .. request.Prompts.Select(static _ => RemoteSecret.FromText($"password {Mark}")),
                    ])
            ),
        ];
        await using (SshConnection connection = await SshConnection.ConnectAsync(options, Token))
        {
            var command = new SshCommandOptions
            {
                Environment = new Dictionary<string, string> { ["LC_MARK"] = $"value {Mark}" },
            };
            await using SshCommand running = await connection.StartCommandAsync($"command {Mark}", command, Token);
            await running.StandardInput.WriteAsync("input k3yb0ard-c4t\n"u8.ToArray(), Token);
            await running.StandardInput.DisposeAsync();
            Assert.Equal(19, await running.StandardOutput.ReadAtLeastAsync(new byte[19], 19, cancellationToken: Token));
            await running.Completion.WaitAsync(Token);
        }

        Assert.NotEmpty(log.Lines);
        Assert.DoesNotContain(log.Lines, static line => line.Message.Contains(Mark, StringComparison.Ordinal));
    }

    private sealed class TestFailure() : Exception("The application's own.");

    private sealed class ThrowingLogger : ISimpleLogger
    {
        public string CategoryName => "Throwing";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => throw new TestFailure();

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => throw new TestFailure();

        public void Log(LogEvent logEvent) => throw new TestFailure();
    }
}
