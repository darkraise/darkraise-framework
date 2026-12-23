using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote.Connections;

// A proxy on a loopback port that plays a script for one connection. A script that fails, an assertion in it say, closes the
// connection, and DisposeAsync throws what it failed with, for the route itself sees no more than a lost connection.
internal sealed class ScriptedProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();

    public ScriptedProxy(Func<Session, Task> script)
    {
        _listener.Start();
        Endpoint = new RemoteEndpoint("127.0.0.1", ((IPEndPoint)_listener.LocalEndpoint).Port);
        Script = ServeAsync(script);
    }

    public RemoteEndpoint Endpoint { get; }

    // Ends with the script, and as it does.
    public Task Script { get; }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        try
        {
            await Script;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        { }

        _stop.Dispose();
    }

    private async Task ServeAsync(Func<Session, Task> script)
    {
        using Socket socket = await _listener.AcceptSocketAsync(_stop.Token);
        await using var stream = new NetworkStream(socket, ownsSocket: true);
        await script(new Session(stream, _stop.Token));
    }

    internal sealed class Session(NetworkStream stream, CancellationToken cancellationToken)
    {
        // Reads as many bytes as are expected and no more, so that what follows stays for the next step.
        public async Task ExpectAsync(byte[] expected)
        {
            byte[] received = new byte[expected.Length];
            int count = await stream.ReadAtLeastAsync(received, received.Length, throwOnEndOfStream: false, cancellationToken);
            Assert.Equal(Readable(expected), Readable(received.AsSpan(0, count)));
        }

        public async Task SendAsync(byte[] answer) => await stream.WriteAsync(answer, cancellationToken);

        // The client sends nothing more, and hangs up.
        public async Task ExpectEndAsync()
        {
            int count;
            try
            {
                count = await stream.ReadAsync(new byte[1], cancellationToken);
            }
            catch (IOException)
            {
                // It hung up with bytes unread, which resets the connection.
                return;
            }

            Assert.Equal(0, count);
        }

        // Text as text and anything else in hexadecimal, for a failure to show.
        private static string Readable(ReadOnlySpan<byte> bytes) =>
            bytes.IndexOfAnyExceptInRange((byte)'\n', (byte)'~') < 0
                ? Encoding.ASCII.GetString(bytes)
                : Convert.ToHexString(bytes);
    }
}
