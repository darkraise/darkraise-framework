using System.Net;
using System.Net.Sockets;
using Darkraise.Remote;
using Darkraise.Remote.Connections;

namespace Darkraise.Tests.Remote.Connections;

// The race of RFC 8305 on a clock the test moves. No packet is sent: an attempt ends when the test says so.
public sealed class DirectRouteDialerTests
{
    private static readonly RemoteEndpoint Target = new("host.example", 22);
    private static readonly IPAddress First = IPAddress.Parse("2001:db8::1");
    private static readonly IPAddress Second = IPAddress.Parse("192.0.2.1");
    private static readonly IPAddress Third = IPAddress.Parse("2001:db8::2");

    private readonly ManualClock _clock = new();

    [Theory]
    [InlineData("", "")]
    [InlineData("4a", "4a")]
    [InlineData("4a 4b 4c", "4a 4b 4c")]
    [InlineData("6a 6b 6c 4a 4b", "6a 4a 6b 4b 6c")]
    [InlineData("4a 6a 6b 6c", "4a 6a 6b 6c")]
    [InlineData("4a 4b 6a 4c", "4a 6a 4b 4c")]
    [InlineData("6a 4a 6b 4b", "6a 4a 6b 4b")]
    public void The_families_take_turns_and_each_keeps_its_order(string found, string dialled)
    {
        List<IPAddress> order = DirectRouteDialer.Alternate([.. Addresses(found)]);

        Assert.Equal(Addresses(dialled), order);

        static IEnumerable<IPAddress> Addresses(string names) =>
            names
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(name => IPAddress.Parse((name[0] == '4' ? "192.0.2." : "2001:db8::") + (name[1] - 'a' + 1)));
    }

    [Fact(Timeout = 30_000)]
    public async Task Another_attempt_starts_every_250_milliseconds()
    {
        var attempts = new Attempts();
        Task<(Socket Socket, IPAddress Address)> dial = DialAsync(attempts);

        Assert.Equal([First], attempts.Started);
        _clock.Advance(TimeSpan.FromMilliseconds(249));
        await SettleAsync();
        Assert.Equal([First], attempts.Started);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await attempts.StartedAsync(2);
        await PausedAsync();
        _clock.Advance(TimeSpan.FromMilliseconds(249));
        await SettleAsync();
        Assert.Equal([First, Second], attempts.Started);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await attempts.StartedAsync(3);
        Assert.Equal([First, Second, Third], attempts.Started);
        Assert.False(dial.IsCompleted);

        using Socket socket = attempts.Connect(Third);
        (Socket winner, IPAddress address) = await dial.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Same(socket, winner);
        Assert.Equal(Third, address);
        Assert.False(socket.SafeHandle.IsClosed);
        Assert.Equal(0, _clock.Armed);
    }

    [Fact(Timeout = 30_000)]
    public async Task The_next_attempt_starts_at_once_when_the_one_before_it_has_failed()
    {
        var attempts = new Attempts();
        Task<(Socket Socket, IPAddress Address)> dial = DialAsync(attempts);

        attempts.Fail(First, SocketError.ConnectionRefused);
        await attempts.StartedAsync(2);
        attempts.Fail(Second, SocketError.NetworkUnreachable);
        await attempts.StartedAsync(3);
        Assert.Equal(TimeSpan.Zero, _clock.Elapsed);

        using Socket socket = attempts.Connect(Third);
        (Socket winner, _) = await dial.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Same(socket, winner);
    }

    [Fact(Timeout = 30_000)]
    public async Task The_failure_of_an_earlier_attempt_does_not_hurry_the_next()
    {
        var attempts = new Attempts();
        Task<(Socket Socket, IPAddress Address)> dial = DialAsync(attempts);
        _clock.Advance(TimeSpan.FromMilliseconds(250));
        await attempts.StartedAsync(2);
        await PausedAsync();

        attempts.Fail(First, SocketError.TimedOut);
        await SettleAsync();
        _clock.Advance(TimeSpan.FromMilliseconds(249));
        await SettleAsync();
        Assert.Equal([First, Second], attempts.Started);
        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await attempts.StartedAsync(3);

        using Socket socket = attempts.Connect(Second);
        (Socket winner, IPAddress address) = await dial.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Same(socket, winner);
        Assert.Equal(Second, address);
    }

    [Fact(Timeout = 30_000)]
    public async Task The_others_are_cancelled_and_one_that_connects_late_is_closed()
    {
        var attempts = new Attempts();
        Task<(Socket Socket, IPAddress Address)> dial = DialAsync(attempts);
        _clock.Advance(TimeSpan.FromMilliseconds(250));
        await attempts.StartedAsync(2);

        using Socket socket = attempts.Connect(Second);
        (Socket winner, _) = await dial.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Same(socket, winner);
        Assert.True(attempts.TokenOf(First).IsCancellationRequested);
        Assert.Equal([First, Second], attempts.Started);

        // The cancellation came too late for this one.
        using Socket late = attempts.Connect(First);
        await ClosedAsync(late);
        Assert.False(socket.SafeHandle.IsClosed);
    }

