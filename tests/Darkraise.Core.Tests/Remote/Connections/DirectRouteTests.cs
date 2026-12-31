using System.Net;
using System.Net.Sockets;
using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// DirectRouteDialerTests holds the race between several addresses.
public sealed class DirectRouteTests
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(30);

    // 192.0.2.0/24 is for documentation, so no host has this address.
    private static readonly IPAddress Nobody = IPAddress.Parse("192.0.2.1");

    [Fact(Timeout = 30_000)]
    public async Task A_literal_is_dialled_without_a_lookup_and_the_stream_owns_its_socket()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using TcpListener listener = Listen(IPAddress.Loopback);
        var progress = new RecordingProgress();
        var logger = new RecordingLogger();
        RemoteEndpoint target = EndpointOf(listener, "127.0.0.1");
        var route = new DirectRoute { LookUp = (_, _, _) => throw new InvalidOperationException("A literal is not looked up.") };

        Stream stream = await route.OpenAsync(new ConnectionRequest(target) { Progress = progress, Logger = logger }, token);

        Socket socket = Assert.IsType<NetworkStream>(stream).Socket;
        Assert.True(socket.NoDelay);
        using Socket server = await listener.AcceptSocketAsync(token);
        Assert.Equal(socket.LocalEndPoint, server.RemoteEndPoint);
        await stream.WriteAsync("ping"u8.ToArray(), token);
        byte[] received = new byte[4];
        Assert.Equal(4, await server.ReceiveAsync(received, token));
        Assert.Equal("ping"u8.ToArray(), received);
        await stream.DisposeAsync();
        Assert.True(socket.SafeHandle.IsClosed);
        Assert.Equal(0, await server.ReceiveAsync(received, token));

        Assert.Equal([new RemoteProgress(RemotePhase.Connecting, target)], progress.Steps);
        Assert.Equal([$"Connecting to {target} at 127.0.0.1.", $"Connected to {target} at 127.0.0.1."], logger.Lines);
    }

    [Theory(Timeout = 30_000)]
    [InlineData("::1")]
    [InlineData("[::1]")]
    public async Task An_IPv6_literal_is_dialled_bare_or_in_brackets(string host)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using TcpListener listener = ListenOnIPv6();

        await using Stream stream = await ConnectionRoute.Direct.OpenAsync(
            new ConnectionRequest(EndpointOf(listener, host)),
            token
        );

        using Socket server = await listener.AcceptSocketAsync(token);
        Assert.Equal(server.LocalEndPoint, Assert.IsType<NetworkStream>(stream).Socket.RemoteEndPoint);
    }

    // As a server that listens on both families writes the address of an IPv4 client into its log.
    [Fact(Timeout = 30_000)]
    public async Task An_IPv4_address_in_IPv6_form_is_dialled()
    {
        Assert.SkipUnless(Socket.OSSupportsIPv6, "This system has no IPv6.");
        CancellationToken token = TestContext.Current.CancellationToken;
        using TcpListener listener = Listen(IPAddress.Loopback);

        await using Stream stream = await ConnectionRoute.Direct.OpenAsync(
            new ConnectionRequest(EndpointOf(listener, "::ffff:127.0.0.1")),
            token
        );

        using Socket server = await listener.AcceptSocketAsync(token);
        Assert.True(server.Connected);
    }

    // The one lookup of the system that a test makes.
    [Fact(Timeout = 30_000)]
    public async Task A_name_is_looked_up_and_each_phase_is_reported_and_logged()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using TcpListener listener = Listen(IPAddress.Loopback);
        var progress = new RecordingProgress();
        var logger = new RecordingLogger();
        RemoteEndpoint target = EndpointOf(listener, "localhost");
        var route = new DirectRoute { AddressFamily = AddressFamily.InterNetwork };

        await using Stream stream = await route.OpenAsync(
            new ConnectionRequest(target) { Progress = progress, Logger = logger },
            token
        );

        Assert.Equal(
            [new RemoteProgress(RemotePhase.Resolving, target), new RemoteProgress(RemotePhase.Connecting, target)],
            progress.Steps
        );
        Assert.Equal(
            [
                "Resolving localhost.",
                "Resolved localhost to 127.0.0.1.",
                $"Connecting to {target} at 127.0.0.1.",
                $"Connected to {target} at 127.0.0.1.",
            ],
            logger.Lines
        );
    }

    // The first address has nobody behind it. Windows takes two seconds to say so, and the clock of the test none.
    [Fact(Timeout = 30_000)]
    public async Task A_host_with_an_address_that_does_not_answer_is_reached_at_the_other()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        using TcpListener listener = Listen(IPAddress.Loopback);
        var clock = new ManualClock();
        var route = new DirectRoute
        {
            LookUp = (_, _, _) => Task.FromResult<IPAddress[]>([IPAddress.IPv6Loopback, IPAddress.Loopback]),
        };

        Task<Stream> open = route.OpenAsync(new ConnectionRequest(EndpointOf(listener, "both.example")) { Time = clock }, token);
        while (!open.IsCompleted)
        {
            clock.Advance(TimeSpan.FromMilliseconds(50));
            await Task.Delay(1, token);
        }

        await using Stream stream = await open;
        using Socket server = await listener.AcceptSocketAsync(token);
        Assert.Equal(Assert.IsType<NetworkStream>(stream).Socket.LocalEndPoint, server.RemoteEndPoint);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_name_that_is_not_found_is_a_transient_failure_to_resolve()
    {
        var target = new RemoteEndpoint("nobody.example", 22);
        var notFound = new SocketException((int)SocketError.HostNotFound);
        var logger = new RecordingLogger();
        var route = new DirectRoute { LookUp = (_, _, _) => Task.FromException<IPAddress[]>(notFound) };

        var failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            route.OpenAsync(new ConnectionRequest(target) { Logger = logger }, TestContext.Current.CancellationToken)
        );

        Assert.Equal(RemotePhase.Resolving, failure.Phase);
        Assert.True(failure.IsTransient);
        Assert.Equal(target, failure.Endpoint);
        Assert.Same(notFound, failure.InnerException);
        Assert.Contains("nobody.example", failure.Message, StringComparison.Ordinal);
        Assert.Contains("HostNotFound", failure.Message, StringComparison.Ordinal);
        Assert.Equal(["Resolving nobody.example.", failure.Message], logger.Lines);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_name_without_an_address_is_a_failure_to_resolve()
    {
        var route = new DirectRoute { LookUp = (_, _, _) => Task.FromResult<IPAddress[]>([]) };

        var failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            route.OpenAsync(new ConnectionRequest(new RemoteEndpoint("empty.example", 22)), TestContext.Current.CancellationToken)
        );

        Assert.Equal(RemotePhase.Resolving, failure.Phase);
        Assert.True(failure.IsTransient);
    }

    // .NET refuses it before it asks the system, so nothing is looked up here either.
    [Fact(Timeout = 30_000)]
    public async Task A_name_that_no_host_can_have_is_a_failure_that_stays()
    {
        var failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            ConnectionRoute.Direct.OpenAsync(
                new ConnectionRequest(new RemoteEndpoint(new string('a', 255), 22)),
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(RemotePhase.Resolving, failure.Phase);
        Assert.False(failure.IsTransient);
        Assert.IsAssignableFrom<ArgumentException>(failure.InnerException);
    }

    // As the system's lookup on Linux and macOS, which no longer looks at its token once it runs.
    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_lookup_that_ignores_its_token_does_not_hold_the_connect_up(bool expires)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var never = new TaskCompletionSource<IPAddress[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var route = new DirectRoute { LookUp = (_, _, _) => never.Task };
        var target = new RemoteEndpoint("slow.example", 22);
        var clock = new ManualClock();
        using var caller = new CancellationTokenSource();
        using var deadline = new RemoteDeadline(ConnectTimeout, RemotePhase.Connecting, target, clock, caller.Token);

        Task<Stream> open = route.OpenAsync(new ConnectionRequest(target) { Deadline = deadline }, deadline.Token);
        Assert.False(open.IsCompleted);
        if (expires)
        {
            clock.Advance(ConnectTimeout);
            var timeout = await Assert.ThrowsAsync<RemoteTimeoutException>(() => open.WaitAsync(token));
            Assert.Equal(RemotePhase.Resolving, timeout.Phase);
        }
        else
        {
            await caller.CancelAsync();
            var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open.WaitAsync(token));
            Assert.Equal(caller.Token, cancelled.CancellationToken);
        }
    }

    [Fact(Timeout = 30_000)]
    public Task A_lookup_that_fails_after_the_connect_has_ended_is_observed() =>
        LateFailure.IsObservedAsync(async late =>
        {
            using var caller = new CancellationTokenSource();
            var lookup = new TaskCompletionSource<IPAddress[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            var route = new DirectRoute { LookUp = (_, _, _) => lookup.Task };

            Task<Stream> open = route.OpenAsync(new ConnectionRequest(new RemoteEndpoint("slow.example", 22)), caller.Token);
            await caller.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => open);
            lookup.SetException(late);
        });

    [Fact(Timeout = 30_000)]
    public async Task A_token_that_is_cancelled_already_starts_nothing()
    {
        using TcpListener listener = Listen(IPAddress.Loopback);
        var progress = new RecordingProgress();
        var cancelled = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ConnectionRoute.Direct.OpenAsync(
                new ConnectionRequest(EndpointOf(listener, "127.0.0.1")) { Progress = progress },
                cancelled
            )
        );

        Assert.Empty(progress.Steps);
        Assert.False(listener.Pending());
    }

    // An address that this machine does not have cannot be bound, on any system, so nothing leaves the machine.
    [Fact(Timeout = 30_000)]
    public async Task The_local_address_is_bound_and_a_failure_names_the_address_that_was_tried()
    {
        using TcpListener listener = Listen(IPAddress.Loopback);
        RemoteEndpoint target = EndpointOf(listener, "127.0.0.1");
        var logger = new RecordingLogger();

        var failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            new DirectRoute { LocalAddress = Nobody }.OpenAsync(
                new ConnectionRequest(target) { Logger = logger },
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(RemotePhase.Connecting, failure.Phase);
        Assert.True(failure.IsTransient);
        Assert.Equal(target, failure.Endpoint);
        Assert.IsType<SocketException>(failure.InnerException);
        Assert.Contains("127.0.0.1 AddressNotAvailable", failure.Message, StringComparison.Ordinal);
        Assert.Equal([$"Connecting to {target} at 127.0.0.1.", failure.Message], logger.Lines);

        await using Stream stream = await new DirectRoute { LocalAddress = IPAddress.Loopback }.OpenAsync(
            new ConnectionRequest(target),
            TestContext.Current.CancellationToken
        );
        Assert.True(stream.CanWrite);
    }

    // What is looked up is the family that is wanted, which is that of the local address when there is one.
    [Theory(Timeout = 30_000)]
    [InlineData(AddressFamily.Unspecified, null, AddressFamily.Unspecified)]
    [InlineData(AddressFamily.InterNetwork, null, AddressFamily.InterNetwork)]
    [InlineData(AddressFamily.InterNetworkV6, null, AddressFamily.InterNetworkV6)]
    [InlineData(AddressFamily.Unspecified, "127.0.0.1", AddressFamily.InterNetwork)]
    [InlineData(AddressFamily.Unspecified, "::1", AddressFamily.InterNetworkV6)]
    [InlineData(AddressFamily.InterNetwork, "127.0.0.1", AddressFamily.InterNetwork)]
    public async Task Only_addresses_of_the_wanted_family_are_dialled(AddressFamily family, string? local, AddressFamily wanted)
    {
        AddressFamily? asked = null;
        var route = new DirectRoute
        {
            AddressFamily = family,
            LocalAddress = local is null ? null : IPAddress.Parse(local),
            LookUp = (_, lookedUp, _) =>
            {
                asked = lookedUp;
                return Task.FromResult<IPAddress[]>([]);
            },
        };

        await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            route.OpenAsync(new ConnectionRequest(new RemoteEndpoint("empty.example", 22)), TestContext.Current.CancellationToken)
        );
        Assert.Equal(wanted, asked);

        if (wanted == AddressFamily.Unspecified)
        {
            return;
        }

        string other = wanted == AddressFamily.InterNetwork ? "2001:db8::1" : "192.0.2.1";
        var failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            route.OpenAsync(new ConnectionRequest(new RemoteEndpoint(other, 22)), TestContext.Current.CancellationToken)
        );
        Assert.Equal(RemotePhase.Connecting, failure.Phase);
        Assert.False(failure.IsTransient);
        Assert.Null(failure.InnerException);
    }

    [Fact]
    public async Task What_makes_no_sense_is_refused_when_it_is_set()
    {
        var family = Assert.Throws<ArgumentOutOfRangeException>(() => new DirectRoute { AddressFamily = AddressFamily.Unix });
        Assert.Equal(nameof(DirectRoute.AddressFamily), family.ParamName);
        var local = Assert.Throws<ArgumentException>(() =>
            new DirectRoute { AddressFamily = AddressFamily.InterNetworkV6, LocalAddress = IPAddress.Loopback }
        );
        Assert.Equal(nameof(DirectRoute.LocalAddress), local.ParamName);
        Assert.Throws<ArgumentException>(() =>
            new DirectRoute { LocalAddress = IPAddress.IPv6Loopback, AddressFamily = AddressFamily.InterNetwork }
        );
        await Assert.ThrowsAsync<ArgumentNullException>(() => ConnectionRoute.Direct.OpenAsync(null!));
    }

    private static TcpListener Listen(IPAddress address)
    {
        var listener = new TcpListener(address, 0);
        listener.Start();
        return listener;
    }

    // A container may have IPv6 and no loopback address in it.
    private static TcpListener ListenOnIPv6()
    {
        try
        {
            return Listen(IPAddress.IPv6Loopback);
        }
        catch (SocketException e)
        {
            Assert.Skip($"This system has no IPv6 loopback address: {e.SocketErrorCode}.");
            throw;
        }
    }

    private static RemoteEndpoint EndpointOf(TcpListener listener, string host) =>
        new(host, ((IPEndPoint)listener.LocalEndpoint).Port);
}
