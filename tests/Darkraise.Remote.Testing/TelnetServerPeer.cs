using System.Diagnostics.CodeAnalysis;
using Darkraise.Remote.Connections;

namespace Darkraise.Remote.Testing;

// The server's end of a Telnet or a raw TCP session in memory, for one connect. A test plays the server itself: what it says and
// what it expects of the client are scripts in the notation of TelnetScript. One task at a time sends, and one receives.
[Experimental("DRREMOTE001")]
internal sealed class TelnetServerPeer
{
    // The capacity is that of the duplex. With 1 each read of either side gets one byte.
    public TelnetServerPeer(int capacity = 262_144)
    {
        Wire = new MemoryDuplex(capacity);
        Route = new WireRoute(Wire.First);
    }

    // First is the client's end, Second the server's.
    public MemoryDuplex Wire { get; }

    // Leads to this server, whatever the target is.
    public ConnectionRoute Route { get; }

    public Task SendAsync(string script, CancellationToken cancellationToken) =>
        Wire.Second.WriteAsync(TelnetScript.Parse(script), cancellationToken).AsTask();

    // Behind what was sent the client reads the end of the stream. This side goes on receiving.
    public void End() => Wire.Second.EndWriting();

    // Behind what was sent the client's reads throw this very exception.
    public void Break(Exception error) => Wire.Second.BreakWriting(error);

    // The bytes of the script come next. What stands behind them is not read, so that the next call finds it. Other bytes, the
    // end of the stream and a token that is cancelled before all of them are there are an InvalidDataException, which shows what
    // was expected and what came.
    public async Task ExpectAsync(string script, CancellationToken cancellationToken)
    {
        byte[] expected = TelnetScript.Parse(script);
        byte[] came = new byte[expected.Length];
        int length = 0;
        while (length < expected.Length)
        {
            int read;
            try
            {
                read = await Wire.Second.ReadAsync(came.AsMemory(length), cancellationToken);
            }
            catch (OperationCanceledException e)
            {
                throw Unexpected(expected, $"had sent {Shown(came[..length])} when the token was cancelled", e);
            }

            if (read == 0)
            {
                throw Unexpected(expected, $"ended the stream behind {Shown(came[..length])}");
            }

            length += read;
            if (!expected.AsSpan().StartsWith(came.AsSpan(0, length)))
            {
                throw Unexpected(expected, $"sent {Shown(came[..length])}");
            }
        }
    }

    // Sends back what it reads, byte for byte, until the client ends the stream or leaves, or the token is cancelled. Once the
    // buffers of the duplex have grown it allocates nothing.
    public async Task EchoAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[4096];
        try
        {
            int read;
            while ((read = await Wire.Second.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await Wire.Second.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The test needs no echo any more.
        }
        catch (IOException)
        {
            // The client has left, and nobody takes the rest.
        }
    }

    private static InvalidDataException Unexpected(byte[] expected, string happened, Exception? cause = null) =>
        new($"The client was to send {Shown(expected)}, and it {happened}.", cause);

    private static string Shown(byte[] bytes) => bytes.Length == 0 ? "nothing" : TelnetScript.Format(bytes);

    private sealed class WireRoute(Stream client) : ConnectionRoute
    {
        public override Task<Stream> OpenAsync(ConnectionRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<Stream>(cancellationToken);
            }

            request.Enter(RemotePhase.Connecting, request.Target);
            return Task.FromResult(client);
        }
    }
}
