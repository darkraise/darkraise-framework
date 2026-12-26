using System.Collections.Concurrent;
using Darkraise.Remote;
using Darkraise.Remote.Connections;
using Darkraise.Remote.Ssh;
using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Ssh;

// A host that goes away and comes back. Each connect meets a scripted server of its own, with the options for its number, which
// counts from 1. As a route it leads there whatever the target is.
internal sealed class ReconnectHost(Func<int, SshServerPeerOptions>? options = null) : ConnectionRoute, IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly List<SshServerPeer> _servers = [];
    private readonly List<Task> _proxied = [];
    private readonly ConcurrentQueue<RemoteEndpoint> _targets = new();
    private int _connects;

    // Runs before the connect with this number reaches its server. What it throws is what the connect meets.
    public Func<int, CancellationToken, Task>? Arriving { get; init; }

    // Speaks to the client before the server does, and says whether the server's turn comes. If not, it hangs up.
    public Func<int, Stream, Task<bool>>? Proxy { get; init; }

    public int Connects => Volatile.Read(ref _connects);

    // What each connect was to lead to.
    public IEnumerable<RemoteEndpoint> Targets => _targets;

    // The server that the last connect has reached.
    public SshServerPeer Server
    {
        get
        {
            lock (_gate)
            {
                return _servers[^1];
            }
        }
    }

    // Options that lead here, on a clock of the test. Nothing on the open connection waits for the clock, so moving it is about
    // the waits between the connections alone.
    public SshConnectionOptions OptionsOn(ManualClock clock)
    {
        SshConnectionOptions made = SshFace.OptionsFor(this);
        made.Time = clock;
        made.KeepAliveInterval = TimeSpan.Zero;
        return made;
    }

    public override async Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        int number = Interlocked.Increment(ref _connects);
        _targets.Enqueue(request.Target);
        if (Arriving is not null)
        {
            await Arriving(number, cancellationToken);
        }

        var server = new SshServerPeer(options?.Invoke(number));
        lock (_gate)
        {
            _servers.Add(server);
            if (Proxy is not null)
            {
                _proxied.Add(ServeBehindAsync(Proxy, number, server));
            }
        }

        return Proxy is null ? await server.Route.OpenAsync(request, cancellationToken) : server.Wire.First;
    }

    // The network breaks. Returns when the connection waits for its next attempt.
    public Task<SshReconnectEventArgs> LoseAsync(ReconnectEvents events)
    {
        Server.Cut();
        return events.NextAsync(SshReconnectState.Waiting);
    }

    // It breaks and is there again at the next attempt. Returns the connection that this one has made.
    public async Task<SshConnection> ComeBackAsync(
        SshReconnectingConnection connection,
        ReconnectEvents events,
        ManualClock clock
    )
    {
        SshReconnectEventArgs waiting = await LoseAsync(events);
        clock.Advance(waiting.Delay);
        await events.NextAsync(SshReconnectState.Connecting);
        await events.NextAsync(SshReconnectState.Connected);
        return await connection.WaitForConnectionAsync(TestContext.Current.CancellationToken);
    }

    // Shows what went wrong in the script of a proxy too, or on the server behind it.
    public async ValueTask DisposeAsync()
    {
        SshServerPeer[] servers;
        Task[] proxied;
        lock (_gate)
        {
            servers = [.. _servers];
            proxied = [.. _proxied];
        }

        foreach (SshServerPeer server in servers)
        {
            await server.DisposeAsync();
        }

        await Task.WhenAll(proxied);
    }

    private static async Task ServeBehindAsync(Func<int, Stream, Task<bool>> proxy, int number, SshServerPeer server)
    {
        await Task.Yield();
        await using MemoryDuplexStream stream = server.Wire.Second;
        if (await proxy(number, stream))
        {
            await server.ServeAsync(stream, CancellationToken.None);
        }
    }
}
