using System.Net.Sockets;
using Darkraise.Remote;
using Darkraise.Remote.Ssh.Forwarding;
using Darkraise.Tests.Remote.Ssh.Forwarding;

namespace Darkraise.Tests.Remote.Behaviour;

// Stands between the client and a server, on a port of its own, and cuts the connections through it when the test says so.
internal sealed class LoopbackRelay : IAsyncDisposable
{
    private readonly RemoteEndpoint _server;
    private readonly Socket _listener = ForwardFace.Listen();
    private readonly Lock _gate = new();
    private readonly List<Socket> _sockets = [];
    private readonly Task _serving;
    private bool _isOver;

    public LoopbackRelay(RemoteEndpoint server)
    {
        _server = server;
        Endpoint = new RemoteEndpoint("127.0.0.1", ForwardFace.PortOf(_listener));
        _serving = ServeAsync();
    }

    // Where the client finds the server.
    public RemoteEndpoint Endpoint { get; }

    // Resets both ends of every connection, as something on the way does that has forgotten them. The next one passes.
    public void Cut() => Cut(isLast: false);

    public async ValueTask DisposeAsync()
    {
        _listener.Dispose();
        Cut(isLast: true);
        await _serving;
    }

    private void Cut(bool isLast)
    {
        Socket[] sockets;
        lock (_gate)
        {
            _isOver |= isLast;
            sockets = [.. _sockets];
            _sockets.Clear();
        }

        foreach (Socket socket in sockets)
        {
            ForwardSockets.Reset(socket);
        }
    }

    private async Task ServeAsync()
    {
        List<Task> connections = [];
        try
        {
            while (true)
            {
                connections.Add(PassAsync(await _listener.AcceptAsync()));
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // The test is over.
        }

        await Task.WhenAll(connections);
    }

    private async Task PassAsync(Socket client)
    {
        var server = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        bool isOver;
        lock (_gate)
        {
            isOver = _isOver;
            if (!isOver)
            {
                _sockets.AddRange([client, server]);
            }
        }

        try
        {
            if (!isOver)
            {
                client.NoDelay = true;
                await server.ConnectAsync(_server.Host, _server.Port);
                await Task.WhenAll(CopyAsync(client, server), CopyAsync(server, client));
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            // It was cut, or nobody listens there.
        }

        client.Dispose();
        server.Dispose();
    }

    // One direction, up to its end. When that is an error, the other direction ends with it.
    private static async Task CopyAsync(Socket from, Socket to)
    {
        byte[] buffer = new byte[32 * 1024];
        try
        {
            int count;
            while ((count = await from.ReceiveAsync(buffer, SocketFlags.None, CancellationToken.None)) > 0)
            {
                await to.SendAsync(buffer.AsMemory(0, count), SocketFlags.None, CancellationToken.None);
            }

            to.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
            ForwardSockets.Reset(from);
            ForwardSockets.Reset(to);
        }
    }
}