    [Fact(Timeout = 30_000)]
    public async Task When_every_attempt_fails_the_failure_names_every_address()
    {
        var attempts = new Attempts();
        Task<(Socket Socket, IPAddress Address)> dial = DialAsync(attempts);
        _clock.Advance(TimeSpan.FromMilliseconds(250));
        await attempts.StartedAsync(2);
        await PausedAsync();
        _clock.Advance(TimeSpan.FromMilliseconds(250));
        await attempts.StartedAsync(3);
        attempts.Fail(First, SocketError.NetworkUnreachable);
        attempts.Fail(Third, SocketError.TimedOut);
        await SettleAsync();
        Assert.False(dial.IsCompleted);
        attempts.Fail(Second, SocketError.ConnectionRefused);

        var failure = await Assert.ThrowsAsync<RemoteConnectionException>(() =>
            dial.WaitAsync(TestContext.Current.CancellationToken)
        );

        Assert.Equal(RemotePhase.Connecting, failure.Phase);
        Assert.True(failure.IsTransient);
        Assert.Equal(Target, failure.Endpoint);
        Assert.IsType<SocketException>(failure.InnerException);
        Assert.Contains("host.example:22", failure.Message, StringComparison.Ordinal);
        Assert.Contains("2001:db8::1 NetworkUnreachable", failure.Message, StringComparison.Ordinal);
        Assert.Contains("192.0.2.1 ConnectionRefused", failure.Message, StringComparison.Ordinal);
        Assert.Contains("2001:db8::2 TimedOut", failure.Message, StringComparison.Ordinal);
    }

    [Fact(Timeout = 30_000)]
    public async Task A_cancelled_race_ends_at_once_and_leaves_no_socket_open()
    {
        using var caller = new CancellationTokenSource();
        var attempts = new Attempts();
        Task<(Socket Socket, IPAddress Address)> dial = DialAsync(attempts, caller.Token);
        _clock.Advance(TimeSpan.FromMilliseconds(250));
        await attempts.StartedAsync(2);

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dial.WaitAsync(TestContext.Current.CancellationToken));
        Assert.True(attempts.TokenOf(First).IsCancellationRequested);
        Assert.True(attempts.TokenOf(Second).IsCancellationRequested);
        Assert.Equal([First, Second], attempts.Started);
        using Socket late = attempts.Connect(Second);
        await ClosedAsync(late);
    }

    private Task<(Socket Socket, IPAddress Address)> DialAsync(
        Attempts attempts,
        CancellationToken cancellationToken = default
    ) => DirectRouteDialer.DialAsync(Target, [First, Second, Third], attempts.ConnectAsync, _clock, cancellationToken);

    // The pause before the next attempt is armed a moment after the attempt has started, and may be so on another thread.
    private async Task PausedAsync()
    {
        while (_clock.Armed == 0)
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    // Lets the thread pool run what the test has just set off, for a check that nothing came of it.
    private static async Task SettleAsync()
    {
        for (int i = 0; i < 100; i++)
        {
            await Task.Yield();
        }
    }

    private static async Task ClosedAsync(Socket socket)
    {
        while (!socket.SafeHandle.IsClosed)
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    // Attempts that are under way until the test ends them, whatever becomes of their token.
    private sealed class Attempts
    {
        private readonly Lock _gate = new();
        private readonly List<(IPAddress Address, CancellationToken Token, TaskCompletionSource<Socket> End)> _started = [];

        public IEnumerable<IPAddress> Started
        {
            get
            {
                lock (_gate)
                {
                    return _started.ConvertAll(attempt => attempt.Address);
                }
            }
        }

        public Task<Socket> ConnectAsync(IPAddress address, CancellationToken cancellationToken)
        {
            var end = new TaskCompletionSource<Socket>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _started.Add((address, cancellationToken, end));
            }

            return end.Task;
        }

        public async Task StartedAsync(int count)
        {
            while (Started.Count() < count)
            {
                await Task.Delay(1, TestContext.Current.CancellationToken);
            }
        }

        public CancellationToken TokenOf(IPAddress address) => Find(address).Token;

        public Socket Connect(IPAddress address)
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            Find(address).End.SetResult(socket);
            return socket;
        }

        public void Fail(IPAddress address, SocketError error) => Find(address).End.SetException(new SocketException((int)error));

        private (IPAddress Address, CancellationToken Token, TaskCompletionSource<Socket> End) Find(IPAddress address)
        {
            lock (_gate)
            {
                return _started.Single(attempt => attempt.Address.Equals(address));
            }
        }
    }
}
